using System.Runtime.InteropServices;

namespace PoeShared.Tray;

internal static unsafe partial class WindowsShell
{
    internal const uint Add = 0, Modify = 1, Delete = 2, SetFocus = 3, SetVersion = 4;
    internal const uint Message = 1, Icon = 2, Tip = 4, ShowTip = 0x80;
    internal const uint Callback = 0x8001, TimerMessage = 0x0113, ContextMenu = 0x007B;
    internal const uint LeftDown = 0x0201, LeftUp = 0x0202, LeftDoubleClick = 0x0203, KeySelect = 0x0401;
    internal const uint MouseRightUp = 0x0205;

    [StructLayout(LayoutKind.Sequential)]
    internal struct IconData
    {
        internal uint Size;
        internal nint Window;
        internal uint Id, Flags, CallbackMessage;
        internal nint Image;
        internal fixed char Tooltip[128];
        internal uint State, StateMask;
        internal fixed char Info[256];
        internal uint Version;
        internal fixed char InfoTitle[64];
        internal uint InfoFlags;
        internal Guid Guid;
        internal nint BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Point { internal int X, Y; }

    [LibraryImport("shell32", EntryPoint = "Shell_NotifyIconW")]
    internal static partial int Notify(uint operation, ref IconData data);
    [LibraryImport("user32", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    internal static partial nint CreateWindow(uint exStyle, string className, string title, uint style, int x, int y,
        int width, int height, nint parent, nint menu, nint instance, nint param);
    [LibraryImport("user32")] internal static partial int DestroyWindow(nint window);
    [LibraryImport("comctl32", SetLastError = true)]
    internal static partial int SetWindowSubclass(nint window, delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nuint, nuint, nint> proc, nuint id, nuint data);
    [LibraryImport("comctl32")]
    internal static partial int RemoveWindowSubclass(nint window, delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nuint, nuint, nint> proc, nuint id);
    [LibraryImport("comctl32")] internal static partial nint DefSubclassProc(nint window, uint msg, nuint wParam, nint lParam);
    [LibraryImport("user32", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    internal static partial uint RegisterMessage(string name);
    [LibraryImport("user32")] internal static partial int ChangeWindowMessageFilterEx(nint window, uint message, uint action, nint changeInfo);
    [LibraryImport("user32", SetLastError = true)]
    internal static partial nint CreateIconFromResourceEx(byte* bits, uint size, int icon, uint version, int width, int height, uint flags);
    [LibraryImport("user32")] internal static partial int DestroyIcon(nint icon);
    [LibraryImport("user32")] internal static partial int GetSystemMetrics(int index);
    [LibraryImport("user32")] internal static partial uint GetDoubleClickTime();
    [LibraryImport("user32")] internal static partial nuint SetTimer(nint hwnd, nuint id, uint interval, nint callback);
    [LibraryImport("user32")] internal static partial int KillTimer(nint hwnd, nuint id);
    [LibraryImport("user32", SetLastError = true)] internal static partial nint CreatePopupMenu();
    [LibraryImport("user32", EntryPoint = "AppendMenuW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    internal static partial int AppendMenu(nint menu, uint flags, nuint id, string? label);
    [LibraryImport("user32")] internal static partial int DestroyMenu(nint menu);
    [LibraryImport("user32")] internal static partial int SetForegroundWindow(nint window);
    [LibraryImport("user32")] internal static partial int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint window, nint parameters);
    [StructLayout(LayoutKind.Sequential)]
    internal struct IconIdentifier { internal uint Size; internal nint Window; internal uint Id; internal Guid Guid; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect { internal int Left, Top, Right, Bottom; }
    [LibraryImport("shell32", EntryPoint = "Shell_NotifyIconGetRect")]
    internal static partial int GetIconRect(ref IconIdentifier id, out Rect bounds);
    [LibraryImport("user32")] internal static partial int EndMenu();
    [LibraryImport("user32")] internal static partial int GetCursorPos(out Point point);
    [LibraryImport("user32", EntryPoint = "PostMessageW")] internal static partial int PostMessage(nint window, uint msg, nuint wParam, nint lParam);
}
