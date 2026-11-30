using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;

namespace PoeShared.ApplicationModel;

public interface IApplicationAccessor
{
    Window? MainWindow { get; set; }
    void Shutdown(int exitCode = 0);
}

public sealed class AvaloniaApplicationAccessor(IClassicDesktopStyleApplicationLifetime lifetime) : IApplicationAccessor
{
    public Window? MainWindow { get => lifetime.MainWindow; set => lifetime.MainWindow = value; }
    public void Shutdown(int exitCode = 0) => lifetime.Shutdown(exitCode);
}
