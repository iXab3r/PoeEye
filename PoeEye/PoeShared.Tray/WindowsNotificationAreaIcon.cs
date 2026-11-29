using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using static PoeShared.Tray.WindowsShell;

namespace PoeShared.Tray;

[SupportedOSPlatform("windows")]
internal sealed unsafe class WindowsNotificationAreaIcon : NotificationAreaIcon
{
    private const nuint ClickTimer = 1, RetryTimer = 2;
    private const uint IconId = 1;
    private readonly int thread = Environment.CurrentManagedThreadId;
    private readonly string title;
    private readonly Action click, doubleClick;
    private readonly TrayMenuItem[] menu;
    private readonly Action<Action> post;
    private readonly uint taskbarCreated;
    private GCHandle self;
    private nint window, image;
    private bool registered, version4, clickPending, ignoreButtonUp, menuOpen, disposed;

    public WindowsNotificationAreaIcon(string title, ReadOnlySpan<byte> png, Action click, Action doubleClick,
        IReadOnlyList<TrayMenuItem> menu, Action<Action> post)
    {
        this.title = title;
        this.click = click;
        this.doubleClick = doubleClick;
        this.menu = menu.ToArray();
        if (Array.IndexOf(this.menu, null) >= 0) throw new ArgumentException("Null menu item.", nameof(menu));
        this.post = post;
        try
        {
            image = LoadImage(png);
            taskbarCreated = RegisterMessage("TaskbarCreated");
            if (taskbarCreated == 0) throw new Win32Exception();
            // Explorer broadcasts TaskbarCreated to top-level windows, including invisible ones.
            window = CreateWindow(0x08000080, "STATIC", "PoeShared.Tray", 0x80000000, 0, 0, 0, 0, 0, 0, 0, 0);
            if (window == 0) throw new Win32Exception();
            self = GCHandle.Alloc(this);
            if (SetWindowSubclass(window, &WindowProc, IconId, (nuint)GCHandle.ToIntPtr(self)) == 0)
                throw new Win32Exception();
            ChangeWindowMessageFilterEx(window, taskbarCreated, 1, 0);
            Publish();
        }
        catch { Dispose(); throw; }
    }

    public override void SetImage(ReadOnlySpan<byte> png)
    {
        CheckThread();
        ObjectDisposedException.ThrowIf(disposed, this);
        var next = LoadImage(png);
        var previous = image;
        image = next;
        try { Publish(); }
        finally { DestroyIcon(previous); }
    }

    private static nint LoadImage(ReadOnlySpan<byte> png)
    {
        if (!png.StartsWith((ReadOnlySpan<byte>)[137, 80, 78, 71, 13, 10, 26, 10]))
            throw new ArgumentException("Expected PNG icon data.", nameof(png));
        fixed (byte* bits = png)
        {
            var icon = CreateIconFromResourceEx(bits, (uint)png.Length, 1, 0x30000, 0, 0, 0);
            return icon != 0 ? icon : throw new InvalidDataException("Windows could not decode the tray icon.");
        }
    }

    private IconData Identity() => new() { Size = (uint)sizeof(IconData), Window = window, Id = IconId };

    private void Publish()
    {
        var data = Identity();
        data.Image = image;
        data.CallbackMessage = Callback;
        data.Flags = Message | Icon | Tip | ShowTip;
        int chars = Math.Min(127, title.Length);
        if (char.IsHighSurrogate(title[chars - 1])) chars--;
        title.AsSpan(0, chars).CopyTo(new Span<char>(data.Tooltip, 128));

        if (registered && Notify(Modify, ref data) != 0) return;
        registered = Notify(Add, ref data) != 0 || Notify(Modify, ref data) != 0;
        if (registered)
        {
            KillTimer(window, RetryTimer);
            data.Version = 4;
            version4 = Notify(SetVersion, ref data) != 0;
        }
        else SetTimer(window, RetryTimer, 1500, 0);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WindowProc(nint hwnd, uint message, nuint wParam, nint lParam, nuint subclass, nuint reference)
    {
        var owner = (WindowsNotificationAreaIcon)GCHandle.FromIntPtr((nint)reference).Target!;
        if (owner.HandleMessage(message, wParam, lParam)) return 0;
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private bool HandleMessage(uint message, nuint wParam, nint lParam)
    {
        if (disposed) return false;
        if (message == taskbarCreated)
        {
            registered = false;
            Publish();
            return true;
        }
        if (message == TimerMessage && wParam == RetryTimer)
        {
            if (!registered) Publish();
            return true;
        }
        if (message == TimerMessage && wParam == ClickTimer)
        {
            if (clickPending) { StopClickTimer(); Enqueue(click); }
            return true;
        }
        if (message != Callback) return false;
        uint notification = (uint)lParam;
        if (version4)
        {
            if (notification >> 16 != IconId) return false;
            notification &= 0xffff;
        }
        else if (wParam != IconId) return false;

        switch (notification)
        {
            case LeftDown:
                ignoreButtonUp = false;
                break;
            case LeftDoubleClick:
                StopClickTimer();
                ignoreButtonUp = true;
                Enqueue(doubleClick);
                break;
            case LeftUp:
                if (ignoreButtonUp) ignoreButtonUp = false;
                else if (clickPending) { StopClickTimer(); Enqueue(doubleClick); }
                else
                {
                    clickPending = SetTimer(window, ClickTimer, GetDoubleClickTime(), 0) != 0;
                    if (!clickPending) Enqueue(click);
                }
                break;
            case KeySelect:
                Enqueue(click);
                break;
            case ContextMenu when version4:
            case MouseRightUp when !version4:
                ShowMenu(wParam);
                break;
        }
        return true;
    }

    private void Enqueue(Action action) => post(() => { if (!disposed) action(); });

    private void StopClickTimer()
    {
        KillTimer(window, ClickTimer);
        clickPending = false;
    }

    private void ShowMenu(nuint position)
    {
        if (menuOpen || menu.Length == 0) return;
        StopClickTimer();
        var popup = CreatePopupMenu();
        if (popup == 0) return;
        menuOpen = true;
        try
        {
            for (int i = 0; i < menu.Length; i++)
            {
                var item = menu[i];
                if (AppendMenu(popup, item.Execute == null ? 0x800u : 0, (nuint)(i + 1), item.Text) == 0) return;
            }
            int x = unchecked((short)position), y = unchecked((short)(position >> 16));
            if (!version4 || (x == -1 && y == -1))
            {
                var id = new IconIdentifier { Size = (uint)sizeof(IconIdentifier), Window = window, Id = IconId };
                if (version4 && GetIconRect(ref id, out var rect) >= 0)
                {
                    x = rect.Left;
                    y = rect.Bottom;
                }
                else
                {
                    GetCursorPos(out var cursor);
                    x = cursor.X;
                    y = cursor.Y;
                }
            }
            SetForegroundWindow(window);
            // TPM_RETURNCMD | TPM_RIGHTBUTTON. A cancelled menu returns zero.
            int command = TrackPopupMenuEx(popup, 0x102, x, y, window, 0);
            if (disposed) return;
            PostMessage(window, 0, 0, 0);
            if (command == 0 && GetForegroundWindow() == window)
            {
                var data = Identity();
                Notify(SetFocus, ref data);
            }
            if (command > 0 && command <= menu.Length && menu[command - 1].Execute is { } action)
                Enqueue(action);
        }
        finally { menuOpen = false; DestroyMenu(popup); }
    }

    private void CheckThread()
    {
        if (Environment.CurrentManagedThreadId != thread)
            throw new InvalidOperationException("Use the tray icon on its owning UI thread.");
    }

    public override void Dispose()
    {
        CheckThread();
        if (disposed) return;
        disposed = true;
        if (window != 0)
        {
            StopClickTimer();
            KillTimer(window, RetryTimer);
            var data = Identity();
            Notify(Delete, ref data);
            if (menuOpen) EndMenu();
            RemoveWindowSubclass(window, &WindowProc, IconId);
            DestroyWindow(window);
            window = 0;
        }
        if (self.IsAllocated) self.Free();
        if (image != 0) { DestroyIcon(image); image = 0; }
    }
}
