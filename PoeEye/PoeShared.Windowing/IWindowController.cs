using System.ComponentModel;

namespace PoeShared.Windowing;

/// <summary>Thread-safe window state. Accepted writes are immediately readable; the UI processes changes in queue order.</summary>
public interface IWindowController
{
    WindowResizeMode ResizeMode { get; set; }
    TitleBarDisplayMode TitleBarDisplayMode { get; set; }
    bool AllowsTransparency { get; set; }
    bool ShowInTaskbar { get; set; }
    bool ShowActivated { get; set; }
    WindowInsets Padding { get; set; }
    bool IsClickThrough { get; set; }
    bool IsDebugMode { get; set; }
    bool IsVisible { get; set; }
    double Opacity { get; set; }
    string Title { get; set; }
    bool Topmost { get; set; }
    bool NoActivate { get; set; }
    bool ShowCloseButton { get; set; }
    bool ShowMinButton { get; set; }
    bool ShowMaxButton { get; set; }
    int Left { get; set; }
    int Top { get; set; }
    int Width { get; set; }
    int Height { get; set; }
    int MinWidth { get; set; }
    int MinHeight { get; set; }
    int MaxWidth { get; set; }
    int MaxHeight { get; set; }
    Argb32 BackgroundColor { get; set; }
    Argb32 BorderColor { get; set; }
    WindowInsets BorderThickness { get; set; }
    WindowState WindowState { get; set; }
    WindowStartupLocation WindowStartupLocation { get; set; }
    IntPtr OwnerHandle { get; set; }
    bool AutoOwner { get; set; }
    IObservable<WindowKeyEventArgs> WhenKeyDown { get; }
    IObservable<WindowKeyEventArgs> WhenKeyUp { get; }
    IObservable<WindowKeyEventArgs> WhenPreviewKeyDown { get; }
    IObservable<WindowKeyEventArgs> WhenPreviewKeyUp { get; }
    IObservable<WindowPointerEventArgs> WhenMouseDown { get; }
    IObservable<WindowPointerEventArgs> WhenMouseUp { get; }
    IObservable<WindowPointerEventArgs> WhenPreviewMouseDown { get; }
    IObservable<WindowPointerEventArgs> WhenPreviewMouseUp { get; }
    IObservable<WindowPointerEventArgs> WhenMouseMove { get; }
    IObservable<WindowPointerEventArgs> WhenPreviewMouseMove { get; }
    IObservable<EventArgs> WhenLoaded { get; }
    IObservable<EventArgs> WhenUnloaded { get; }
    IObservable<EventArgs> WhenClosed { get; }
    IObservable<CancelEventArgs> WhenClosing { get; }
    IObservable<EventArgs> WhenActivated { get; }
    IObservable<EventArgs> WhenDeactivated { get; }
    event EventHandler<WindowKeyEventArgs> KeyDown;
    event EventHandler<WindowKeyEventArgs> KeyUp;
    event EventHandler<WindowKeyEventArgs> PreviewKeyDown;
    event EventHandler<WindowKeyEventArgs> PreviewKeyUp;
    event EventHandler<WindowPointerEventArgs> MouseDown;
    event EventHandler<WindowPointerEventArgs> MouseUp;
    event EventHandler<WindowPointerEventArgs> MouseMove;
    event EventHandler<WindowPointerEventArgs> PreviewMouseDown;
    event EventHandler<WindowPointerEventArgs> PreviewMouseUp;
    event EventHandler<WindowPointerEventArgs> PreviewMouseMove;
    event CancelEventHandler Closing;
    event EventHandler Activated;
    event EventHandler Deactivated;
    event EventHandler Loaded;
    event EventHandler Closed;
    void BeginInvoke(Action action);
    /// <summary>Wait for previously queued work. The barrier does not require the window to have rendered a frame.</summary>
    void WaitForIdle(TimeSpan timeout = default);
    void Minimize();
    void Maximize();
    void Restore();
    void Hide();
    void Show();
    void Activate();
    void ShowDialog(CancellationToken cancellationToken = default);
    void Close();
    /// <summary>Starts a drag from the current press. Disposing cancels a pending request.
    /// After handoff to a compositor the native gesture ends according to the platform's input protocol.</summary>
    IDisposable EnableDragMove();
    /// <summary>Starts an edge resize with the same press and cancellation lifetime as EnableDragMove.</summary>
    IDisposable EnableResize(WindowResizeDirection direction);
}
