using System.ComponentModel;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using PoeShared.Blazor.Wpf;
using Keys = System.Windows.Input;

namespace PoeShared.Windowing;

public sealed partial class AvaloniaNativeWindow
{
    public event Keys.KeyEventHandler? KeyDown;
    public IObservable<Keys.KeyEventArgs> WhenKeyDown => Observable.FromEventPattern<Keys.KeyEventHandler, Keys.KeyEventArgs>(
        h => KeyDown += h, h => KeyDown -= h).Select(e => e.EventArgs);

    public event Keys.KeyEventHandler? KeyUp;
    public IObservable<Keys.KeyEventArgs> WhenKeyUp => Observable.FromEventPattern<Keys.KeyEventHandler, Keys.KeyEventArgs>(
        h => KeyUp += h, h => KeyUp -= h).Select(e => e.EventArgs);

    public event Keys.KeyEventHandler? PreviewKeyDown;
    public IObservable<Keys.KeyEventArgs> WhenPreviewKeyDown => Observable.FromEventPattern<Keys.KeyEventHandler, Keys.KeyEventArgs>(
        h => PreviewKeyDown += h, h => PreviewKeyDown -= h).Select(e => e.EventArgs);

    public event Keys.KeyEventHandler? PreviewKeyUp;
    public IObservable<Keys.KeyEventArgs> WhenPreviewKeyUp => Observable.FromEventPattern<Keys.KeyEventHandler, Keys.KeyEventArgs>(
        h => PreviewKeyUp += h, h => PreviewKeyUp -= h).Select(e => e.EventArgs);

    public event Keys.MouseButtonEventHandler? MouseDown;
    public IObservable<Keys.MouseButtonEventArgs> WhenMouseDown => Observable.FromEventPattern<Keys.MouseButtonEventHandler, Keys.MouseButtonEventArgs>(
        h => MouseDown += h, h => MouseDown -= h).Select(e => e.EventArgs);

    public event Keys.MouseButtonEventHandler? MouseUp;
    public IObservable<Keys.MouseButtonEventArgs> WhenMouseUp => Observable.FromEventPattern<Keys.MouseButtonEventHandler, Keys.MouseButtonEventArgs>(
        h => MouseUp += h, h => MouseUp -= h).Select(e => e.EventArgs);

    public event Keys.MouseButtonEventHandler? PreviewMouseDown;
    public IObservable<Keys.MouseButtonEventArgs> WhenPreviewMouseDown => Observable.FromEventPattern<Keys.MouseButtonEventHandler, Keys.MouseButtonEventArgs>(
        h => PreviewMouseDown += h, h => PreviewMouseDown -= h).Select(e => e.EventArgs);

    public event Keys.MouseButtonEventHandler? PreviewMouseUp;
    public IObservable<Keys.MouseButtonEventArgs> WhenPreviewMouseUp => Observable.FromEventPattern<Keys.MouseButtonEventHandler, Keys.MouseButtonEventArgs>(
        h => PreviewMouseUp += h, h => PreviewMouseUp -= h).Select(e => e.EventArgs);

    public event Keys.MouseEventHandler? MouseMove;
    public IObservable<Keys.MouseEventArgs> WhenMouseMove => Observable.FromEventPattern<Keys.MouseEventHandler, Keys.MouseEventArgs>(
        h => MouseMove += h, h => MouseMove -= h).Select(e => e.EventArgs);

    public event Keys.MouseEventHandler? PreviewMouseMove;
    public IObservable<Keys.MouseEventArgs> WhenPreviewMouseMove => Observable.FromEventPattern<Keys.MouseEventHandler, Keys.MouseEventArgs>(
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
        foreach (var route in new[] { RoutingStrategies.Tunnel, RoutingStrategies.Bubble })
        {
            bool preview = route == RoutingStrategies.Tunnel;
            view.AddHandler(InputElement.KeyDownEvent, (_, e) =>
            {
                Key(e, preview ? PreviewKeyDown : KeyDown, preview ? Keys.Keyboard.PreviewKeyDownEvent : Keys.Keyboard.KeyDownEvent);
                if (preview && !e.Handled && e.Key == Avalonia.Input.Key.F8 && accessor?.AreWindowShortcutsSuppressed != true)
                {
                    IsDebugMode = !IsDebugMode;
                    e.Handled = true;
                }
            }, route);
            view.AddHandler(InputElement.KeyUpEvent, (_, e) => Key(e, preview ? PreviewKeyUp : KeyUp,
                preview ? Keys.Keyboard.PreviewKeyUpEvent : Keys.Keyboard.KeyUpEvent), route);
            view.AddHandler(InputElement.PointerPressedEvent, (_, e) => Button(e, preview ? PreviewMouseDown : MouseDown,
                preview ? Keys.Mouse.PreviewMouseDownEvent : Keys.Mouse.MouseDownEvent), route);
            view.AddHandler(InputElement.PointerReleasedEvent, (_, e) => Button(e, preview ? PreviewMouseUp : MouseUp,
                preview ? Keys.Mouse.PreviewMouseUpEvent : Keys.Mouse.MouseUpEvent), route);
            view.AddHandler(InputElement.PointerMovedEvent, (_, e) =>
            {
                var handler = preview ? PreviewMouseMove : MouseMove;
                if (handler == null) return;
                var args = new Keys.MouseEventArgs(Keys.Mouse.PrimaryDevice, (int)e.Timestamp)
                { RoutedEvent = preview ? Keys.Mouse.PreviewMouseMoveEvent : Keys.Mouse.MouseMoveEvent };
                handler(this, args);
                e.Handled |= args.Handled;
            }, route);
        }
    }

    private void Key(KeyEventArgs e, Keys.KeyEventHandler? handler, System.Windows.RoutedEvent routed)
    {
        if (handler == null) return;
        var key = Keys.KeyInterop.KeyFromVirtualKey(Avalonia.Win32.Input.KeyInterop.VirtualKeyFromKey(e.Key));
        var args = new Keys.KeyEventArgs(Keys.Keyboard.PrimaryDevice, keyboardSource ??= new KeyboardSource(), Environment.TickCount, key)
            { RoutedEvent = routed };
        handler(this, args);
        e.Handled |= args.Handled;
    }

    private KeyboardSource? keyboardSource;
    private sealed class KeyboardSource : System.Windows.PresentationSource
    {
        public override System.Windows.Media.Visual? RootVisual { get; set; }
        public override bool IsDisposed => false;
        protected override System.Windows.Media.CompositionTarget? GetCompositionTargetCore() => null;
    }

    private void Button(PointerEventArgs e, Keys.MouseButtonEventHandler? handler, System.Windows.RoutedEvent routed)
    {
        if (handler == null) return;
        var button = e.GetCurrentPoint(view).Properties.PointerUpdateKind switch
        {
            PointerUpdateKind.LeftButtonPressed or PointerUpdateKind.LeftButtonReleased => Keys.MouseButton.Left,
            PointerUpdateKind.MiddleButtonPressed or PointerUpdateKind.MiddleButtonReleased => Keys.MouseButton.Middle,
            PointerUpdateKind.RightButtonPressed or PointerUpdateKind.RightButtonReleased => Keys.MouseButton.Right,
            PointerUpdateKind.XButton1Pressed or PointerUpdateKind.XButton1Released => Keys.MouseButton.XButton1,
            PointerUpdateKind.XButton2Pressed or PointerUpdateKind.XButton2Released => Keys.MouseButton.XButton2,
            _ => (Keys.MouseButton?)null
        };
        if (button == null) return;
        var args = new Keys.MouseButtonEventArgs(Keys.Mouse.PrimaryDevice, (int)e.Timestamp, button.Value) { RoutedEvent = routed };
        handler(this, args);
        e.Handled |= args.Handled;
    }

    public IDisposable EnableDragMove() => StartPointerOperation(2); // HTCAPTION

    public IDisposable EnableResize(WindowResizeDirection direction) => StartPointerOperation(direction switch
    {
        WindowResizeDirection.Left => 10, WindowResizeDirection.Right => 11, WindowResizeDirection.Top => 12,
        WindowResizeDirection.TopLeft => 13, WindowResizeDirection.TopRight => 14, WindowResizeDirection.Bottom => 15,
        WindowResizeDirection.BottomLeft => 16, WindowResizeDirection.BottomRight => 17,
        _ => throw new ArgumentOutOfRangeException(nameof(direction))
    });

    private long pointerOperation;
    private IDisposable StartPointerOperation(int hitTest)
    {
        long id = Interlocked.Increment(ref pointerOperation);
        Queue(() =>
        {
            if (id != Interlocked.Read(ref pointerOperation) || !view.IsVisible ||
                view.TryGetPlatformHandle() is not { HandleDescriptor: "HWND" } platform) return;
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

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetCursorPos(out System.Drawing.Point cursor);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool PostMessageW(nint hwnd, uint message, nint wParam, nint lParam);
}
