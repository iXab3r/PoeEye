using System.Drawing;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using PoeShared.Blazor.Wpf;
using ViewWindow = Avalonia.Controls.Window;
using Wpf = System.Windows;
using WpfColor = System.Windows.Media.Color;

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

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetWinEventHook(uint first, uint last, nint module, WinEventHandler callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);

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

    public bool ShowMinButton
    {
        get => Read<bool>(true);
        set => Write(value, () => { view.CanMinimize = value; RefreshCaption(); });
    }

    public bool ShowMaxButton
    {
        get => Read<bool>(true);
        set => Write(value, () => { view.CanMaximize = value; RefreshCaption(); });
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
            allowed: () => !handleCreated && (!value || TitleBarDisplayMode.ResolveForWpf() != TitleBarDisplayMode.System));
    }

    public Wpf.ResizeMode ResizeMode
    {
        get => Read<Wpf.ResizeMode>(Wpf.ResizeMode.CanResize);
        set => Write(value, () => { view.CanResize = value is Wpf.ResizeMode.CanResize or Wpf.ResizeMode.CanResizeWithGrip; RefreshCaption(); });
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
                view.TransparencyLevelHint = value.ResolveForWpf() != TitleBarDisplayMode.System && AllowsTransparency
                    ? [WindowTransparencyLevel.Transparent] : [WindowTransparencyLevel.None];
                ApplyCaption();
            }, allowed: () =>
            {
                if (value.ResolveForWpf() != TitleBarDisplayMode.System || !AllowsTransparency) return true;
                if (handleCreated) return false;
                values[nameof(AllowsTransparency)] = false;
                cleared = true;
                return true;
            });
            if (cleared) RaisePropertyChanged(nameof(AllowsTransparency));
        }
    }

    public Wpf.WindowState WindowState
    {
        get => Read<Wpf.WindowState>(Wpf.WindowState.Normal);
        set => Write(value, () => view.WindowState = (Avalonia.Controls.WindowState)(int)value);
    }

    public Wpf.WindowStartupLocation WindowStartupLocation
    {
        get => Read<Wpf.WindowStartupLocation>(Wpf.WindowStartupLocation.Manual);
        set => Write(value, () => view.WindowStartupLocation = (Avalonia.Controls.WindowStartupLocation)(int)value);
    }

    public Wpf.Thickness Padding
    {
        get => Read<Wpf.Thickness>(default);
        set => Write(value, () => view.Padding = Convert(value));
    }

    public Wpf.Thickness BorderThickness
    {
        get => Read<Wpf.Thickness>(default);
        set => Write(value, () => view.BorderThickness = Convert(value));
    }

    public WpfColor BackgroundColor
    {
        get => Read<WpfColor>(default);
        set => Write(value, () => view.Background = Brush(value));
    }

    public WpfColor BorderColor
    {
        get => Read<WpfColor>(default);
        set => Write(value, () => view.BorderBrush = Brush(value));
    }

    public int MinWidth
    {
        get => Read<int>(0);
        set => Write(value, () => view.MinWidth = value / view.RenderScaling);
    }

    public int MinHeight
    {
        get => Read<int>(0);
        set => Write(value, () => view.MinHeight = value / view.RenderScaling);
    }

    public int MaxWidth
    {
        get => Read<int>(0);
        set => Write(value, () => view.MaxWidth = value <= 0 ? double.PositiveInfinity : value / view.RenderScaling);
    }

    public int MaxHeight
    {
        get => Read<int>(0);
        set => Write(value, () => view.MaxHeight = value <= 0 ? double.PositiveInfinity : value / view.RenderScaling);
    }

    private static Thickness Convert(Wpf.Thickness t) => new(t.Left, t.Top, t.Right, t.Bottom);
    private static SolidColorBrush Brush(WpfColor c) => new(Avalonia.Media.Color.FromArgb(c.A, c.R, c.G, c.B));

    private void SetVisible(bool visible)
    {
        if (!visible) { view.Hide(); modalVisibility?.TrySetResult(); return; }
        if (view.IsVisible) return;
        if (Owner() is { } owner) view.Show(owner);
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
        var owner = appliedOwner;
        if (owner == 0 && appliedAutoOwner)
        {
            if (!view.IsVisible) return;
            owner = Owner()?.TryGetPlatformHandle()?.Handle ?? 0;
        }
        for (var parent = owner; parent != 0; parent = GetWindow(parent, 4))
            if (parent == h) throw new InvalidOperationException("Window ownership must be acyclic.");
        SetWindowLongPtrW(h, -8, owner);
        ObserveOwner(owner == 0 ? null : Owner(), owner);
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

    [DllImport("user32.dll")] private static extern nint GetWindowLongPtrW(nint h, int index);
    [DllImport("user32.dll")] private static extern nint SetWindowLongPtrW(nint h, int index, nint value);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint hwnd, uint command);
    [DllImport("user32.dll")] private static extern nint GetSystemMenu(nint h, bool revert);
    [DllImport("user32.dll")] private static extern int EnableMenuItem(nint menu, uint item, uint enable);

    private int Pixels(double size) => double.IsFinite(size) ? (int)Math.Round(size * view.RenderScaling) : 0;
    private void Snapshot()
    {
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
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint handle, out NativeRect rect);

    private void ViewChanged(object? sender, AvaloniaPropertyChangedEventArgs e) => ReadViewProperty(e.Property);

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
        if (Changed(Window.WindowStateProperty)) Remember(nameof(WindowState), (Wpf.WindowState)(int)view.WindowState);
        if (Changed(Window.WindowStartupLocationProperty))
            Remember(nameof(WindowStartupLocation), (Wpf.WindowStartupLocation)(int)view.WindowStartupLocation);
        if (Changed(Window.MinWidthProperty)) Remember(nameof(MinWidth), Pixels(view.MinWidth));
        if (Changed(Window.MinHeightProperty)) Remember(nameof(MinHeight), Pixels(view.MinHeight));
        if (Changed(Window.MaxWidthProperty)) Remember(nameof(MaxWidth), double.IsInfinity(view.MaxWidth) ? 0 : Pixels(view.MaxWidth));
        if (Changed(Window.MaxHeightProperty)) Remember(nameof(MaxHeight), double.IsInfinity(view.MaxHeight) ? 0 : Pixels(view.MaxHeight));
        if (Changed(Window.CanMinimizeProperty)) Remember(nameof(ShowMinButton), view.CanMinimize);
        if (Changed(Window.CanMaximizeProperty)) Remember(nameof(ShowMaxButton), view.CanMaximize);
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

    [DllImport("user32.dll")] private static extern bool GetClientRect(nint hwnd, out NativeRect bounds);

    private void ApplyGeometry(int? x, int? y, int? width, int? height)
    {
        if (x.HasValue || y.HasValue) view.Position = new(x ?? view.Position.X, y ?? view.Position.Y);
        if (width == null && height == null) return;
        var frameWidth = 0;
        var frameHeight = 0;
        if (TryReadOuterRect(out var outer) && GetClientRect(Handle(), out var client))
        {
            frameWidth = outer.Right - outer.Left - client.Right;
            frameHeight = outer.Bottom - outer.Top - client.Bottom;
        }
        if (width.HasValue) view.Width = Math.Max(0, width.Value - frameWidth) / view.RenderScaling;
        if (height.HasValue) view.Height = Math.Max(0, height.Value - frameHeight) / view.RenderScaling;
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

    public Rectangle GetWindowRect() { lock (gate) return new(Left, Top, Width, Height); }
    public void SetWindowSize(System.Drawing.Size size) => Geometry(null, null, size.Width, size.Height);
    public void SetWindowPos(System.Drawing.Point pos) => Geometry(pos.X, pos.Y, null, null);
    public void SetWindowRect(Rectangle rect) => Geometry(rect.X, rect.Y, rect.Width, rect.Height);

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
