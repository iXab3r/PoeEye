using System.ComponentModel;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace PoeShared.Windowing;

public sealed partial class AvaloniaNativeWindow
{
    public event EventHandler<WindowKeyEventArgs>? KeyDown;
    public IObservable<WindowKeyEventArgs> WhenKeyDown => Observable.FromEventPattern<EventHandler<WindowKeyEventArgs>, WindowKeyEventArgs>(
        h => KeyDown += h, h => KeyDown -= h).Select(e => e.EventArgs);

    public event EventHandler<WindowKeyEventArgs>? KeyUp;
    public IObservable<WindowKeyEventArgs> WhenKeyUp => Observable.FromEventPattern<EventHandler<WindowKeyEventArgs>, WindowKeyEventArgs>(
        h => KeyUp += h, h => KeyUp -= h).Select(e => e.EventArgs);

    public event EventHandler<WindowKeyEventArgs>? PreviewKeyDown;
    public IObservable<WindowKeyEventArgs> WhenPreviewKeyDown => Observable.FromEventPattern<EventHandler<WindowKeyEventArgs>, WindowKeyEventArgs>(
        h => PreviewKeyDown += h, h => PreviewKeyDown -= h).Select(e => e.EventArgs);

    public event EventHandler<WindowKeyEventArgs>? PreviewKeyUp;
    public IObservable<WindowKeyEventArgs> WhenPreviewKeyUp => Observable.FromEventPattern<EventHandler<WindowKeyEventArgs>, WindowKeyEventArgs>(
        h => PreviewKeyUp += h, h => PreviewKeyUp -= h).Select(e => e.EventArgs);

    public event EventHandler<WindowPointerEventArgs>? MouseDown;
    public IObservable<WindowPointerEventArgs> WhenMouseDown => Observable.FromEventPattern<EventHandler<WindowPointerEventArgs>, WindowPointerEventArgs>(
        h => MouseDown += h, h => MouseDown -= h).Select(e => e.EventArgs);

    public event EventHandler<WindowPointerEventArgs>? MouseUp;
    public IObservable<WindowPointerEventArgs> WhenMouseUp => Observable.FromEventPattern<EventHandler<WindowPointerEventArgs>, WindowPointerEventArgs>(
        h => MouseUp += h, h => MouseUp -= h).Select(e => e.EventArgs);

    public event EventHandler<WindowPointerEventArgs>? PreviewMouseDown;
    public IObservable<WindowPointerEventArgs> WhenPreviewMouseDown => Observable.FromEventPattern<EventHandler<WindowPointerEventArgs>, WindowPointerEventArgs>(
        h => PreviewMouseDown += h, h => PreviewMouseDown -= h).Select(e => e.EventArgs);

    public event EventHandler<WindowPointerEventArgs>? PreviewMouseUp;
    public IObservable<WindowPointerEventArgs> WhenPreviewMouseUp => Observable.FromEventPattern<EventHandler<WindowPointerEventArgs>, WindowPointerEventArgs>(
        h => PreviewMouseUp += h, h => PreviewMouseUp -= h).Select(e => e.EventArgs);

    public event EventHandler<WindowPointerEventArgs>? MouseMove;
    public IObservable<WindowPointerEventArgs> WhenMouseMove => Observable.FromEventPattern<EventHandler<WindowPointerEventArgs>, WindowPointerEventArgs>(
        h => MouseMove += h, h => MouseMove -= h).Select(e => e.EventArgs);

    public event EventHandler<WindowPointerEventArgs>? PreviewMouseMove;
    public IObservable<WindowPointerEventArgs> WhenPreviewMouseMove => Observable.FromEventPattern<EventHandler<WindowPointerEventArgs>, WindowPointerEventArgs>(
        h => PreviewMouseMove += h, h => PreviewMouseMove -= h).Select(e => e.EventArgs);

    public event EventHandler? Activated;
    public IObservable<EventArgs> WhenActivated => Observable.FromEventPattern<EventHandler, EventArgs>(
        h => Activated += h, h => Activated -= h).Select(e => e.EventArgs);

    public event EventHandler? Deactivated;
    public IObservable<EventArgs> WhenDeactivated => Observable.FromEventPattern<EventHandler, EventArgs>(
        h => Deactivated += h, h => Deactivated -= h).Select(e => e.EventArgs);

    public event EventHandler? Loaded;
    private readonly AsyncSubject<EventArgs> loadedSignal = new();
    public IObservable<EventArgs> WhenLoaded => loadedSignal.AsObservable();

    public event EventHandler? Closed;
    private readonly AsyncSubject<EventArgs> closedSignal = new();
    public IObservable<EventArgs> WhenClosed => closedSignal.AsObservable();

    private event EventHandler? Unloaded;
    private readonly AsyncSubject<EventArgs> unloadedSignal = new();
    public IObservable<EventArgs> WhenUnloaded => unloadedSignal.AsObservable();

    public event CancelEventHandler? Closing;
    public IObservable<CancelEventArgs> WhenClosing => Observable.FromEventPattern<CancelEventHandler, CancelEventArgs>(
        h => Closing += h, h => Closing -= h).Select(e => e.EventArgs);

    private static void PublishOnce(AsyncSubject<EventArgs> signal, EventArgs args)
    {
        signal.OnNext(args);
        signal.OnCompleted();
    }

    private void SubscribeInput()
    {
        view.Opened += (_, _) =>
        {
            hasOpened = true;
            ApplyStyles();
        };
        view.Loaded += (_, e) =>
        {
            PublishOnce(loadedSignal, e);
            Loaded?.Invoke(this, e);
            if (!activateOnFirstOpen) return;
            activateOnFirstOpen = false;
            Dispatcher.UIThread.Post(() =>
            {
                if (!closed && !disposing && view.IsVisible && !appliedSuppression && !appliedNoActivate) view.Activate();
            }, DispatcherPriority.Background);
        };
        view.Unloaded += (_, e) => { PublishOnce(unloadedSignal, e); Unloaded?.Invoke(this, e); };
        view.Activated += (_, e) => Activated?.Invoke(this, e);
        view.Deactivated += (_, e) => Deactivated?.Invoke(this, e);
        view.AddHandler(InputElement.PointerReleasedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(view).Properties.PointerUpdateKind == PointerUpdateKind.LeftButtonReleased)
                ForgetPress(e.Pointer);
        }, RoutingStrategies.Tunnel, true);
        view.AddHandler(InputElement.PointerCaptureLostEvent, (_, e) => ForgetPress(e.Pointer), RoutingStrategies.Bubble, true);
        view.Deactivated += (_, _) => Volatile.Write(ref pointerPress, null);
        foreach (var route in new[] { RoutingStrategies.Tunnel, RoutingStrategies.Bubble })
        {
            bool preview = route == RoutingStrategies.Tunnel;
            view.AddHandler(InputElement.KeyDownEvent, (_, e) =>
            {
                Key(e, preview ? PreviewKeyDown : KeyDown);
                if (preview && !e.Handled && e.Key == Avalonia.Input.Key.F8 && accessor?.AreWindowShortcutsSuppressed != true)
                {
                    IsDebugMode = !IsDebugMode;
                    e.Handled = true;
                }
            }, route);
            view.AddHandler(InputElement.KeyUpEvent, (_, e) => Key(e, preview ? PreviewKeyUp : KeyUp), route);
            view.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
            {
                if (preview && e.GetCurrentPoint(view).Properties.PointerUpdateKind == PointerUpdateKind.LeftButtonPressed)
                    Volatile.Write(ref pointerPress, e);
                Button(e, preview ? PreviewMouseDown : MouseDown);
            }, route);
            view.AddHandler(InputElement.PointerReleasedEvent, (_, e) => Button(e, preview ? PreviewMouseUp : MouseUp), route);
            view.AddHandler(InputElement.PointerMovedEvent, (_, e) =>
            {
                var handler = preview ? PreviewMouseMove : MouseMove;
                if (handler == null) return;
                var args = PointerArgs(e, null);
                handler(this, args);
                e.Handled |= args.Handled;
            }, route);
        }
    }

    private static WindowModifiers Modifiers(KeyModifiers modifiers)
    {
        var result = WindowModifiers.None;
        if (modifiers.HasFlag(KeyModifiers.Alt)) result |= WindowModifiers.Alt;
        if (modifiers.HasFlag(KeyModifiers.Control)) result |= WindowModifiers.Control;
        if (modifiers.HasFlag(KeyModifiers.Shift)) result |= WindowModifiers.Shift;
        if (modifiers.HasFlag(KeyModifiers.Meta)) result |= WindowModifiers.Meta;
        return result;
    }

    private void Key(KeyEventArgs e, EventHandler<WindowKeyEventArgs>? handler)
    {
        if (handler == null) return;
        var args = new WindowKeyEventArgs((WindowKey)e.Key, (WindowPhysicalKey)e.PhysicalKey, Modifiers(e.KeyModifiers));
        handler(this, args);
        e.Handled |= args.Handled;
    }

    private WindowPointerEventArgs PointerArgs(PointerEventArgs e, WindowMouseButton? button)
    {
        var point = e.GetPosition(view);
        return new(point.X, point.Y, Modifiers(e.KeyModifiers), button, e is PointerPressedEventArgs press ? press.ClickCount : 0);
    }

    private void Button(PointerEventArgs e, EventHandler<WindowPointerEventArgs>? handler)
    {
        if (handler == null) return;
        var button = e.GetCurrentPoint(view).Properties.PointerUpdateKind switch
        {
            PointerUpdateKind.LeftButtonPressed or PointerUpdateKind.LeftButtonReleased => WindowMouseButton.Left,
            PointerUpdateKind.MiddleButtonPressed or PointerUpdateKind.MiddleButtonReleased => WindowMouseButton.Middle,
            PointerUpdateKind.RightButtonPressed or PointerUpdateKind.RightButtonReleased => WindowMouseButton.Right,
            PointerUpdateKind.XButton1Pressed or PointerUpdateKind.XButton1Released => WindowMouseButton.XButton1,
            PointerUpdateKind.XButton2Pressed or PointerUpdateKind.XButton2Released => WindowMouseButton.XButton2,
            _ => (WindowMouseButton?)null
        };
        if (button == null) return;
        var args = PointerArgs(e, button);
        handler(this, args);
        e.Handled |= args.Handled;
    }

    private PointerPressedEventArgs? pointerPress;

    private void ForgetPress(IPointer pointer)
    {
        var press = Volatile.Read(ref pointerPress);
        if (press?.Pointer == pointer) Interlocked.CompareExchange(ref pointerPress, null, press);
    }

    public IDisposable EnableDragMove() => StartPointerOperation(WindowResizeDirection.None);
    public IDisposable EnableResize(WindowResizeDirection direction) => direction == WindowResizeDirection.None
        ? throw new ArgumentOutOfRangeException(nameof(direction)) : StartPointerOperation(direction);

    private long pointerOperation;
    private IDisposable StartPointerOperation(WindowResizeDirection direction)
    {
        var initiatingPress = Volatile.Read(ref pointerPress);
        long id = Interlocked.Increment(ref pointerOperation);
        Queue(() =>
        {
            if (id != Interlocked.Read(ref pointerOperation) || !view.IsVisible) return;
            if (view.TryGetPlatformHandle() is not { HandleDescriptor: "HWND" } platform)
            {
                if (initiatingPress is not { } press || !ReferenceEquals(press, Interlocked.CompareExchange(ref pointerPress, null, press))) return;
                if (direction == WindowResizeDirection.None) view.BeginMoveDrag(press);
                else view.BeginResizeDrag(direction switch
                {
                    WindowResizeDirection.Left => WindowEdge.West, WindowResizeDirection.Right => WindowEdge.East,
                    WindowResizeDirection.Top => WindowEdge.North, WindowResizeDirection.Bottom => WindowEdge.South,
                    WindowResizeDirection.TopLeft => WindowEdge.NorthWest, WindowResizeDirection.TopRight => WindowEdge.NorthEast,
                    WindowResizeDirection.BottomLeft => WindowEdge.SouthWest, WindowResizeDirection.BottomRight => WindowEdge.SouthEast,
                    _ => throw new ArgumentOutOfRangeException(nameof(direction))
                }, press);
                return;
            }
            int hitTest = direction switch
            {
                WindowResizeDirection.None => 2, WindowResizeDirection.Left => 10, WindowResizeDirection.Right => 11,
                WindowResizeDirection.Top => 12, WindowResizeDirection.TopLeft => 13, WindowResizeDirection.TopRight => 14,
                WindowResizeDirection.Bottom => 15, WindowResizeDirection.BottomLeft => 16, WindowResizeDirection.BottomRight => 17,
                _ => throw new ArgumentOutOfRangeException(nameof(direction))
            };
            if ((GetAsyncKeyState(1) & 0x8000) == 0 || !GetCursorPos(out var cursor)) return;
            ReleaseCapture();
            PostMessageW(platform.Handle, 0x00A1, hitTest, (cursor.Y << 16) | (cursor.X & 0xffff));
        });
        return Disposable.Create(() =>
        {
            if (Interlocked.CompareExchange(ref pointerOperation, id + 1, id) != id) return;
            void Cancel()
            {
                if (!closed && !disposing && Interlocked.Read(ref pointerOperation) == id + 1 &&
                    view.TryGetPlatformHandle() is { HandleDescriptor: "HWND" } platform)
                    PostMessageW(platform.Handle, 0x001F, 0, 0);
            }
            if (Dispatcher.UIThread.CheckAccess()) Cancel();
            else Dispatcher.UIThread.Post(Cancel);
        });
    }

}
