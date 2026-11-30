using Avalonia.Input;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Layout;
using PoeShared.Scaffolding;

namespace PoeShared.Reporting;

public sealed class ErrorMonitorView : StackPanel
{
    public ErrorMonitorView(IErrorMonitorViewModel model, object? reportContent = null)
    {
        DataContext = model;
        Orientation = Orientation.Horizontal;
        ReportProblemButton = CreateButton(model.ReportProblemCommand, reportContent);
        Children.Add(ReportProblemButton);
        if (model.ThrowExceptionCommand is { } debug)
        {
            ThrowExceptionButton = CreateButton(debug);
            Children.Add(ThrowExceptionButton);
        }
    }

    public Button ReportProblemButton { get; }
    public Button? ThrowExceptionButton { get; }

    private static Button CreateButton(ICommandWrapper command, object? content = null)
    {
        var button = new Button { Content = content ?? command.Description, Command = command };
        button.Classes.Add("iconCommand");
        AutomationProperties.SetName(button, command.Description);
        ToolTip.SetTip(button, command.Description);
        WindowDecorationProperties.SetElementRole(button, WindowDecorationsElementRole.User);
        return button;
    }
}
