using INativeWindow = PoeShared.Windowing.INativeWindow;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Threading.Tasks;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using PInvoke;
using PoeShared.Blazor.Scaffolding;
using PoeShared.Blazor.Wpf.Automation;
using PoeShared.Blazor.Wpf.Scaffolding;
using PoeShared.Blazor.Wpf.Services;
using PoeShared.Logging;
using PoeShared.Modularity;
using PoeShared.Scaffolding;
using Unity;
using Color = System.Windows.Media.Color;
using Point = System.Drawing.Point;
using Size = System.Drawing.Size;

namespace PoeShared.Blazor.Wpf;

/// <summary>
/// Blazor-agnostic core of the thread-safe windowing model: dedicated dispatcher, single command channel
/// for all changes, timestamped property mirror (last-wins), lazily-created inner WPF window.
/// Hosts a data model rendered through WPF data templates.
/// <see cref="BlazorWindow"/> specializes this class with Blazor/WebView2 content.
/// Things to note:
/// - if Application is Shutting down, windows WILL NOT be created, this is in Window code. Need to track it.
/// </summary>
internal partial class NativeWindow : DisposableReactiveObjectWithLogger, INativeWindow, IBlazorWindowController, IBlazorWindowNativeController, IWindowAspectRatioController, IBlazorWindowMetroController, IBlazorWindowAutomationIdentity
{
    private static readonly Color DefaultBackgroundColor = Color.FromArgb(0xFF, 0x42, 0x42, 0x42);

    private readonly Lazy<WindowView> windowSupplier;
    private bool allowsTransparency = true;
    private TitleBarDisplayMode titleBarDisplayMode = TitleBarDisplayMode.Default;

    private readonly long windowId = BlazorWindowCounter.GetNext();

    private readonly PropertyValueHolder<int> windowLeft;
    private readonly PropertyValueHolder<int> windowWidth;
    private readonly PropertyValueHolder<int> windowTop;
    private readonly PropertyValueHolder<int> windowHeight;
    private readonly PropertyValueHolder<double?> windowTargetAspectRatio;
    private readonly PropertyValueHolder<string> windowTitle;

    private readonly PropertyValueHolder<int> windowMinWidth;
    private readonly PropertyValueHolder<int> windowMinHeight;
    private readonly PropertyValueHolder<int> windowMaxWidth;
    private readonly PropertyValueHolder<int> windowMaxHeight;
    private readonly PropertyValueHolder<bool> windowTopmost;
    private readonly PropertyValueHolder<bool> windowVisible;
    private readonly PropertyValueHolder<bool> showInTaskbar;
    private readonly PropertyValueHolder<bool> showActivated;
    private readonly object windowStateGate = new();
    private (PoeShared.Windowing.WindowState Value, TrackedPropertyUpdateSource Origin) windowState;
    private bool stateCommandsEnabled;
    private int queuedStateCommands;
    private readonly PropertyValueHolder<bool> noActivate;

    private readonly BlockingCollection<IWindowEvent> eventQueue;
    private readonly Dispatcher uiDispatcher;
    private bool suppressActivation;
    private bool EffectiveNoActivate => suppressActivation || NoActivate;
    private readonly TaskCompletionSource isClosedTcs;
    private readonly SerialDisposable dragAnchor;
    private readonly SerialDisposable windowSubscriptionAnchor;
    private bool isNativeWindowClosingOrClosed;

    // Logging throttling: limit certain verbose logs
    private readonly Stopwatch logThrottleStopwatch = Stopwatch.StartNew();
    private long lastSetPosLogMs;
    private long lastSetSizeLogMs;
    private long lastSetRectLogMs;

    public NativeWindow([OptionalDependency] Dispatcher dispatcher = null) : this("NWnd", dispatcher)
    {
    }

    private protected NativeWindow(string logPrefix, Dispatcher dispatcher)
    {
        Log.AddSuffix($"{logPrefix}#{windowId}");
        Log.Debug("New window is being created");
        isClosedTcs = new TaskCompletionSource();
        this.uiDispatcher = dispatcher ?? BlazorDispatcherProvider.Instance.GetOrAdd("BlazorWindow").Dispatcher;
        Modality = new PoeShared.Windowing.WindowModality(this,
            () => !RegistryClosed && User32.IsWindow(RegistryHandle) && !UnsafeNative.EnableWindow(RegistryHandle, false),
            () => { if (!RegistryClosed && User32.IsWindow(RegistryHandle)) UnsafeNative.EnableWindow(RegistryHandle, true); });
        windowSupplier = new Lazy<WindowView>(() => CreateWindow());
        eventQueue = new BlockingCollection<IWindowEvent>();
        dragAnchor = new SerialDisposable().AddTo(Anchors);
        windowSubscriptionAnchor = new SerialDisposable().AddTo(Anchors);
        NativeWindowRegistry.Instance.Register(this).AddTo(Anchors);

        Disposable.Create(() =>
        {
            try
            {
                MarkWindowAsClosingOrClosed("window disposal");
                DataContext = null;
                System.Threading.Volatile.Write(ref owner, null);

                if (!windowSupplier.IsValueCreated)
                {
                    return;
                }

                var window = windowSupplier.Value;
                if (window.Anchors.IsDisposed)
                {
                    return;
                }

                EnqueueUpdate(new DisposeWindowCommand());
            }
            catch (Exception e)
            {
                Log.Warn("Failed to dispose window", e);
            }
        }).AddTo(Anchors);

        windowLeft = new PropertyValueHolder<int>(this, nameof(Left)).AddTo(Anchors);
        windowTop = new PropertyValueHolder<int>(this, nameof(Top)).AddTo(Anchors);
        windowWidth = new PropertyValueHolder<int>(this, nameof(Width)).AddTo(Anchors);
        windowHeight = new PropertyValueHolder<int>(this, nameof(Height)).AddTo(Anchors);
        windowTargetAspectRatio = new PropertyValueHolder<double?>(this, nameof(TargetAspectRatio)).AddTo(Anchors);
        windowTitle = new PropertyValueHolder<string>(this, nameof(Title)).AddTo(Anchors);
        windowMinWidth = new PropertyValueHolder<int>(this, nameof(MinWidth)).AddTo(Anchors);
        windowMinHeight = new PropertyValueHolder<int>(this, nameof(MinHeight)).AddTo(Anchors);
        windowMaxWidth = new PropertyValueHolder<int>(this, nameof(MaxWidth)).AddTo(Anchors);
        windowMaxHeight = new PropertyValueHolder<int>(this, nameof(MaxHeight)).AddTo(Anchors);
        windowTopmost = new PropertyValueHolder<bool>(this, nameof(Topmost)).AddTo(Anchors);
        windowVisible = new PropertyValueHolder<bool>(this, nameof(IsVisible)).AddTo(Anchors);
        showInTaskbar = new PropertyValueHolder<bool>(this, nameof(ShowInTaskbar)).AddTo(Anchors);
        showActivated = new PropertyValueHolder<bool>(this, nameof(ShowActivated)).AddTo(Anchors);
        noActivate = new PropertyValueHolder<bool>(this, nameof(NoActivate)).AddTo(Anchors);

        ShowActivated = false;
        ShowInTaskbar = true;
        Width = 300;
        Height = 200;
        ShowMinButton = true;
        ShowMaxButton = true;
        ShowCloseButton = true;

        var whenLoadedSource = Observable
            .FromEventPattern<EventHandler, EventArgs>(h => Loaded += h, h => Loaded -= h)
            .Select(x => x.EventArgs)
            .Take(1)
            .Replay(1);
        whenLoadedSource.Connect().AddTo(Anchors);
        WhenLoaded = whenLoadedSource;

        var whenUnloadedSource = Observable
            .FromEventPattern<EventHandler, EventArgs>(h => Unloaded += h, h => Unloaded -= h)
            .Select(x => x.EventArgs)
            .Take(1)
            .Replay(1);
        whenUnloadedSource.Connect().AddTo(Anchors);
        WhenUnloaded = whenUnloadedSource;

        var whenClosedSource = Observable
            .FromEventPattern<EventHandler, EventArgs>(h => Closed += h, h => Closed -= h)
            .Select(x => x.EventArgs)
            .Take(1)
            .Replay(1);
        whenClosedSource.Connect().AddTo(Anchors);
        WhenClosed = whenClosedSource;

        WhenClosing =
            Observable
                .FromEventPattern<CancelEventHandler, CancelEventArgs>(h => Closing += h, h => Closing -= h)
                .Select(x => x.EventArgs)
                .Publish()
                .RefCount();

        WhenActivated =
            Observable
                .FromEventPattern<EventHandler, EventArgs>(h => Activated += h, h => Activated -= h)
                .Select(x => x.EventArgs)
                .Publish()
                .RefCount();

        WhenDeactivated =
            Observable
                .FromEventPattern<EventHandler, EventArgs>(h => Deactivated += h, h => Deactivated -= h)
                .Select(x => x.EventArgs)
                .Publish()
                .RefCount();

        WhenKeyDown =
            Observable
                .FromEventPattern<KeyEventHandler, KeyEventArgs>(h => KeyDown += h, h => KeyDown -= h)
                .Select(x => x.EventArgs)
                .Publish()
                .RefCount();

        WhenKeyUp =
            Observable
                .FromEventPattern<KeyEventHandler, KeyEventArgs>(h => KeyUp += h, h => KeyUp -= h)
                .Select(x => x.EventArgs)
                .Publish()
                .RefCount();

        WhenPreviewKeyDown =
            Observable
                .FromEventPattern<KeyEventHandler, KeyEventArgs>(h => PreviewKeyDown += h, h => PreviewKeyDown -= h)
                .Select(x => x.EventArgs)
                .Publish()
                .RefCount();

        WhenPreviewKeyUp =
            Observable
                .FromEventPattern<KeyEventHandler, KeyEventArgs>(h => PreviewKeyUp += h, h => PreviewKeyUp -= h)
                .Select(x => x.EventArgs)
                .Publish()
                .RefCount();

        WhenMouseDown =
            Observable
                .FromEventPattern<MouseButtonEventHandler, MouseButtonEventArgs>(h => MouseDown += h, h => MouseDown -= h)
                .Select(x => x.EventArgs)
                .Publish()
                .RefCount();

        WhenMouseUp =
            Observable
                .FromEventPattern<MouseButtonEventHandler, MouseButtonEventArgs>(h => MouseUp += h, h => MouseUp -= h)
                .Select(x => x.EventArgs)
                .Publish()
                .RefCount();

        WhenPreviewMouseDown =
            Observable
                .FromEventPattern<MouseButtonEventHandler, MouseButtonEventArgs>(h => PreviewMouseDown += h, h => PreviewMouseDown -= h)
                .Select(x => x.EventArgs)
                .Publish()
                .RefCount();

        WhenPreviewMouseUp =
            Observable
                .FromEventPattern<MouseButtonEventHandler, MouseButtonEventArgs>(h => PreviewMouseUp += h, h => PreviewMouseUp -= h)
                .Select(x => x.EventArgs)
                .Publish()
                .RefCount();

        WhenPreviewMouseMove =
            Observable
                .FromEventPattern<MouseEventHandler, MouseEventArgs>(h => PreviewMouseMove += h, h => PreviewMouseMove -= h)
                .Select(x => x.EventArgs)
                .Publish()
                .RefCount();

        WhenMouseMove =
            Observable
                .FromEventPattern<MouseEventHandler, MouseEventArgs>(h => MouseMove += h, h => MouseMove -= h)
                .Select(x => x.EventArgs)
                .Publish()
                .RefCount();

        WhenClosed.Subscribe(() =>
        {
            if (Anchors.IsDisposed)
            {
                return;
            }

            Log.Debug("Got Closed signal, disposing");
            Dispose();
        }).AddTo(Anchors);
    }

    /// <summary>Model presented by the selected view on its dispatcher.</summary>
    public object DataContext { get; set; }

    public string AutomationId { get; set; }

    public WindowStartupLocation WindowStartupLocation { get; set; } = WindowStartupLocation.CenterOwner;

    public IntPtr OwnerHandle { get; set; }

    public bool AutoOwner { get; set; } = true;

    public bool SuppressActivation
    {
        get => suppressActivation;
        set
        {
            if (suppressActivation == value)
            {
                return;
            }

            if (windowSupplier.IsValueCreated && windowSupplier.Value.WindowHandle != IntPtr.Zero)
            {
                Log.Warn($"Ignoring change to {nameof(SuppressActivation)} after the native window handle is created");
                return;
            }

            RaiseAndSetIfChanged(ref suppressActivation, value);
        }
    }

    public new IFluentLog Log => base.Log;

    public ResizeMode ResizeMode { get; set; } = ResizeMode.CanResizeWithGrip;

    public TitleBarDisplayMode TitleBarDisplayMode
    {
        get => titleBarDisplayMode;
        set
        {
            if (titleBarDisplayMode == value)
            {
                return;
            }

            if (!TryPrepareTitleBarDisplayMode(value))
            {
                return;
            }

            RaiseAndSetIfChanged(ref titleBarDisplayMode, value);
        }
    }

    public bool AllowsTransparency
    {
        get => allowsTransparency;
        set
        {
            if (allowsTransparency == value)
            {
                return;
            }

            if (TitleBarDisplayMode.ResolveForWpf() == TitleBarDisplayMode.System && value)
            {
                Log.Warn($"{nameof(AllowsTransparency)} cannot be enabled while {nameof(TitleBarDisplayMode)} is {TitleBarDisplayMode.System}");
                return;
            }

            if (windowSupplier.IsValueCreated && windowSupplier.Value.WindowHandle != IntPtr.Zero)
            {
                Log.Warn($"Ignoring change to {nameof(AllowsTransparency)} after the native window handle is created");
                return;
            }

            RaiseAndSetIfChanged(ref allowsTransparency, value);
        }
    }

    private bool TryPrepareTitleBarDisplayMode(TitleBarDisplayMode value)
    {
        if (value.ResolveForWpf() != TitleBarDisplayMode.System || !allowsTransparency)
        {
            return true;
        }

        if (windowSupplier.IsValueCreated && windowSupplier.Value.WindowHandle != IntPtr.Zero)
        {
            Log.Warn($"Ignoring change to {nameof(TitleBarDisplayMode)} after the native window handle is created because {nameof(AllowsTransparency)} is enabled");
            return false;
        }

        Log.Debug($"Disabling {nameof(AllowsTransparency)} because effective {nameof(TitleBarDisplayMode)} is {TitleBarDisplayMode.System}");
        RaiseAndSetIfChanged(ref allowsTransparency, false);
        return true;
    }

    public bool ShowInTaskbar
    {
        get => showInTaskbar.State.Value;
        set => showInTaskbar.SetValue(value, TrackedPropertyUpdateSource.External);
    }

    public bool ShowActivated
    {
        get => showActivated.State.Value;
        set => showActivated.SetValue(value, TrackedPropertyUpdateSource.External);
    }

    public PoeShared.Windowing.WindowState WindowState
    {
        get { lock (windowStateGate) return windowState.Value; }
        set => RequestWindowState(value, TrackedPropertyUpdateSource.External);
    }

    public bool NoActivate
    {
        get => noActivate.State.Value;
        set => noActivate.SetValue(value, TrackedPropertyUpdateSource.External);
    }

    public Thickness Padding { get; set; } = new(2);

    public Thickness BorderThickness { get; set; }

    public bool IsClickThrough { get; set; }

    public bool IsDebugMode { get; set; }

    public bool ShowCloseButton { get; set; }

    public bool ShowMinButton { get; set; }

    public bool ShowMaxButton { get; set; }

    public double Opacity { get; set; } = 1;

    public Color BackgroundColor { get; set; } = DefaultBackgroundColor;

    public Color BorderColor { get; set; }

    public bool IsVisible
    {
        get => windowVisible.State.Value;
        set => windowVisible.SetValue(value, TrackedPropertyUpdateSource.External);
    }

    public string Title
    {
        get => windowTitle.State.Value;
        set => windowTitle.SetValue(value, TrackedPropertyUpdateSource.External);
    }

    public bool Topmost
    {
        get => windowTopmost.State.Value;
        set => windowTopmost.SetValue(value, TrackedPropertyUpdateSource.External);
    }

    public int Left
    {
        get => windowLeft.State.Value;
        set => windowLeft.SetValue(value, TrackedPropertyUpdateSource.External);
    }

    public int Top
    {
        get => windowTop.State.Value;
        set => windowTop.SetValue(value, TrackedPropertyUpdateSource.External);
    }

    public int Width
    {
        get => windowWidth.State.Value;
        set
        {
            var aspectRatio = TargetAspectRatio;
            if (aspectRatio is > 0 && value > 0)
            {
                var derivedHeight = Math.Max(1, (int) Math.Round(value / aspectRatio.Value));
                windowHeight.SetValue(derivedHeight, TrackedPropertyUpdateSource.Internal);
            }

            windowWidth.SetValue(value, TrackedPropertyUpdateSource.External);
        }
    }

    public int Height
    {
        get => windowHeight.State.Value;
        set
        {
            var aspectRatio = TargetAspectRatio;
            if (aspectRatio is > 0 && value > 0)
            {
                var derivedWidth = Math.Max(1, (int) Math.Round(value * aspectRatio.Value));
                windowWidth.SetValue(derivedWidth, TrackedPropertyUpdateSource.Internal);
            }

            windowHeight.SetValue(value, TrackedPropertyUpdateSource.External);
        }
    }

    public double? TargetAspectRatio
    {
        get => windowTargetAspectRatio.State.Value;
        set
        {
            var normalizedValue = value is > 0 && double.IsFinite(value.Value) ? value : null;
            if (windowTargetAspectRatio.State.Value == normalizedValue)
            {
                return;
            }

            windowTargetAspectRatio.SetValue(normalizedValue, TrackedPropertyUpdateSource.External);
            if (normalizedValue is > 0 && Width > 0)
            {
                ApplyInternallyConstrainedSize(new Size(Width, Math.Max(1, (int) Math.Round(Width / normalizedValue.Value))));
            }
        }
    }

    public int MinWidth
    {
        get => windowMinWidth.State.Value;
        set => windowMinWidth.SetValue(value, TrackedPropertyUpdateSource.External);
    }

    public int MinHeight
    {
        get => windowMinHeight.State.Value;
        set => windowMinHeight.SetValue(value, TrackedPropertyUpdateSource.External);
    }

    public int MaxWidth
    {
        get => windowMaxWidth.State.Value;
        set => windowMaxWidth.SetValue(value, TrackedPropertyUpdateSource.External);
    }

    public int MaxHeight
    {
        get => windowMaxHeight.State.Value;
        set => windowMaxHeight.SetValue(value, TrackedPropertyUpdateSource.External);
    }

    public IObservable<KeyEventArgs> WhenKeyDown { get; }
    public IObservable<KeyEventArgs> WhenKeyUp { get; }
    public IObservable<KeyEventArgs> WhenPreviewKeyDown { get; }
    public IObservable<KeyEventArgs> WhenPreviewKeyUp { get; }
    public IObservable<MouseButtonEventArgs> WhenMouseDown { get; }
    public IObservable<MouseButtonEventArgs> WhenMouseUp { get; }
    public IObservable<MouseEventArgs> WhenMouseMove { get; }
    public IObservable<MouseButtonEventArgs> WhenPreviewMouseDown { get; }
    public IObservable<MouseButtonEventArgs> WhenPreviewMouseUp { get; }
    public IObservable<MouseEventArgs> WhenPreviewMouseMove { get; }
    public IObservable<EventArgs> WhenLoaded { get; }
    public IObservable<EventArgs> WhenUnloaded { get; }
    public IObservable<EventArgs> WhenClosed { get; }
    public IObservable<CancelEventArgs> WhenClosing { get; }
    public IObservable<EventArgs> WhenActivated { get; }
    public IObservable<EventArgs> WhenDeactivated { get; }

    public event MouseButtonEventHandler MouseDown;
    public event MouseButtonEventHandler MouseUp;
    public event MouseButtonEventHandler PreviewMouseDown;
    public event MouseButtonEventHandler PreviewMouseUp;
    public event MouseEventHandler MouseMove;
    public event MouseEventHandler PreviewMouseMove;
    public event KeyEventHandler KeyDown;
    public event KeyEventHandler KeyUp;
    public event KeyEventHandler PreviewKeyDown;
    public event KeyEventHandler PreviewKeyUp;
    public event CancelEventHandler Closing;
    public event EventHandler Activated;
    public event EventHandler Deactivated;
    public event EventHandler Loaded;
    public event EventHandler Unloaded;
    public event EventHandler Closed;

    public void BeginInvoke(Action action)
    {
        using var resetEvent = new ManualResetEventSlim();
        EnqueueUpdate(new InvokeCommand(action, resetEvent, DateTimeOffset.Now));
    }

    public void WaitForIdle(TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        using var resetEvent = new ManualResetEventSlim();
        EnqueueUpdate(new WaitForIdleCommand(resetEvent, DateTimeOffset.Now));

        Log.Debug($"Enqueueing WaitForIdle command");
        if (timeout > TimeSpan.Zero)
        {
            Log.Debug($"Awaiting for window being idle, timeout: {timeout}");
            resetEvent.Wait(timeout);
        }
        else
        {
            Log.Debug($"Awaiting for window being idle without timeout");
            resetEvent.Wait();
        }

        var elapsed = sw.Elapsed;
        Log.Debug($"All events in the queue have been processed, elapsed: {elapsed.TotalMilliseconds:F0}ms ({elapsed.Ticks:F0} ticks)");
    }

    public void Minimize()
    {
        Log.Debug("Enqueueing Minimize command");
        RequestWindowState(PoeShared.Windowing.WindowState.Minimized);
    }

    public void Maximize()
    {
        Log.Debug("Enqueueing Maximize command");
        RequestWindowState(PoeShared.Windowing.WindowState.Maximized);
    }

    public void Restore()
    {
        Log.Debug("Enqueueing Restore command");
        RequestWindowState(PoeShared.Windowing.WindowState.Normal);
    }

    private void RequestWindowState(PoeShared.Windowing.WindowState state, TrackedPropertyUpdateSource origin = TrackedPropertyUpdateSource.Internal)
    {
        bool dispatch, notify;
        lock (windowStateGate)
        {
            if (Anchors.IsDisposed) return;
            notify = windowState != (state, origin) && origin == TrackedPropertyUpdateSource.Internal;
            windowState = (state, origin);
            // Scalar configuration stays cold. Explicit commands can materialize a view.
            dispatch = stateCommandsEnabled || origin == TrackedPropertyUpdateSource.Internal;
            if (dispatch)
            {
                queuedStateCommands++;
                eventQueue.Add(new SetWindowState(state));
            }
        }
        try { if (notify) RaisePropertyChanged(nameof(WindowState)); }
        finally { if (dispatch) EnqueueUpdate().AndForget(); }
    }

    private void ObserveWindowState(PoeShared.Windowing.WindowState state)
    {
        lock (windowStateGate)
        {
            if (queuedStateCommands != 0 || windowState == (state, TrackedPropertyUpdateSource.Internal)) return;
            windowState = (state, TrackedPropertyUpdateSource.Internal);
        }
        RaisePropertyChanged(nameof(WindowState));
    }

    public void Hide()
    {
        Log.Debug("Enqueueing Hide command");
        EnqueueUpdate(new SetVisibleCommand(false));
    }

    public void Show()
    {
        EnsureNotDisposed();
        EnqueueUpdate(new SetVisibleCommand(true));

        Log.Debug("Showing window in non-blocking way");
    }

    public void Activate()
    {
        Log.Debug("Enqueueing Activate command");
        EnqueueUpdate(new ActivateCommand());
    }

    public void ShowDialog(CancellationToken cancellationToken = default)
    {
        EnsureNotDisposed();
        Log.Debug($"Showing window in modal blocking way, current state: {{IsVisible={IsVisible}, StartupLocation={WindowStartupLocation}, Title={Title}}}");
        var completionSource = new TaskCompletionSource<bool>();
        EnqueueUpdate(new ShowDialogCommand(cancellationToken, completionSource));
        try
        {
            Log.Debug("Awaiting for the window to be closed");
            // A modal call on a UI dispatcher must keep pumping, including when the actual
            // dialog belongs to another dispatcher. Completion includes restoring its owner.
            var callerDispatcher = Dispatcher.FromThread(Thread.CurrentThread);
            if (!completionSource.Task.IsCompleted && callerDispatcher != null)
            {
                var frame = new DispatcherFrame();
                _ = completionSource.Task.ContinueWith(_ =>
                    callerDispatcher.BeginInvoke(new Action(() => frame.Continue = false)), TaskScheduler.Default);
                Dispatcher.PushFrame(frame);
            }
            completionSource.Task.GetAwaiter().GetResult();
            Log.Debug("Modal dialog completed successfully");
        }
        catch (OperationCanceledException)
        {
            Log.Debug("Wait was cancelled");
        }
        catch (Exception e)
        {
            Log.Warn("Modal dialog failed while waiting for completion", e);
            throw;
        }
    }

    public void Close()
    {
        EnsureNotDisposed();
        Log.Debug("Closing the window");
        EnqueueUpdate(new CloseCommand());
    }

    public IDisposable EnableDragMove()
    {
        EnsureNotDisposed();
        Log.Debug("Starts dragging the window");
        // Keep drag start serialized with the rest of the window command queue.
        var anchor = new CompositeDisposable();
        EnqueueUpdate(new StartDragCommand(anchor));
        return anchor;
    }

    public IDisposable EnableResize(WindowResizeDirection direction)
    {
        EnsureNotDisposed();
        Log.Debug($"Starts resizing the window from {direction}");
        // Keep resize start serialized with the rest of the window command queue.
        var anchor = new CompositeDisposable();
        EnqueueUpdate(new StartResizeCommand(direction, anchor));
        return anchor;
    }

    public Dispatcher Dispatcher => uiDispatcher;

    public IntPtr GetWindowHandle()
    {
        var window = GetWindowOrThrow();
        return window.WindowHandle;
    }

    public Window GetWindow()
    {
        return GetOrCreate();
    }

    public Rectangle GetWindowRect()
    {
        return new Rectangle(Left, Top, Width, Height);
    }

    public void SetWindowRect(Rectangle rect)
    {
        if (ShouldLogThrottled(ref lastSetRectLogMs))
        {
            Log.Debug($"Setting window rect to {rect} from {new Rectangle(Left, Top, Width, Height)}");
        }
        windowLeft.SetValue(rect.Left, TrackedPropertyUpdateSource.Internal);
        windowTop.SetValue(rect.Top, TrackedPropertyUpdateSource.Internal);
        windowWidth.SetValue(rect.Width, TrackedPropertyUpdateSource.Internal);
        windowHeight.SetValue(rect.Height, TrackedPropertyUpdateSource.Internal);
        EnqueueUpdate(new SetWindowRectCommand(rect));
    }

    public void SetWindowSize(Size windowSize)
    {
        if (ShouldLogThrottled(ref lastSetSizeLogMs))
        {
            Log.Debug($"Resizing window to {windowSize} from {new Size(Width, Height)}");
        }
        windowWidth.SetValue(windowSize.Width, TrackedPropertyUpdateSource.Internal);
        windowHeight.SetValue(windowSize.Height, TrackedPropertyUpdateSource.Internal);
        EnqueueUpdate(new SetWindowSizeCommand(windowSize));
    }

    private void ApplyInternallyConstrainedSize(Size windowSize)
    {
        if (Width == windowSize.Width && Height == windowSize.Height)
        {
            return;
        }

        // This full size is policy-derived, so this method owns its single native command.
        // Scalar Width/Height setters must keep the requested axis External instead.
        windowWidth.SetValue(windowSize.Width, TrackedPropertyUpdateSource.Internal);
        windowHeight.SetValue(windowSize.Height, TrackedPropertyUpdateSource.Internal);
        if (windowSupplier.IsValueCreated)
        {
            EnqueueUpdate(new SetWindowSizeCommand(windowSize));
        }
    }

    public void SetWindowPos(Point windowPos)
    {
        if (ShouldLogThrottled(ref lastSetPosLogMs))
        {
            Log.Debug($"Moving window to {windowPos} from {new Point(Left, Top)}");
        }
        windowLeft.SetValue(windowPos.X, TrackedPropertyUpdateSource.Internal);
        windowTop.SetValue(windowPos.Y, TrackedPropertyUpdateSource.Internal);
        EnqueueUpdate(new SetWindowPosCommand(windowPos));
    }

    private ReactiveWindow GetWindowOrThrow()
    {
        //important! We do not check any states here, window could be even Disposed at this point
        if (!windowSupplier.IsValueCreated)
        {
            throw new InvalidOperationException("Window is not created yet");
        }

        return windowSupplier.Value;
    }

    private protected void EnqueueUpdate(IWindowEvent windowEvent)
    {
        eventQueue.Add(windowEvent);
        EnqueueUpdate(allowNestedDispatch: windowEvent is ShowDialogCommand or WaitForIdleCommand or InvokeCommand).AndForget();
    }

    private async Task EnqueueUpdate(bool allowNestedDispatch = false)
    {
        // Win32 sends position notifications before SetWindowPos returns. Don't let
        // those notifications drain later commands or signal a worker's idle barrier early.
        if (uiDispatcher.CheckAccess() && (allowNestedDispatch || !requestedPresentationState.HasValue))
        {
            HandleUpdate();
        }
        else
        {
            await uiDispatcher.InvokeAsync(HandleUpdate);
        }
    }

    private WindowView GetOrCreate()
    {
        WindowView window;
        if (!windowSupplier.IsValueCreated)
        {
            window = windowSupplier.Value;
            Log.Debug($"Subscribing to window {window}, events in queue: {eventQueue.Count}");
            windowSubscriptionAnchor.Disposable = SubscribeToWindow(Log, window)
                .SubscribeSafe(x =>
                {
                    EnqueueUpdate(x);
                }, Log.HandleUiException);
            Log.Debug("Window view created and subscribed successfully");
        }
        else
        {
            window = windowSupplier.Value;
        }

        return window;
    }
    
    private bool ShouldLogThrottled(ref long lastLogMs, long minIntervalMs = 1000)
    {
        var now = logThrottleStopwatch.ElapsedMilliseconds;
        var last = Interlocked.Read(ref lastLogMs);
        if (now - last >= minIntervalMs)
        {
            Interlocked.Exchange(ref lastLogMs, now);
            return true;
        }

        return false;
    }

    private void HandleUpdate()
    {
        uiDispatcher.VerifyAccess();

        if (eventQueue.Count <= 0)
        {
            return;
        }
        
        try
        {
            while (eventQueue.TryTake(out var windowEvent))
            {
                try
                {
                    HandleEvent(windowEvent);
                }
                catch (Exception e)
                {
                    throw new InvalidStateException($"Failed to process event: {windowEvent}", e);
                }
            }
        }
        catch (Exception e)
        {
            if (Anchors.IsDisposed && e is ObjectDisposedException || e.InnerException is ObjectDisposedException)
            {
                Log.Warn("Disposal exception occurred after window has already been disposed");
            }
            Log.Error("Critical error in Window message queue", e);
            if (!isClosedTcs.TrySetException(e))
            {
                Log.Warn($"Failed to notify about exception, tcs: {isClosedTcs}");
            }

            throw;
        }
    }

    private void MarkWindowAsClosingOrClosed(string reason)
    {
        if (!isClosedTcs.TrySetResult())
        {
            Log.Debug($"Could not mark window as closing or closed ({reason}), tcs: {isClosedTcs}");
        }
    }

    private WindowView CreateWindow()
    {
        uiDispatcher.VerifyAccess();

        var window = CreateWindowView();
        window.WindowStartupLocation = WindowStartupLocation;

        //do not add window to Anchors! It must be disposed by DisposeWindow command
        return window;
    }

    /// <summary>
    /// Creates the inner WPF window view. Invoked lazily on the window's own UI thread.
    /// Subclasses provide their own view (e.g. Blazor-hosting view).
    /// </summary>
    private protected virtual WindowView CreateWindowView()
    {
        return new NativeWindowView(this);
    }

    private async Task ShowDialogCore(WindowView window, CancellationToken cancellationToken)
    {
        uiDispatcher.VerifyAccess();

        if (window.IsVisible || modalPresentationPending)
        {
            Log.Warn("Cannot show modal dialog because the target window is already visible");
            throw new InvalidOperationException("Cannot show a visible window as a dialog.");
        }

        PreparePresentation(window);
        modalPresentationPending = true;
        visibilityAfterModal = null;
        var dialogOwnerHandle = Volatile.Read(ref appliedOwnerHandle);
        NativeWindowRegistry.Instance.TryGetWindow(dialogOwnerHandle, out var registeredOwner);
        IAsyncDisposable ownerLease = null;
        var disabledThreadWindows = new List<NativeWindow>();
        try
        {
            if (dialogOwnerHandle != IntPtr.Zero)
            {
                Log.Debug($"Assigning dialog owner handle: {dialogOwnerHandle.ToHexadecimal()}");
                ownerLease = await PoeShared.Windowing.WindowModality.BlockOwnerAsync(new("HWND", dialogOwnerHandle),
                    () => !UnsafeNative.EnableWindow(dialogOwnerHandle, false),
                    () => UnsafeNative.EnableWindow(dialogOwnerHandle, true));
            }
            else
            {
                Log.Debug("Showing modal dialog without owner handle");
            }

            // Hide/Close/Dispose may have run while the owner was being acquired.
            if (visibilityAfterModal.HasValue || RegistryClosed) return;

            // WPF disables visible thread siblings too. Include already-disabled registered windows
            // so overlapping thread-modal and owner-modal lifetimes share the same restoration count.
            // Do not yield between this snapshot and ShowDialog: WPF must see this set disabled.
            foreach (var sibling in NativeWindowRegistry.Instance.GetWindows())
            {
                if (ReferenceEquals(sibling, this) || ReferenceEquals(sibling, registeredOwner)
                    || sibling.uiDispatcher != uiDispatcher || !User32.IsWindowVisible(sibling.RegistryHandle)) continue;
                sibling.Modality.Acquire();
                disabledThreadWindows.Add(sibling);
            }

            using var cancellationAnchor = cancellationToken.Register(() =>
            {
                try
                {
                    Log.Debug("Cancellation requested while modal dialog is open, closing modal window");
                    window.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                    {
                        if (!window.IsDisposed)
                        {
                            Log.Debug("Closing modal window because cancellation token was cancelled");
                            window.Close();
                        }
                        else
                        {
                            Log.Debug("Modal window was already disposed when cancellation was processed");
                        }
                    }));
                }
                catch (Exception e)
                {
                    Log.Warn("Failed to close modal window on cancellation", e);
                }
            });

            Log.Debug("Entering native WPF ShowDialog()");
            using var presentation = PoeShared.Windowing.WindowOwnership.PresentDialog(this, new("HWND", dialogOwnerHandle));
            window.ShowDialog();
            Log.Debug("Native WPF ShowDialog() has returned");
        }
        finally
        {
            foreach (var sibling in disabledThreadWindows) sibling.Modality.Release();
            if (ownerLease != null) await ownerLease.DisposeAsync();

            modalPresentationPending = false;
            var showAfterModal = visibilityAfterModal == true;
            visibilityAfterModal = null;
            if (showAfterModal) HandleEvent(new SetVisibleCommand(true));
        }
    }

    private void ActivateWindowWhenReady(WindowView window, string reason)
    {
        uiDispatcher.VerifyAccess();

        if (window == null || window.IsDisposed)
        {
            return;
        }

        void ActivateCore()
        {
            if (window.IsDisposed || !window.IsVisible || EffectiveNoActivate)
            {
                return;
            }

            try
            {
                UnsafeNative.SetForegroundWindow(window.WindowHandle);
            }
            catch (InvalidOperationException e)
            {
                Log.Warn($"Failed to activate window during {reason}", e);
            }
        }

        if (window.IsLoaded)
        {
            window.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(ActivateCore));
            return;
        }

        window.WhenLoaded()
            .Take(1)
            .Subscribe(_ => window.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(ActivateCore)))
            .AddTo(window.Anchors);
    }
}
