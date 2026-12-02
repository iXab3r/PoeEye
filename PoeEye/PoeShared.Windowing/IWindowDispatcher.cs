namespace PoeShared.Windowing;

public interface IWindowDispatcher
{
    bool CheckAccess();
    void Post(Action action);
}

public readonly record struct WindowPlatformHandle(string Kind, nint Value);

[Flags]
public enum WindowCapabilities
{
    None = 0,
    ClickThrough = 1,
    ExternalOwner = 2,
    PreventActivation = 4,
    InteractiveAspectRatio = 8
}
