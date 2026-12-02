using System.Drawing;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using ViewWindow = Avalonia.Controls.Window;

namespace PoeShared.Windowing;

public sealed partial class AvaloniaNativeWindow
{
    // These fields belong to the UI queue. Getters expose the accepted value immediately.
    private bool appliedShowActivated, appliedNoActivate, appliedSuppression, appliedClickThrough;
    private bool appliedCloseButton = true, appliedAutoOwner = true;
    private nint appliedOwner;

    private bool appliedTopmost, applyingTopmost;
    private ViewWindow? observedOwner;

    private nint externalOwner, externalHook;
    private WinEventHandler? ownerChanged;
    private int reconcilePosted;

    private void ObserveOwner(ViewWindow? owner, nint hwnd = 0)
    {
        var nextExternal = owner == null ? hwnd : 0;
        if (externalOwner != nextExternal)
        {
            if (externalHook != 0) { UnhookWinEvent(externalHook); externalHook = 0; }
            externalOwner = nextExternal;
            if (externalOwner != 0)
            {
                ownerChanged ??= ExternalOwnerChanged;
                externalHook = SetWinEventHook(0x8004, 0x800B, 0, ownerChanged, 0, 0, 0);
                if (externalHook == 0) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            }
        }
        if (observedOwner != owner)
        {
            if (observedOwner != null) observedOwner.PropertyChanged -= OwnerPropertyChanged;
            observedOwner = owner;
            if (owner != null) owner.PropertyChanged += OwnerPropertyChanged;
        }
        if (!closed) ApplyTopmost();
    }

    private void OwnerPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Window.TopmostProperty) ApplyTopmost();
    }

    private delegate void WinEventHandler(nint hook, uint kind, nint hwnd, int objectId, int childId, uint threadId, uint time);

    private void ExternalOwnerChanged(nint hook, uint kind, nint hwnd, int objectId, int childId, uint threadId, uint time)
    {
        if (kind != 0x8004 && hwnd != externalOwner) return;
        if (Interlocked.Exchange(ref reconcilePosted, 1) != 0) return;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            Interlocked.Exchange(ref reconcilePosted, 0);
            if (!closed && externalOwner != 0) ApplyTopmost();
        });
    }


    private void ApplyTopmost()
    {
        applyingTopmost = true;
        try { view.Topmost = appliedTopmost || observedOwner?.Topmost == true ||
                (externalOwner != 0 && ((long)GetWindowLongPtrW(externalOwner, -20) & 8) != 0); }
        finally { applyingTopmost = false; }
    }

    public string Title
    {
        get => Read<string>(null!);
        set => Write(value, () => { view.Title = value ?? ""; RefreshCaption(); });
    }

    public bool Topmost
    {
        get => Read<bool>(false);
        set => Write(value, () => { _ = view; appliedTopmost = value; ApplyTopmost(); });
    }

    public bool ShowInTaskbar
    {
        get => Read<bool>(true);
        set => Write(value, () => view.ShowInTaskbar = value);
    }

    public bool IsVisible
    {
        get => Read<bool>(false);
        set { Write(value, () => SetVisible(value), present: value); if (value) Dispatch(); }
    }

    public bool ShowActivated
    {
        get => Read<bool>(true);
        set => Write(value, () => { _ = view; appliedShowActivated = value; ApplyActivation(); });
    }

    public bool NoActivate
    {
        get => Read<bool>(false);
        set => Write(value, () => { appliedNoActivate = value; ApplyActivation(); });
    }

    public bool SuppressActivation
    {
        get => Read<bool>(false);
        set => Write(value, () => { appliedSuppression = value; ApplyActivation(); }, allowed: () => !handleCreated);
    }

    public bool IsClickThrough
    {
        get => Read<bool>(false);
        set => Write(value, () => { appliedClickThrough = value; ApplyStyles(); });
    }

    public double Opacity
    {
        get => Read<double>(1);
        set => Write(value, () => view.Opacity = value);
    }

    private bool requestedMinButton = true, requestedMaxButton = true, applyingCaptionButtons;
    private WindowResizeMode appliedResizeMode = WindowResizeMode.CanResizeWithGrip;

    private void ApplyCaptionButtons()
    {
        applyingCaptionButtons = true;
        try
        {
            view.CanResize = appliedResizeMode is WindowResizeMode.CanResize or WindowResizeMode.CanResizeWithGrip;
            view.CanMinimize = requestedMinButton && appliedResizeMode != WindowResizeMode.NoResize;
            view.CanMaximize = requestedMaxButton && appliedResizeMode is WindowResizeMode.CanResize or WindowResizeMode.CanResizeWithGrip;
            ReapplySizeLimits(null, EventArgs.Empty);
            RefreshCaption();
        }
        finally { applyingCaptionButtons = false; }
    }

    public bool ShowMinButton
    {
        get => Read<bool>(true);
        set => Write(value, () => { requestedMinButton = value; ApplyCaptionButtons(); });
    }

    public bool ShowMaxButton
    {
        get => Read<bool>(true);
        set => Write(value, () => { requestedMaxButton = value; ApplyCaptionButtons(); });
    }

    public bool ShowCloseButton
    {
        get => Read<bool>(true);
        set => Write(value, () => { appliedCloseButton = value; ApplyStyles(); RefreshCaption(); });
    }

    public bool IsDebugMode
    {
        get => Read<bool>(false);
        set => Write(value, () => SetDebugPanel(value));
    }

    public bool AutoOwner
    {
        get => Read<bool>(true);
        set => Write(value, () => { appliedAutoOwner = value; ApplyOwner(); });
    }

    public nint OwnerHandle
    {
        get => Read<nint>(0);
        set => Write(value, () => { appliedOwner = value; ApplyOwner(); });
    }

    public bool AllowsTransparency
    {
        get => Read<bool>(false);
        set => Write(value, () => view.TransparencyLevelHint = value ? [WindowTransparencyLevel.Transparent] : [WindowTransparencyLevel.None],
            allowed: () => !handleCreated && (!value || TitleBarDisplayMode.ResolveForAvalonia() != TitleBarDisplayMode.System));
    }

    public WindowResizeMode ResizeMode
    {
        get => Read<WindowResizeMode>(WindowResizeMode.CanResize);
        set => Write(value, () => { appliedResizeMode = value; ApplyCaptionButtons(); });
    }

    public TitleBarDisplayMode TitleBarDisplayMode
    {
        get => Read<TitleBarDisplayMode>(TitleBarDisplayMode.Default);
        set
        {
            // Validate and publish both values before observers can see the new chrome.
            bool cleared = false;
            Write(value, () =>
            {
                appliedChrome = value;
                view.TransparencyLevelHint = value.ResolveForAvalonia() != TitleBarDisplayMode.System && AllowsTransparency
                    ? [WindowTransparencyLevel.Transparent] : [WindowTransparencyLevel.None];
                ApplyCaption();
            }, allowed: () =>
            {
                if (value.ResolveForAvalonia() != TitleBarDisplayMode.System || !AllowsTransparency) return true;
                if (handleCreated) return false;
                values[nameof(AllowsTransparency)] = false;
                cleared = true;
                return true;
            });
            if (cleared) RaisePropertyChanged(nameof(AllowsTransparency));
        }
    }

    public WindowState WindowState
    {
        get => Read<WindowState>(WindowState.Normal);
        set => Write(value, () => view.WindowState = (Avalonia.Controls.WindowState)(int)value);
    }

    public WindowStartupLocation WindowStartupLocation
    {
        get => Read<WindowStartupLocation>(WindowStartupLocation.Manual);
        set => Write(value, () => view.WindowStartupLocation = (Avalonia.Controls.WindowStartupLocation)(int)value);
    }

    public WindowInsets Padding
    {
        get => Read<WindowInsets>(default);
        set => Write(value, () => view.Padding = Convert(value));
    }

    public WindowInsets BorderThickness
    {
        get => Read<WindowInsets>(default);
        set => Write(value, () => view.BorderThickness = Convert(value));
    }

    public Argb32 BackgroundColor
    {
        get => Read<Argb32>(default);
        set => Write(value, () => view.Background = Brush(value));
    }

    public Argb32 BorderColor
    {
        get => Read<Argb32>(default);
        set => Write(value, () => view.BorderBrush = Brush(value));
    }

    // Dispatcher-owned limits are kept independently of later pending writes in the public mirror.
    private int appliedMinWidth, appliedMinHeight, appliedMaxWidth, appliedMaxHeight;
    private bool applyingSizeLimits;

    private (int Width, int Height) FrameExtent()
    {
        // A hidden Win32 surface can retain its original non-client metrics until Show.
        if (!view.IsVisible && view.WindowDecorations == WindowDecorations.None) return default;
        if (view.TryGetPlatformHandle() is { HandleDescriptor: "HWND", Handle: var hwnd } &&
            GetWindowRect(hwnd, out var outer) && GetClientRect(hwnd, out var client))
            return (Math.Max(0, outer.Right - outer.Left - client.Right), Math.Max(0, outer.Bottom - outer.Top - client.Bottom));
        return default;
    }

    private void ReapplySizeLimits(object? sender, EventArgs e)
    {
        var frame = FrameExtent();
        double ClientLimit(int outer, int border) => Math.Max(0, outer - border) / view.RenderScaling;
        applyingSizeLimits = true;
        try
        {
            view.MinWidth = ClientLimit(appliedMinWidth, frame.Width);
            view.MinHeight = ClientLimit(appliedMinHeight, frame.Height);
            view.MaxWidth = appliedMaxWidth <= 0 ? double.PositiveInfinity : ClientLimit(appliedMaxWidth, frame.Width);
            view.MaxHeight = appliedMaxHeight <= 0 ? double.PositiveInfinity : ClientLimit(appliedMaxHeight, frame.Height);
        }
        finally { applyingSizeLimits = false; }
    }

    public int MinWidth
    {
        get => Read<int>(0);
        set => Write(value, () => { appliedMinWidth = value; ReapplySizeLimits(null, EventArgs.Empty); });
    }

    public int MinHeight
    {
        get => Read<int>(0);
        set => Write(value, () => { appliedMinHeight = value; ReapplySizeLimits(null, EventArgs.Empty); });
    }

    public int MaxWidth
    {
        get => Read<int>(0);
        set => Write(value, () => { appliedMaxWidth = value; ReapplySizeLimits(null, EventArgs.Empty); });
    }

    public int MaxHeight
    {
        get => Read<int>(0);
        set => Write(value, () => { appliedMaxHeight = value; ReapplySizeLimits(null, EventArgs.Empty); });
    }

    private static Thickness Convert(WindowInsets t) => new(t.Left, t.Top, t.Right, t.Bottom);
    private static SolidColorBrush Brush(Argb32 c) => new(Avalonia.Media.Color.FromArgb(c.A, c.R, c.G, c.B));

    private void SetVisible(bool visible)
    {
        if (!visible) { Volatile.Write(ref pointerPress, null); view.Hide(); modalVisibility?.TrySetResult(); return; }
        if (view.IsVisible) return;
        if (ResolveOwner() is { } owner) view.Show(owner);
        else view.Show();
        ApplyStyles();
        ApplyOwner();
    }

    private void ApplyActivation()
    {
        view.ShowActivated = appliedShowActivated && !appliedNoActivate && !appliedSuppression;
        ApplyStyles();
    }

    private void ApplyOwner()
    {
        if (view.TryGetPlatformHandle() is not { HandleDescriptor: "HWND", Handle: var h } || h == 0) return;
        var owner = EffectiveOwnerHandle;
        if (managedOwner is AvaloniaNativeWindow || (owner == 0 && appliedAutoOwner))
        {
            if (!view.IsVisible) return;
            owner = ResolveOwner()?.TryGetPlatformHandle()?.Handle ?? 0;
        }
        for (var parent = owner; parent != 0; parent = GetWindow(parent, 4))
            if (parent == h) throw new InvalidOperationException("Window ownership must be acyclic.");
        SetWindowLongPtrW(h, -8, owner);
        ObserveOwner(owner == 0 ? null : ResolveOwner(), owner);
    }

    private void ApplyStyles()
    {
        var h = Handle();
        if (h == 0 || view.TryGetPlatformHandle()?.HandleDescriptor != "HWND") return;
        const int clickThrough = 0x20, noActivate = 0x08000000;
        long style = GetWindowLongPtrW(h, -20);
        style = appliedClickThrough ? style | 0x80000 | clickThrough : style & ~clickThrough;
        style = appliedNoActivate || appliedSuppression ? style | noActivate : style & ~noActivate;
        SetWindowLongPtrW(h, -20, (nint)style);
        var menu = GetSystemMenu(h, false);
        if (menu != 0) EnableMenuItem(menu, 0xF060, appliedCloseButton ? 0u : 1u);
    }


    private int Pixels(double size) => double.IsFinite(size) ? (int)Math.Round(size * view.RenderScaling) : 0;
    private void Snapshot()
    {
        appliedResizeMode = view.CanResize ? WindowResizeMode.CanResize : view.CanMinimize ? WindowResizeMode.CanMinimize : WindowResizeMode.NoResize;
        Remember(nameof(ResizeMode), appliedResizeMode);
        ReadViewProperty(null);
        RememberGeometry();
    }

    private void PositionChanged(object? sender, PixelPointEventArgs e)
    {
        // Sample the current native position. Queued notifications may describe an older request.
        var position = view.Position;
        if (view.TryGetPlatformHandle() is { HandleDescriptor: "HWND" } platform &&
            GetWindowRect(platform.Handle, out var rect))
            position = new(rect.Left, rect.Top);
        Remember(nameof(Left), position.X);
        Remember(nameof(Top), position.Y);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    private void ViewChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        ReadViewProperty(e.Property);
        if (e.Property == Window.WindowStateProperty && view.WindowState == Avalonia.Controls.WindowState.Normal)
            ReapplySizeLimits(null, EventArgs.Empty);
    }

    private void ReadViewProperty(AvaloniaProperty? property)
    {
        bool Changed(AvaloniaProperty key) => property == null || property == key;
        if (Changed(Window.DataContextProperty)) Remember(nameof(DataContext), view.DataContext);
        if (Changed(Window.TitleProperty)) Remember(nameof(Title), view.Title ?? "");
        if (Changed(Window.TopmostProperty) && !applyingTopmost && observedOwner == null && externalOwner == 0)
            Remember(nameof(Topmost), appliedTopmost = view.Topmost);
        if (Changed(Window.IsVisibleProperty)) Remember(nameof(IsVisible), view.IsVisible);
        if (Changed(Window.ShowInTaskbarProperty)) Remember(nameof(ShowInTaskbar), view.ShowInTaskbar);
        if (Changed(Window.OpacityProperty)) Remember(nameof(Opacity), view.Opacity);
        if (Changed(Window.WindowStateProperty)) Remember(nameof(WindowState), (WindowState)(int)view.WindowState);
        if (Changed(Window.WindowStartupLocationProperty))
            Remember(nameof(WindowStartupLocation), (WindowStartupLocation)(int)view.WindowStartupLocation);
        if (!applyingSizeLimits && Changed(Window.MinWidthProperty))
        {
            appliedMinWidth = view.MinWidth > 0 && double.IsFinite(view.MinWidth) ? Pixels(view.MinWidth) + FrameExtent().Width : 0;
            Remember(nameof(MinWidth), appliedMinWidth);
        }
        if (!applyingSizeLimits && Changed(Window.MinHeightProperty))
        {
            appliedMinHeight = view.MinHeight > 0 && double.IsFinite(view.MinHeight) ? Pixels(view.MinHeight) + FrameExtent().Height : 0;
            Remember(nameof(MinHeight), appliedMinHeight);
        }
        if (!applyingSizeLimits && Changed(Window.MaxWidthProperty))
        {
            appliedMaxWidth = view.MaxWidth > 0 && double.IsFinite(view.MaxWidth) ? Pixels(view.MaxWidth) + FrameExtent().Width : 0;
            Remember(nameof(MaxWidth), appliedMaxWidth);
        }
        if (!applyingSizeLimits && Changed(Window.MaxHeightProperty))
        {
            appliedMaxHeight = view.MaxHeight > 0 && double.IsFinite(view.MaxHeight) ? Pixels(view.MaxHeight) + FrameExtent().Height : 0;
            Remember(nameof(MaxHeight), appliedMaxHeight);
        }
        if (!applyingCaptionButtons && Changed(Window.CanMinimizeProperty)) Remember(nameof(ShowMinButton), requestedMinButton = view.CanMinimize);
        if (!applyingCaptionButtons && Changed(Window.CanMaximizeProperty)) Remember(nameof(ShowMaxButton), requestedMaxButton = view.CanMaximize);
        if (Changed(Window.ShowActivatedProperty) && !appliedNoActivate && !appliedSuppression) Remember(nameof(ShowActivated), view.ShowActivated);
        if (Changed(Window.WidthProperty) || Changed(Window.HeightProperty)) RememberGeometry();
    }

    private void OnResized(object? sender, WindowResizedEventArgs e)
    {
        if (e.Reason != WindowResizeReason.User) return;
        if (TryReadOuterRect(out var bounds))
        {
            Remember(nameof(Width), bounds.Right - bounds.Left);
            Remember(nameof(Height), bounds.Bottom - bounds.Top);
            return;
        }
        Remember(nameof(Width), Pixels(view.ClientSize.Width));
        Remember(nameof(Height), Pixels(view.ClientSize.Height));
    }

    private bool TryReadOuterRect(out NativeRect bounds)
    {
        bounds = default;
        return view.IsVisible && view.TryGetPlatformHandle() is { HandleDescriptor: "HWND" } platform
            && GetWindowRect(platform.Handle, out bounds);
    }


    private void ApplyGeometry(int? x, int? y, int? width, int? height)
    {
        if (x.HasValue || y.HasValue) view.Position = new(x ?? view.Position.X, y ?? view.Position.Y);
        if (width == null && height == null) return;
        var frame = FrameExtent();
        if (width.HasValue) view.Width = Math.Max(0, width.Value - frame.Width) / view.RenderScaling;
        if (height.HasValue) view.Height = Math.Max(0, height.Value - frame.Height) / view.RenderScaling;
    }

    private void RememberGeometry()
    {
        if (TryReadOuterRect(out var outer))
        {
            Remember(nameof(Left), outer.Left);
            Remember(nameof(Top), outer.Top);
            Remember(nameof(Width), outer.Right - outer.Left);
            Remember(nameof(Height), outer.Bottom - outer.Top);
            return;
        }
        Remember(nameof(Left), view.Position.X);
        Remember(nameof(Top), view.Position.Y);
        Remember(nameof(Width), Pixels(double.IsFinite(view.Width) ? view.Width : view.ClientSize.Width));
        Remember(nameof(Height), Pixels(double.IsFinite(view.Height) ? view.Height : view.ClientSize.Height));
    }

    public int Left { get => Read<int>(); set => Geometry(value, null, null, null); }
    public int Top { get => Read<int>(); set => Geometry(null, value, null, null); }
    public int Width { get => Read<int>(); set => Geometry(null, null, value, null, constrain: true); }
    public int Height { get => Read<int>(); set => Geometry(null, null, null, value, constrain: true); }

    public WindowRect GetWindowRect() { lock (gate) return new(Left, Top, Width, Height); }
    public void SetWindowSize(WindowSize size) => Geometry(null, null, size.Width, size.Height);
    public void SetWindowPos(WindowPoint pos) => Geometry(pos.X, pos.Y, null, null);
    public void SetWindowRect(WindowRect rect) => Geometry(rect.X, rect.Y, rect.Width, rect.Height);

    public double? TargetAspectRatio
    {
        get => Read<double?>();
        set => Geometry(null, null, null, null, changeRatio: true,
            ratio: value is > 0 && double.IsFinite(value.Value) ? value : null);
    }

    private nint ConstrainInteractiveResize(nint hwnd, uint message, nint edge, nint data, ref bool handled)
    {
        const uint sizing = 0x0214;
        if (message != sizing || data == 0 || TargetAspectRatio is not double ratio) return 0;
        var rect = Marshal.PtrToStructure<NativeRect>(data);
        if (edge is 3 or 6) rect.Right = rect.Left + Math.Max(1, (int)Math.Round((rect.Bottom - rect.Top) * ratio));
        else
        {
            var height = Math.Max(1, (int)Math.Round((rect.Right - rect.Left) / ratio));
            if (edge is 4 or 5) rect.Top = rect.Bottom - height;
            else rect.Bottom = rect.Top + height;
        }
        Marshal.StructureToPtr(rect, data, false);
        handled = true;
        return 1;
    }

    private void Geometry(int? x, int? y, int? width, int? height, bool constrain = false,
        bool changeRatio = false, double? ratio = null)
    {
        if (width < 0 || height < 0) throw new ArgumentOutOfRangeException(nameof(width));
        var changes = new Dictionary<string, int>();
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closed || disposing, this);
            if (changeRatio)
            {
                if (TargetAspectRatio == ratio) return;
                values[nameof(TargetAspectRatio)] = ratio;
                if (ratio.HasValue && Width > 0) width = Width;
            }
            if ((constrain || changeRatio) && TargetAspectRatio is double aspect)
            {
                if (width > 0)
                {
                    height = Math.Max(1, (int)Math.Round(width.Value / aspect));
                    changes[nameof(Height)] = height.Value;
                }
                else if (height > 0)
                {
                    width = Math.Max(1, (int)Math.Round(height.Value * aspect));
                    changes[nameof(Width)] = width.Value;
                }
            }
            if (x.HasValue) changes[nameof(Left)] = x.Value;
            if (y.HasValue) changes[nameof(Top)] = y.Value;
            if (width.HasValue) changes[nameof(Width)] = width.Value;
            if (height.HasValue) changes[nameof(Height)] = height.Value;
            var version = ++revision;
            foreach (var (key, value) in changes) { values[key] = value; pending[key] = version; }
            commands.Enqueue(new(() =>
            {
                try
                {
                    ApplyGeometry(x, y, width, height);
                }
                finally
                {
                    lock (gate)
                        foreach (var key in changes.Keys)
                            if (pending.GetValueOrDefault(key) == version) pending.Remove(key);
                }
            }));
        }
        try
        {
            if (changeRatio) RaisePropertyChanged(nameof(TargetAspectRatio));
            foreach (var key in changes.Keys) RaisePropertyChanged(key);
        }
        finally { DispatchProperty(); }
    }
}
