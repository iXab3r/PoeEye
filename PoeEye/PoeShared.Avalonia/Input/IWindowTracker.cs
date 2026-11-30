namespace PoeShared.Input;

public interface IWindowTracker
{
    int ActiveProcessId { get; }
    int ExecutingProcessId { get; }
    bool IsApplicationActive => ActiveProcessId == ExecutingProcessId;
}
