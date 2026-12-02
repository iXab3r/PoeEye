using System.Diagnostics.CodeAnalysis;
using System.ComponentModel;
using System.Drawing;
using System.Reactive.Disposables;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using PoeShared.Scaffolding;
using Unity;
using Unity.Lifetime;
using View = Avalonia.Controls.Window;

namespace PoeShared.Windowing;

/// <summary>Thread-safe window controller. The platform view is materialized on the Avalonia UI thread.</summary>
public sealed partial class AvaloniaNativeWindow : IAvaloniaWindowHost, IModalWindowHost, IWindowDispatcher, IWindowAspectRatioController, IWindowAutomationIdentity
{
    private bool handleCreated;
    private View? attachedView;
    private readonly Func<Type, Avalonia.Controls.Control>? resolveContent;
    private readonly IUnityContainer? defaultContainer;
    private readonly CompositeDisposable uiResources = new();
    private IUnityContainer? appliedContainer, scopeParent, contentScope;
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)]
    private Type? appliedBodyType, appliedTitleType;
    private AvaloniaWindowAccessor? accessor;

    public IUnityContainer? Container
    {
        get => Read<IUnityContainer?>();
        set => Write(value, () =>
        {
            appliedContainer = value;
            var parent = value ?? defaultContainer;
            if (ReferenceEquals(scopeParent, parent)) return;
            ReplaceContentScope(parent);
            if (appliedBodyType is { } type && !typeof(View).IsAssignableFrom(type))
            {
                SetBody(CreateContent(type));
            }
            if (titleBar != null) titleBar.Content = CreateContent(appliedTitleType);
        });
    }

    private Avalonia.Controls.Control ResolveView([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type)
    {
        var parent = appliedContainer ?? defaultContainer;
        if (parent == null)
            return (resolveContent ?? throw new InvalidOperationException("No window content resolver was configured."))(type);
        if (!ReferenceEquals(scopeParent, parent)) ReplaceContentScope(parent);
        var registry = contentScope!;
        return (Avalonia.Controls.Control)(registry.IsRegistered(type, AvaloniaWindowRegistrations.Shell)
            ? registry.Resolve(type, AvaloniaWindowRegistrations.Shell) : registry.Resolve(type));
    }

    private void ReplaceContentScope(IUnityContainer? parent)
    {
        if (parent == null)
        {
            scopeParent = contentScope = null;
            accessor = null;
            return;
        }
        var scope = parent.CreateChildContainer();
        uiResources.Add(scope);
        scope.RegisterInstance<INativeWindow>(this, new ExternallyControlledLifetimeManager());
        scope.RegisterInstance<IWindowController>(this, new ExternallyControlledLifetimeManager());
        accessor = new AvaloniaWindowAccessor(this);
        scope.RegisterInstance<IAvaloniaWindowAccessor>(accessor);
        contentScope = scope;
        scopeParent = parent;
    }
    private View view
    {
        get
        {
            ObjectDisposedException.ThrowIf(closed, this);
            if (attachedView != null) return attachedView;
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(closed || disposing, this);
                if (materializing) throw new InvalidOperationException("Reentrant native window construction.");
                materializing = true;
            }
            View created;
            try { created = CreateView(); }
            finally
            {
                bool release;
                lock (gate)
                {
                    materializing = false;
                    release = disposeAfterCreation;
                    disposeAfterCreation = false;
                }
                if (release) ReleaseView(attachedView);
            }
            ObjectDisposedException.ThrowIf(disposing, this);
            return created;
        }
    }

    internal AvaloniaNativeWindow(IUnityContainer container) : this() => defaultContainer = container;

    public AvaloniaNativeWindow(Func<Type, Avalonia.Controls.Control> resolveContent) : this() => this.resolveContent = resolveContent;

    private AvaloniaNativeWindow()
    {
        RegisterUiCleanup();
        values[nameof(AllowsTransparency)] = true;
        values[nameof(BackgroundColor)] = new Argb32(255, 66, 66, 66);
        values[nameof(Padding)] = new WindowInsets(2);
        values[nameof(Width)] = 300;
        values[nameof(Height)] = 200;
        values[nameof(ShowActivated)] = false;
        values[nameof(ResizeMode)] = WindowResizeMode.CanResizeWithGrip;
        Modality = new WindowModality(this, DisableInput, EnableInput);
        values[nameof(WindowStartupLocation)] = WindowStartupLocation.CenterOwner;
    }

    public View GetOrCreateView()
    {
        Dispatcher.UIThread.VerifyAccess();
        ObjectDisposedException.ThrowIf(closed || disposing, this);
        var result = view;
        Dispatch();
        return result;
    }

    private View CreateView()
    {
        Dispatcher.UIThread.VerifyAccess();
        ObjectDisposedException.ThrowIf(closed || disposing, this);
        appliedContainer = Container;
        if ((appliedContainer ?? defaultContainer) is { } parent && !ReferenceEquals(scopeParent, parent))
            ReplaceContentScope(parent);
        if (ViewType is { } type && typeof(View).IsAssignableFrom(type))
        {
            var shell = (View)ResolveView(type);
            shell.ShowActivated = ShowActivated;
            Attach(shell, snapshot: true);
            return shell;
        }
        var window = new View
        {
            Background = Brush(BackgroundColor), Padding = Convert(Padding),
            TransparencyLevelHint = AllowsTransparency && TitleBarDisplayMode.ResolveForAvalonia() != TitleBarDisplayMode.System
                ? [WindowTransparencyLevel.Transparent] : [WindowTransparencyLevel.None],
            Width = 300, Height = 200, ShowActivated = false,
            WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterOwner
        };
        Attach(window, snapshot: false);
        return window;
    }

    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)]
    public Type? ViewType
    {
        [UnconditionalSuppressMessage("Trimming", "IL2073", Justification = "The property bag entry is written only by this annotated setter.")]
        get => Read<Type?>();
        set
        {
            if (value != null && !typeof(Avalonia.Controls.Control).IsAssignableFrom(value))
                throw new ArgumentException("Expected an Avalonia Control type.", nameof(value));
            if (value != null && typeof(View).IsAssignableFrom(value) && attachedView != null)
                throw new InvalidOperationException("Set the shell type before creating its native view.");
            Write(value, () =>
            {
                appliedBodyType = value;
                if (value != null && typeof(View).IsAssignableFrom(value)) return;
                SetBody(CreateContent(value));
            });
        }
    }

    private DockPanel? layout;
    private ContentControl? body, titleBar;

    private Avalonia.Controls.Control? CreateContent([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type? type) => type == null ? null :
        ResolveView(type);

    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)]
    public Type? ViewTypeForTitleBar
    {
        [UnconditionalSuppressMessage("Trimming", "IL2073", Justification = "The property bag entry is written only by this annotated setter.")]
        get => Read<Type?>();
        set
        {
            if (value != null && (!typeof(Avalonia.Controls.Control).IsAssignableFrom(value) || typeof(View).IsAssignableFrom(value)))
                throw new ArgumentException("Expected an Avalonia content control.", nameof(value));
            Write(value, () =>
            {
                appliedTitleType = value;
                if (layout == null && value == null) return;
                EnsureLayout();
                titleBar!.Content = CreateContent(value);
                ApplyCaption();
            });
        }
    }

    public string AutomationId
    {
        get => Read<string>(null!);
        set => Write(value, () => Avalonia.Automation.AutomationProperties.SetAutomationId(view, value));
    }

    public object? DataContext
    {
        get => Read<object?>();
        set => Write(value, () => view.DataContext = value);
    }
    private readonly object gate = new();
    private enum CommandKind { Property, Window, Callback }
    private sealed record Command(Action Apply, Action<Exception>? Reject = null, CommandKind Kind = CommandKind.Property);
    private readonly Queue<Command> deferredProperties = new();
    private volatile bool disposing;
    private bool materializing, disposeAfterCreation;
    private readonly Queue<Command> commands = new();
    private readonly Dictionary<string, object?> values = new();
    private readonly Dictionary<string, long> pending = new();
    private long revision;
    private bool posted, draining;
    private volatile bool closed;
    private Exception? commandError;

    public AvaloniaNativeWindow(View view)
    {
        Modality = new WindowModality(this, DisableInput, EnableInput);
        RegisterUiCleanup();
        Attach(view);
    }

    private void RegisterUiCleanup() => Anchors.Add(Disposable.Create(() =>
    {
        if (uiResources.Count == 0 || Dispatcher.UIThread.CheckAccess()) uiResources.Dispose();
        else Dispatcher.UIThread.Post(uiResources.Dispose);
    }));

    public void Attach(View window)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (attachedView != null) throw new InvalidOperationException("Controller already owns a window.");
        Attach(window, snapshot: true);
        Dispatch();
    }

    private void Attach(View view, bool snapshot)
    {
        Dispatcher.UIThread.VerifyAccess();
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closed || (disposing && !materializing), this);
            attachedView = view;
            handleCreated = view.TryGetPlatformHandle()?.Handle is not (null or 0);
        }

        Anchors.Add(surfaceRegistration);
        SnapshotSurface();
        windows.RemoveAll(entry => !entry.TryGetTarget(out _));
        windows.Add(new(this));
        appliedTopmost = view.Topmost;
        appliedShowActivated = view.ShowActivated;
        if (snapshot) Snapshot();
        view.Opened += (_, _) => { SnapshotSurface(); lock (gate) handleCreated |= view.TryGetPlatformHandle()?.Handle is not (null or 0); };
        view.PropertyChanged += ViewChanged;
        view.Opened += ReapplySizeLimits;
        view.ScalingChanged += ReapplySizeLimits;
        view.PositionChanged += PositionChanged;
        view.Resized += OnResized;
        view.Closing += OnClosing;
        view.Closed += OnClosed;
        SubscribeInput();
        if (view.TryGetPlatformHandle()?.HandleDescriptor == "HWND")
        {
            Win32Properties.AddWndProcHookCallback(view, ConstrainInteractiveResize);
            uiResources.Add(Disposable.Create(() => Win32Properties.RemoveWndProcHookCallback(view, ConstrainInteractiveResize)));
        }
    }

    IWindowDispatcher INativeWindow.Dispatcher => this;
    bool IWindowDispatcher.CheckAccess() => Dispatcher.UIThread.CheckAccess();
    void IWindowDispatcher.Post(Action action) => Dispatcher.UIThread.Post(action);
    public WindowCapabilities Capabilities => OperatingSystem.IsWindows()
        ? WindowCapabilities.ClickThrough | WindowCapabilities.ExternalOwner | WindowCapabilities.PreventActivation | WindowCapabilities.InteractiveAspectRatio
        : WindowCapabilities.None;

    private sealed record NativeSurface(WindowPlatformHandle Handle);
    private NativeSurface? surface;
    private readonly SerialDisposable surfaceRegistration = new();
    private void SnapshotSurface()
    {
        var handle = view.TryGetPlatformHandle();
        var next = handle == null ? null : new NativeSurface(new(handle.HandleDescriptor ?? "", handle.Handle));
        if (Equals(Volatile.Read(ref surface), next)) return;
        Volatile.Write(ref surface, next);
        surfaceRegistration.Disposable = next == null ? null : WindowOwnership.Register(this, next.Handle);
    }
    public WindowPlatformHandle GetPlatformHandle() => Volatile.Read(ref surface)?.Handle ?? default;

    public CompositeDisposable Anchors { get; } = new();
    public event PropertyChangedEventHandler? PropertyChanged;
    public void RaisePropertyChanged(string? propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    private T Read<T>(T fallback = default!, [CallerMemberName] string key = "")
    {
        lock (gate) return values.TryGetValue(key, out var value) ? (T)value! : fallback;
    }

    private void Write<T>(T value, Action apply, [CallerMemberName] string key = "", Func<bool>? allowed = null, bool present = false)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closed || disposing, this);
            if (allowed != null && !allowed()) return;
            if (values.TryGetValue(key, out var old) && Equals(old, value) &&
                (attachedView != null || pending.ContainsKey(key))) return;
            values[key] = value;
            long version = pending[key] = ++revision;
            commands.Enqueue(new(() =>
            {
                try { apply(); }
                finally
                {
                    lock (gate)
                        if (pending.GetValueOrDefault(key) == version) pending.Remove(key);
                }
            }, Kind: present ? CommandKind.Window : CommandKind.Property));
        }
        try { RaisePropertyChanged(key); }
        finally { DispatchProperty(); }
    }

    private void Remember<T>(string key, T value)
    {
        lock (gate)
        {
            if (pending.ContainsKey(key) || (values.TryGetValue(key, out var old) && Equals(old, value))) return;
            values[key] = value;
        }
        RaisePropertyChanged(key);
    }

    private void DispatchProperty()
    {
        // Cold controllers keep property commands in order until an operation needs the platform view.
        if (Volatile.Read(ref attachedView) != null) Dispatch();
    }

    private void Dispatch()
    {
        if (Dispatcher.UIThread.CheckAccess()) { Drain(); return; }
        lock (gate)
        {
            if (posted) return;
            posted = true;
        }
        Dispatcher.UIThread.Post(Drain);
    }

    private void Drain()
    {
        if (draining || closed || disposing) return;
        draining = true;
        try
        {
            while (true)
            {
                Command? command;
                lock (gate)
                {
                    var source = attachedView != null && deferredProperties.Count != 0 ? deferredProperties : commands;
                    if (!source.TryDequeue(out command)) { posted = false; break; }
                    if (attachedView == null && command.Kind == CommandKind.Property)
                    {
                        deferredProperties.Enqueue(command);
                        continue;
                    }
                }
                try
                {
                    if (command.Kind == CommandKind.Window && attachedView == null)
                    {
                        _ = view;
                        while (true)
                        {
                            Command? property;
                            lock (gate) { if (!deferredProperties.TryDequeue(out property)) break; }
                            ApplyCommand(property);
                        }
                    }
                    ApplyCommand(command);
                }
                catch (Exception ex) { FailCommand(command, ex); }
            }
        }
        finally { draining = false; }
    }

    private void ApplyCommand(Command command)
    {
        try { command.Apply(); }
        catch (Exception ex) { FailCommand(command, ex); }
    }

    private void FailCommand(Command command, Exception ex)
    {
        command.Reject?.Invoke(ex);
        commandError ??= ex;
        System.Diagnostics.Trace.TraceError("Window command failed: {0}", ex);
    }

    private void Queue(Action action, Action<Exception>? reject = null, CommandKind kind = CommandKind.Window)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closed || disposing, this);
            commands.Enqueue(new(action, reject, kind));
        }
        Dispatch();
    }

    public void BeginInvoke(Action action) => Queue(action, kind: CommandKind.Callback);
    public Task WhenIdleAsync()
    {
        var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Queue(() =>
        {
            if (commandError is { } error) { commandError = null; barrier.SetException(error); }
            else barrier.SetResult();
        }, e => barrier.TrySetException(e), CommandKind.Callback);
        return barrier.Task;
    }

    public void WaitForIdle(TimeSpan timeout = default)
    {
        if (Dispatcher.UIThread.CheckAccess() && draining)
            throw new InvalidOperationException("Cannot wait for the queue inside a window command.");
        var barrier = WhenIdleAsync();
        if (timeout > TimeSpan.Zero && !((IAsyncResult)barrier).AsyncWaitHandle.WaitOne(timeout)) return;
        barrier.GetAwaiter().GetResult();
    }

    public void Show() => Queue(() => SetVisible(true));
    public void Hide()
    {
        if (disposing) return; // A minimize-to-tray Closing handler may call Hide during disposal.
        Queue(() => SetVisible(false));
    }
    public void Close() => Queue(() => view.Close());
    private bool hasOpened, activateOnFirstOpen;
    public void Activate() => Queue(() =>
    {
        if (appliedSuppression || appliedNoActivate) return;
        if (!view.IsVisible)
        {
            if (!hasOpened) activateOnFirstOpen = true;
            return;
        }
        view.Activate();
    });
    public void Minimize() => WindowState = WindowState.Minimized;
    public void Maximize() => WindowState = WindowState.Maximized;
    public void Restore() => WindowState = WindowState.Normal;
    public void Dispose()
    {
        Command[] abandoned;
        View? existing;
        bool waitForCreator;
        lock (gate)
        {
            if (closed || disposing) return;
            disposing = true;
            existing = attachedView;
            abandoned = commands.ToArray();
            commands.Clear();
            deferredProperties.Clear();
            pending.Clear();
            values.Remove(nameof(ViewType));
            values.Remove(nameof(ViewTypeForTitleBar));
            values.Remove(nameof(DataContext));
            values.Remove(nameof(Container));
            waitForCreator = materializing;
            disposeAfterCreation = waitForCreator;
            if (!waitForCreator && existing == null) closed = true;
        }
        foreach (var command in abandoned) command.Reject?.Invoke(new ObjectDisposedException(nameof(AvaloniaNativeWindow)));
        if (waitForCreator) return;
        ReleaseView(existing);
    }

    private void ReleaseView(View? existing)
    {
        if (existing == null)
        {
            lock (gate) { closed = true; ClearContentReferences(); }
            Anchors.Dispose();
            return;
        }
        void DisposeView()
        {
            static void FinishClose(object? sender, WindowClosingEventArgs e) => e.Cancel = false;
            existing.Closing += FinishClose;
            try { existing.Close(); }
            finally
            {
                existing.Closing -= FinishClose;
                Anchors.Dispose();
            }
        }
        if (Dispatcher.UIThread.CheckAccess()) DisposeView();
        else
        {
            Dispatcher.UIThread.Post(DisposeView);
            Anchors.Dispose();
        }
    }

    private void ClearContentReferences()
    {
        values.Remove(nameof(ViewType));
        values.Remove(nameof(ViewTypeForTitleBar));
        values.Remove(nameof(DataContext));
        values.Remove(nameof(Container));
        values.Remove(nameof(Owner));
        managedOwner = null;
        Volatile.Write(ref requestedOwner, null);
        appliedContainer = null;
        appliedBodyType = null;
        appliedTitleType = null;
        contentScope = null;
        scopeParent = null;
        accessor = null;
    }
    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (disposing) { e.Cancel = false; return; }
        var args = new CancelEventArgs(e.Cancel);
        Closing?.Invoke(this, args);
        e.Cancel = !disposing && (e.Cancel || args.Cancel);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        Volatile.Write(ref surface, null);
        Command[] abandoned;
        lock (gate)
        {
            closed = true;
            ClearContentReferences();
            deferredProperties.Clear();
            pending.Clear();
            abandoned = commands.ToArray();
            commands.Clear();
        }
        foreach (var command in abandoned) command.Reject?.Invoke(new ObjectDisposedException(nameof(AvaloniaNativeWindow)));
        windows.RemoveAll(entry => !entry.TryGetTarget(out var window) || ReferenceEquals(window, this));
        ObserveOwner(null);
        Remember(nameof(IsVisible), false);
        var closingView = attachedView!;
        closingView.Opened -= ReapplySizeLimits;
        closingView.ScalingChanged -= ReapplySizeLimits;
        closingView.PropertyChanged -= ViewChanged;
        closingView.PositionChanged -= PositionChanged;
        closingView.Resized -= OnResized;
        closingView.Closing -= OnClosing;
        closingView.Closed -= OnClosed;
        try { PublishOnce(closedSignal, e); Closed?.Invoke(this, e); }
        finally { Anchors.Dispose(); }
    }

    private TaskCompletionSource? modalVisibility;
    // Accessed on Avalonia's UI thread. Weak entries also cover windows outside a desktop lifetime.
    private static readonly List<WeakReference<AvaloniaNativeWindow>> windows = new();
    private static long nextDialog;
    private long dialogSequence;
    private View? modalParent;
    private WeakReference<View>? automaticOwner;
    private bool automaticOwnerSelected;

    private static IEnumerable<AvaloniaNativeWindow> LiveWindows()
    {
        foreach (var entry in windows)
            if (entry.TryGetTarget(out var window) && !window.closed) yield return window;
    }

    private INativeWindow? requestedOwner;
    private INativeWindow? managedOwner;
    private WeakReference<INativeWindow>? automaticController;
    private INativeWindow? EffectiveController => managedOwner ?? (appliedOwner == 0 && appliedAutoOwner &&
        automaticController?.TryGetTarget(out var controller) == true ? controller : null);
    private nint EffectiveOwnerHandle => EffectiveController is { } controller && controller is not AvaloniaNativeWindow
        ? (managedOwner == null ? controller.GetPlatformHandle().Value : WindowOwnership.GetOwnerHandle(controller, appliedOwner)) : appliedOwner;
    public INativeWindow? Owner
    {
        get => Volatile.Read(ref requestedOwner);
        set
        {
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(closed || disposing, this);
                WindowOwnership.SetOwner(this, ref requestedOwner, value);
                Write(value, () => { managedOwner = value; ApplyOwner(); });
            }
        }
    }

    private View? ResolveOwner()
    {
        var desktop = Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
        if (managedOwner is AvaloniaNativeWindow localOwner) return localOwner.GetOrCreateView();
        if (managedOwner != null) return null;
        if (appliedOwner != 0)
            return LiveWindows().Select(window => window.attachedView)
                .FirstOrDefault(candidate => candidate != view && candidate?.TryGetPlatformHandle()?.Handle == appliedOwner)
                ?? desktop?.Windows.FirstOrDefault(candidate => candidate != view && candidate.TryGetPlatformHandle()?.Handle == appliedOwner);
        if (!appliedAutoOwner) return null;
        if (!automaticOwnerSelected)
        {
            automaticOwnerSelected = true;
            if (OperatingSystem.IsWindows())
            {
                var foreground = WindowOwnership.Find(new("HWND", GetForegroundWindow()));
                if (foreground == this || foreground?.IsVisible != true)
                    foreground = WindowOwnership.Find(new("HWND", desktop?.MainWindow?.TryGetPlatformHandle()?.Handle ?? 0));
                if (WindowOwnership.SelectOwner(this, foreground) is { } selected)
                    automaticController = new(selected);
            }
            var candidate = desktop?.Windows.FirstOrDefault(w => w != view && w.IsActive && w.IsVisible)
                ?? desktop?.MainWindow;
            var visited = new HashSet<View> { view };
            while (candidate != null && candidate.IsVisible && visited.Add(candidate))
            {
                var blocker = LiveWindows().Where(window => window.modalParent == candidate && window.view.IsVisible)
                    .OrderByDescending(window => window.dialogSequence).FirstOrDefault();
                if (blocker == null) { automaticOwner = new(candidate); break; }
                candidate = blocker.view;
            }
        }
        if (automaticController?.TryGetTarget(out var selectedOwner) == true)
            return (selectedOwner as AvaloniaNativeWindow)?.attachedView;
        return automaticOwner != null && automaticOwner.TryGetTarget(out var owner) && owner.TryGetPlatformHandle() != null
            ? owner : null;
    }
    public WindowModality Modality { get; }

    private bool DisableInput()
    {
        if (closed) return false;
        if (view.TryGetPlatformHandle() is { HandleDescriptor: "HWND", Handle: var hwnd })
        {
            var enabled = IsWindowEnabled(hwnd);
            EnableWindow(hwnd, false);
            return enabled;
        }
        var wasEnabled = view.IsEnabled;
        view.SetCurrentValue(Avalonia.Input.InputElement.IsEnabledProperty, false);
        return wasEnabled;
    }

    private void EnableInput()
    {
        if (closed) return;
        if (view.TryGetPlatformHandle() is { HandleDescriptor: "HWND", Handle: var hwnd }) EnableWindow(hwnd, true);
        else view.SetCurrentValue(Avalonia.Input.InputElement.IsEnabledProperty, true);
    }

    // Native dispatcher frames unwind newest first, even if an older dialog is hidden early.
    private static readonly List<TaskCompletionSource> modalFrames = new();

    private async Task PresentModal(CancellationToken token)
    {
        if (view.IsVisible || dialogSequence != 0)
            throw new InvalidOperationException("Cannot show a visible window as a dialog.");
        var owner = ResolveOwner();
        var frame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        modalFrames.Add(frame);
        var disabledWindows = new CompositeDisposable();
        var parentHandle = owner?.TryGetPlatformHandle();
        using var presentation = WindowOwnership.PresentDialog(this, parentHandle == null ? new("HWND", EffectiveOwnerHandle)
            : new(parentHandle.HandleDescriptor ?? "", parentHandle.Handle));
        modalParent = owner;
        dialogSequence = ++nextDialog;
        try
        {
            foreach (var window in LiveWindows().Where(w => w != this && w.view.IsVisible).ToArray())
            {
                window.Modality.Acquire();
                disabledWindows.Add(Disposable.Create(window.Modality.Release));
            }
            using var registration = token.Register(() => Dispatcher.UIThread.Post(() =>
            {
                if (!closed && dialogSequence != 0) view.Close();
            }));
            ObserveOwner(owner);
            if (owner != null) await view.ShowDialog(owner);
            else await ShowWithoutManagedOwner();
        }
        finally
        {
            try
            {
                var deeper = modalFrames.Skip(modalFrames.IndexOf(frame) + 1).Select(f => f.Task).ToArray();
                await Task.WhenAll(deeper);
                disabledWindows.Dispose();
            }
            finally
            {
                modalParent = null;
                dialogSequence = 0;
                modalFrames.Remove(frame);
                frame.TrySetResult();
            }
        }
    }
    public void ShowDialog(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested) return;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async void OpenDialog()
        {
            try { await PresentModal(cancellationToken); completion.TrySetResult(); }
            catch (Exception ex) { completion.TrySetException(ex); }
        }
        // A modal call inside BeginInvoke must allow later Close/Cancel commands to run.
        bool nested = Dispatcher.UIThread.CheckAccess() && draining;
        if (nested) draining = false;
        try
        {
            Queue(OpenDialog, e => completion.TrySetException(e));
            if (Dispatcher.UIThread.CheckAccess())
            {
                using var frame = new CancellationTokenSource();
                _ = completion.Task.ContinueWith(_ => frame.Cancel(), TaskScheduler.Default);
                Dispatcher.UIThread.MainLoop(frame.Token);
            }
            completion.Task.GetAwaiter().GetResult();
        }
        finally { if (nested) draining = true; }
    }
    private async Task ShowWithoutManagedOwner()
    {
        var handle = EffectiveOwnerHandle;
        IAsyncDisposable? ownerLease = null;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Complete(object? sender, EventArgs e) => done.TrySetResult();
        modalVisibility = done;
        var dialogView = view;
        dialogView.Closed += Complete;
        try
        {
            if (OperatingSystem.IsWindows() && handle != 0)
                ownerLease = await WindowModality.BlockOwnerAsync(new("HWND", handle),
                    () => !EnableWindow(handle, false), () => EnableWindow(handle, true));
            if (done.Task.IsCompleted) return;
            SetVisible(true);
            await done.Task;
        }
        finally
        {
            if (ownerLease != null) await ownerLease.DisposeAsync();
            modalVisibility = null;
            dialogView.Closed -= Complete;
        }
    }


    public nint GetWindowHandle()
    {
        if (Volatile.Read(ref attachedView) == null) throw new InvalidOperationException("Window is not created yet.");
        return Dispatcher.UIThread.CheckAccess() ? Handle() : Dispatcher.UIThread.Invoke(Handle);
    }
    private nint Handle() => view.TryGetPlatformHandle()?.Handle ?? 0;
}
