namespace PoeShared.Input.Windows;

public sealed class WindowsWindowTracker : IWindowTracker
{
    public int ExecutingProcessId => Environment.ProcessId;
    public int ActiveProcessId
    {
        get
        {
            WindowsHookInterop.GetWindowThreadProcessId(WindowsHookInterop.GetForegroundWindow(), out uint processId);
            return (int)processId;
        }
    }
}
