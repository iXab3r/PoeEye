using PoeShared.Scaffolding;

namespace PoeShared.Windowing;

public interface INativeWindow : IWindowController, IDisposableReactiveObject
{
    object? DataContext { get; set; }
    IWindowDispatcher Dispatcher { get; }
    WindowCapabilities Capabilities { get; }
    INativeWindow? Owner { get; set; }
    WindowPlatformHandle GetPlatformHandle();
    bool SuppressActivation { get; set; }
    nint GetWindowHandle();
    WindowRect GetWindowRect();
    void SetWindowRect(WindowRect rect);
    void SetWindowPos(WindowPoint pos);
    void SetWindowSize(WindowSize size);
}
