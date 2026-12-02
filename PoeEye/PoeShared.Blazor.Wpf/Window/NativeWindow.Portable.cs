using System;
using System.Reactive.Linq;
using System.Windows.Input;
using PoeShared.Windowing.Wpf;
using W = PoeShared.Windowing;

namespace PoeShared.Blazor.Wpf;

partial class NativeWindow : W.IWindowDispatcher, W.IModalWindowHost, W.IWindowAutomationIdentity, W.IWindowAspectRatioController
{
    W.IWindowDispatcher W.INativeWindow.Dispatcher => this;
    bool W.IWindowDispatcher.CheckAccess() => Dispatcher.CheckAccess();
    void W.IWindowDispatcher.Post(Action action) => Dispatcher.BeginInvoke(action);
    public W.WindowCapabilities Capabilities => W.WindowCapabilities.ClickThrough | W.WindowCapabilities.ExternalOwner |
        W.WindowCapabilities.PreventActivation | W.WindowCapabilities.InteractiveAspectRatio;
    public W.WindowPlatformHandle GetPlatformHandle() => new("HWND", RegistryHandle);
    private W.INativeWindow owner;
    public W.INativeWindow Owner
    {
        get => System.Threading.Volatile.Read(ref owner);
        set => W.WindowOwnership.SetOwner(this, ref owner, value);
    }
    System.Windows.WindowState IBlazorWindowController.WindowState
    {
        get => WindowState == W.WindowState.FullScreen ? System.Windows.WindowState.Maximized : WindowState.ToWpfWindowState();
        set => WindowState = value.ToWindowState();
    }

    private Action fullscreenRestore;
    private W.WindowState? requestedPresentationState;
    private void ApplyPresentationState(WindowView window, W.WindowState state)
    {
        // SetWindowPos synchronously delivers window messages. A later state request can
        // arrive while the current transition is still restoring its saved rectangle.
        bool inTransition = requestedPresentationState.HasValue;
        requestedPresentationState = state;
        if (inTransition) return;
        try
        {
            do
            {
                state = requestedPresentationState.Value;
                SetPresentationState(window, state);
            } while (requestedPresentationState != state);
        }
        finally { requestedPresentationState = null; }
    }

    private void SetPresentationState(WindowView window, W.WindowState state)
    {
        if (state == W.WindowState.FullScreen)
        {
            if (window.WindowHandle == IntPtr.Zero) return;
            if (fullscreenRestore != null)
            {
                if (window.WindowState == System.Windows.WindowState.Minimized)
                    window.WindowState = System.Windows.WindowState.Normal;
                return;
            }
            window.WindowState = System.Windows.WindowState.Normal;
            var bounds = UnsafeNative.GetWindowRect(window.WindowHandle);
            fullscreenRestore = () =>
            {
                window.ResizeMode = ResizeMode;
                window.UpdateTitleBarDisplayMode(TitleBarDisplayMode);
                UnsafeNative.SetWindowRect(window.WindowHandle, bounds);
            };
            window.UpdateTitleBarDisplayMode(TitleBarDisplayMode.None);
            window.ResizeMode = System.Windows.ResizeMode.NoResize;
            var screen = System.Windows.Forms.Screen.FromHandle(window.WindowHandle).Bounds;
            UnsafeNative.SetWindowRect(window.WindowHandle, screen);
            return;
        }
        fullscreenRestore?.Invoke();
        fullscreenRestore = null;
        window.WindowState = state.ToWpfWindowState();
    }
    W.WindowRect W.INativeWindow.GetWindowRect() => GetWindowRect().ToWindowRect();
    void W.INativeWindow.SetWindowRect(W.WindowRect rect) => SetWindowRect(rect.ToDrawingRectangle());
    void W.INativeWindow.SetWindowPos(W.WindowPoint pos) => SetWindowPos(pos.ToDrawingPoint());
    void W.INativeWindow.SetWindowSize(W.WindowSize size) => SetWindowSize(size.ToDrawingSize());
    IDisposable W.IWindowController.EnableResize(W.WindowResizeDirection direction) => EnableResize((WindowResizeDirection)direction);
    W.WindowStartupLocation W.IWindowController.WindowStartupLocation { get => WindowStartupLocation.ToWindowStartupLocation(); set => WindowStartupLocation = value.ToWpfWindowStartupLocation(); }
    W.WindowResizeMode W.IWindowController.ResizeMode { get => ResizeMode.ToWindowResizeMode(); set => ResizeMode = value.ToWpfResizeMode(); }
    W.Argb32 W.IWindowController.BackgroundColor { get => BackgroundColor.ToArgb32(); set => BackgroundColor = value.ToWpfColor(); }
    W.Argb32 W.IWindowController.BorderColor { get => BorderColor.ToArgb32(); set => BorderColor = value.ToWpfColor(); }
    W.WindowInsets W.IWindowController.Padding { get => Padding.ToWindowInsets(); set => Padding = value.ToWpfThickness(); }
    W.WindowInsets W.IWindowController.BorderThickness { get => BorderThickness.ToWindowInsets(); set => BorderThickness = value.ToWpfThickness(); }
    W.TitleBarDisplayMode W.IWindowController.TitleBarDisplayMode { get => (W.TitleBarDisplayMode)TitleBarDisplayMode; set => TitleBarDisplayMode = (TitleBarDisplayMode)value; }

    private void RaisePortable(EventHandler<W.WindowKeyEventArgs> handlers, KeyEventArgs source)
    {
        if (handlers == null) return;
        var args = source.ToWindowEventArgs();
        handlers(this, args);
        source.Handled = args.Handled;
    }

    private void RaisePortable(EventHandler<W.WindowPointerEventArgs> handlers, MouseEventArgs source, System.Windows.IInputElement relativeTo)
    {
        if (handlers == null) return;
        var args = source.ToWindowEventArgs(relativeTo);
        handlers(this, args);
        source.Handled = args.Handled;
    }

    private event EventHandler<W.WindowKeyEventArgs> PortableKeyDown;
    event EventHandler<W.WindowKeyEventArgs> W.IWindowController.KeyDown
    {
        add => PortableKeyDown += value;
        remove => PortableKeyDown -= value;
    }
    IObservable<W.WindowKeyEventArgs> W.IWindowController.WhenKeyDown => Observable
        .FromEventPattern<W.WindowKeyEventArgs>(h => PortableKeyDown += h, h => PortableKeyDown -= h)
        .Select(e => e.EventArgs);

    private event EventHandler<W.WindowKeyEventArgs> PortableKeyUp;
    event EventHandler<W.WindowKeyEventArgs> W.IWindowController.KeyUp
    {
        add => PortableKeyUp += value;
        remove => PortableKeyUp -= value;
    }
    IObservable<W.WindowKeyEventArgs> W.IWindowController.WhenKeyUp => Observable
        .FromEventPattern<W.WindowKeyEventArgs>(h => PortableKeyUp += h, h => PortableKeyUp -= h)
        .Select(e => e.EventArgs);

    private event EventHandler<W.WindowKeyEventArgs> PortablePreviewKeyDown;
    event EventHandler<W.WindowKeyEventArgs> W.IWindowController.PreviewKeyDown
    {
        add => PortablePreviewKeyDown += value;
        remove => PortablePreviewKeyDown -= value;
    }
    IObservable<W.WindowKeyEventArgs> W.IWindowController.WhenPreviewKeyDown => Observable
        .FromEventPattern<W.WindowKeyEventArgs>(h => PortablePreviewKeyDown += h, h => PortablePreviewKeyDown -= h)
        .Select(e => e.EventArgs);

    private event EventHandler<W.WindowKeyEventArgs> PortablePreviewKeyUp;
    event EventHandler<W.WindowKeyEventArgs> W.IWindowController.PreviewKeyUp
    {
        add => PortablePreviewKeyUp += value;
        remove => PortablePreviewKeyUp -= value;
    }
    IObservable<W.WindowKeyEventArgs> W.IWindowController.WhenPreviewKeyUp => Observable
        .FromEventPattern<W.WindowKeyEventArgs>(h => PortablePreviewKeyUp += h, h => PortablePreviewKeyUp -= h)
        .Select(e => e.EventArgs);

    private event EventHandler<W.WindowPointerEventArgs> PortableMouseDown;
    event EventHandler<W.WindowPointerEventArgs> W.IWindowController.MouseDown
    {
        add => PortableMouseDown += value;
        remove => PortableMouseDown -= value;
    }
    IObservable<W.WindowPointerEventArgs> W.IWindowController.WhenMouseDown => Observable
        .FromEventPattern<W.WindowPointerEventArgs>(h => PortableMouseDown += h, h => PortableMouseDown -= h)
        .Select(e => e.EventArgs);

    private event EventHandler<W.WindowPointerEventArgs> PortableMouseUp;
    event EventHandler<W.WindowPointerEventArgs> W.IWindowController.MouseUp
    {
        add => PortableMouseUp += value;
        remove => PortableMouseUp -= value;
    }
    IObservable<W.WindowPointerEventArgs> W.IWindowController.WhenMouseUp => Observable
        .FromEventPattern<W.WindowPointerEventArgs>(h => PortableMouseUp += h, h => PortableMouseUp -= h)
        .Select(e => e.EventArgs);

    private event EventHandler<W.WindowPointerEventArgs> PortableMouseMove;
    event EventHandler<W.WindowPointerEventArgs> W.IWindowController.MouseMove
    {
        add => PortableMouseMove += value;
        remove => PortableMouseMove -= value;
    }
    IObservable<W.WindowPointerEventArgs> W.IWindowController.WhenMouseMove => Observable
        .FromEventPattern<W.WindowPointerEventArgs>(h => PortableMouseMove += h, h => PortableMouseMove -= h)
        .Select(e => e.EventArgs);

    private event EventHandler<W.WindowPointerEventArgs> PortablePreviewMouseDown;
    event EventHandler<W.WindowPointerEventArgs> W.IWindowController.PreviewMouseDown
    {
        add => PortablePreviewMouseDown += value;
        remove => PortablePreviewMouseDown -= value;
    }
    IObservable<W.WindowPointerEventArgs> W.IWindowController.WhenPreviewMouseDown => Observable
        .FromEventPattern<W.WindowPointerEventArgs>(h => PortablePreviewMouseDown += h, h => PortablePreviewMouseDown -= h)
        .Select(e => e.EventArgs);

    private event EventHandler<W.WindowPointerEventArgs> PortablePreviewMouseUp;
    event EventHandler<W.WindowPointerEventArgs> W.IWindowController.PreviewMouseUp
    {
        add => PortablePreviewMouseUp += value;
        remove => PortablePreviewMouseUp -= value;
    }
    IObservable<W.WindowPointerEventArgs> W.IWindowController.WhenPreviewMouseUp => Observable
        .FromEventPattern<W.WindowPointerEventArgs>(h => PortablePreviewMouseUp += h, h => PortablePreviewMouseUp -= h)
        .Select(e => e.EventArgs);

    private event EventHandler<W.WindowPointerEventArgs> PortablePreviewMouseMove;
    event EventHandler<W.WindowPointerEventArgs> W.IWindowController.PreviewMouseMove
    {
        add => PortablePreviewMouseMove += value;
        remove => PortablePreviewMouseMove -= value;
    }
    IObservable<W.WindowPointerEventArgs> W.IWindowController.WhenPreviewMouseMove => Observable
        .FromEventPattern<W.WindowPointerEventArgs>(h => PortablePreviewMouseMove += h, h => PortablePreviewMouseMove -= h)
        .Select(e => e.EventArgs);
}
