using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Data;
using Avalonia.Controls.Primitives;
using PoeShared.Blazor.Wpf;
using Wpf = System.Windows;

namespace PoeShared.Windowing;

public sealed partial class AvaloniaNativeWindow
{
    private TitleBarDisplayMode appliedChrome;
    private DockPanel? caption;
    private Button? minimize, maximize, close;
    private ContentControl? debugPanel;
    private object? normalBody;

    private void EnsureLayout()
    {
        if (layout != null) return;
        var existingContent = view.Content;
        view.Content = null;
        body = new ContentControl { Content = existingContent, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch };
        titleBar = new ContentControl { VerticalAlignment = VerticalAlignment.Center };
        caption = new DockPanel();
        WindowDecorationProperties.SetElementRole(caption, WindowDecorationsElementRole.TitleBar);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        minimize = CaptionButton("−", "Minimize", Minimize);
        maximize = CaptionButton("□", "Maximize", () => { if (WindowState == Wpf.WindowState.Maximized) Restore(); else Maximize(); });
        close = CaptionButton("×", "Close", Close);
        buttons.Children.Add(minimize);
        buttons.Children.Add(maximize);
        buttons.Children.Add(close);
        DockPanel.SetDock(buttons, Dock.Right);
        caption.Children.Add(buttons);
        caption.Children.Add(titleBar);
        DockPanel.SetDock(caption, Dock.Top);
        layout = new DockPanel { Children = { caption, body } };
        view.Content = layout;
        RefreshCaption();
    }

    private static Button CaptionButton(string glyph, string name, Action execute)
    {
        var button = new Button { Content = glyph, MinWidth = 32 };
        AutomationProperties.SetName(button, name);
        WindowDecorationProperties.SetElementRole(button, WindowDecorationsElementRole.User);
        button.Click += (_, _) => execute();
        return button;
    }

    private void ApplyCaption()
    {
        var custom = appliedChrome == TitleBarDisplayMode.Custom ||
            (appliedChrome.ResolveForWpf() == TitleBarDisplayMode.System && appliedTitleType != null);
        if (custom) EnsureLayout();
        view.WindowDecorations = custom ? WindowDecorations.BorderOnly :
            appliedChrome == TitleBarDisplayMode.None ? WindowDecorations.None : WindowDecorations.Full;
        RefreshCaption();
    }

    private void RefreshCaption()
    {
        if (caption == null) return;
        caption.IsVisible = appliedChrome == TitleBarDisplayMode.Custom ||
            (appliedChrome.ResolveForWpf() == TitleBarDisplayMode.System && appliedTitleType != null);
        if (appliedTitleType == null) titleBar!.Content = view.Title;
        minimize!.IsVisible = ShowMinButton && ResizeMode != Wpf.ResizeMode.NoResize;
        maximize!.IsVisible = ShowMaxButton && ResizeMode is Wpf.ResizeMode.CanResize or Wpf.ResizeMode.CanResizeWithGrip;
        close!.IsVisible = ShowCloseButton;
    }

    private void SetBody(object? value)
    {
        if (debugPanel != null) normalBody = value;
        else if (body == null) view.Content = value;
        else body.Content = value;
    }

    private ScrollViewer BuildDebugPanel()
    {
        var fields = new StackPanel { Spacing = 4, Margin = new Thickness(8) };
        var done = new Button { Content = "Close diagnostics" };
        done.Click += (_, _) => IsDebugMode = false;
        fields.Children.Add(done);
        fields.Children.Add(new TextBlock { Text = $"HWND {Handle():X}" });

        // Use the same controller surface as the content so edits obey its queue and flag policies.
        foreach (var property in typeof(IBlazorWindowController).GetProperties().Where(p => p.CanWrite))
        {
            if (property.Name == nameof(IsDebugMode) || property.PropertyType == typeof(nint)) continue;
            var binding = new ReflectionBinding(property.Name) { Source = this, Mode = BindingMode.TwoWay };
            if (property.PropertyType == typeof(bool))
            {
                var toggle = new CheckBox { Content = property.Name };
                toggle.Bind(ToggleButton.IsCheckedProperty, binding);
                fields.Children.Add(toggle);
            }
            else
            {
                Control editor;
                if (property.PropertyType.IsEnum)
                {
                    var choices = new ComboBox { ItemsSource = Enum.GetValues(property.PropertyType) };
                    choices.Bind(SelectingItemsControl.SelectedItemProperty, binding);
                    editor = choices;
                }
                else
                {
                    var text = new TextBox();
                    text.Bind(TextBox.TextProperty, binding);
                    editor = text;
                }
                AutomationProperties.SetName(editor, property.Name);
                fields.Children.Add(new TextBlock { Text = property.Name });
                fields.Children.Add(editor);
            }
        }
        return new ScrollViewer { Content = fields };
    }
    private void SetDebugPanel(bool enabled)
    {
        if (enabled == (debugPanel != null)) return;
        EnsureLayout();
        if (enabled)
        {
            normalBody = body!.Content;
            debugPanel = new ContentControl { Content = BuildDebugPanel() };
            body.Content = debugPanel;
        }
        else
        {
            body!.Content = normalBody;
            normalBody = null;
            debugPanel = null;
        }
    }
}
