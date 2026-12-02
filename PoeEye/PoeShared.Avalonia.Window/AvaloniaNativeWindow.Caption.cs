using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Data;
using Avalonia.Controls.Primitives;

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
        maximize = CaptionButton("□", "Maximize", () => { if (WindowState == WindowState.Maximized) Restore(); else Maximize(); });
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
            (appliedChrome.ResolveForAvalonia() == TitleBarDisplayMode.System && appliedTitleType != null);
        if (custom) EnsureLayout();
        view.WindowDecorations = custom ? WindowDecorations.BorderOnly :
            appliedChrome == TitleBarDisplayMode.None ? WindowDecorations.None : WindowDecorations.Full;
        ReapplySizeLimits(null, EventArgs.Empty);
        RefreshCaption();
    }

    private void RefreshCaption()
    {
        if (caption == null) return;
        caption.IsVisible = appliedChrome == TitleBarDisplayMode.Custom ||
            (appliedChrome.ResolveForAvalonia() == TitleBarDisplayMode.System && appliedTitleType != null);
        if (appliedTitleType == null) titleBar!.Content = view.Title;
        minimize!.IsVisible = ShowMinButton && ResizeMode != WindowResizeMode.NoResize;
        maximize!.IsVisible = ShowMaxButton && ResizeMode is WindowResizeMode.CanResize or WindowResizeMode.CanResizeWithGrip;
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
        var surface = view.TryGetPlatformHandle();
        fields.Children.Add(new TextBlock { Text = surface == null ? "No native surface" : $"{surface.HandleDescriptor} {surface.Handle:X}" });

        void Toggle(string name, System.Linq.Expressions.Expression<Func<AvaloniaNativeWindow, bool>> property)
        {
            var toggle = new CheckBox { Content = name };
            toggle.Bind(ToggleButton.IsCheckedProperty, CompiledBinding.Create(property, source: this, mode: BindingMode.TwoWay));
            fields.Children.Add(toggle);
        }

        void Choices<T>(string name, System.Linq.Expressions.Expression<Func<AvaloniaNativeWindow, T>> property) where T : struct, Enum
        {
            var editor = new ComboBox { ItemsSource = Enum.GetValues<T>() };
            editor.Bind(SelectingItemsControl.SelectedItemProperty, CompiledBinding.Create(property, source: this, mode: BindingMode.TwoWay));
            AddEditor(name, editor);
        }

        void Text<T>(string name, System.Linq.Expressions.Expression<Func<AvaloniaNativeWindow, T>> property)
        {
            var editor = new TextBox();
            editor.Bind(TextBox.TextProperty, CompiledBinding.Create(property, source: this, mode: BindingMode.TwoWay));
            AddEditor(name, editor);
        }

        void AddEditor(string name, Control editor)
        {
            AutomationProperties.SetName(editor, name);
            fields.Children.Add(new TextBlock { Text = name });
            fields.Children.Add(editor);
        }

        Choices(nameof(ResizeMode), w => w.ResizeMode);
        Choices(nameof(TitleBarDisplayMode), w => w.TitleBarDisplayMode);
        Toggle(nameof(AllowsTransparency), w => w.AllowsTransparency);
        Toggle(nameof(ShowInTaskbar), w => w.ShowInTaskbar);
        Toggle(nameof(ShowActivated), w => w.ShowActivated);
        Text(nameof(Padding), w => w.Padding);
        Toggle(nameof(IsClickThrough), w => w.IsClickThrough);
        Toggle(nameof(IsVisible), w => w.IsVisible);
        Text(nameof(Opacity), w => w.Opacity);
        Text(nameof(Title), w => w.Title);
        Toggle(nameof(Topmost), w => w.Topmost);
        Toggle(nameof(NoActivate), w => w.NoActivate);
        Toggle(nameof(ShowCloseButton), w => w.ShowCloseButton);
        Toggle(nameof(ShowMinButton), w => w.ShowMinButton);
        Toggle(nameof(ShowMaxButton), w => w.ShowMaxButton);
        Text(nameof(Left), w => w.Left);
        Text(nameof(Top), w => w.Top);
        Text(nameof(Width), w => w.Width);
        Text(nameof(Height), w => w.Height);
        Text(nameof(MinWidth), w => w.MinWidth);
        Text(nameof(MinHeight), w => w.MinHeight);
        Text(nameof(MaxWidth), w => w.MaxWidth);
        Text(nameof(MaxHeight), w => w.MaxHeight);
        Text(nameof(BackgroundColor), w => w.BackgroundColor);
        Text(nameof(BorderColor), w => w.BorderColor);
        Text(nameof(BorderThickness), w => w.BorderThickness);
        Choices(nameof(WindowState), w => w.WindowState);
        Choices(nameof(WindowStartupLocation), w => w.WindowStartupLocation);
        Toggle(nameof(AutoOwner), w => w.AutoOwner);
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
