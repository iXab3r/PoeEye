using System.Runtime.InteropServices;

namespace PoeShared.Windowing;

public sealed partial class AvaloniaNativeWindow
{
    [DllImport("user32.dll")] private static extern bool EnableWindow(nint hwnd, bool enabled);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(nint hwnd);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetWinEventHook(uint first, uint last, nint module, WinEventHandler callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")] private static extern nint GetWindowLongPtrW(nint h, int index);
    [DllImport("user32.dll")] private static extern nint SetWindowLongPtrW(nint h, int index, nint value);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint GetWindow(nint hwnd, uint command);
    [DllImport("user32.dll")] private static extern nint GetSystemMenu(nint h, bool revert);
    [DllImport("user32.dll")] private static extern int EnableMenuItem(nint menu, uint item, uint enable);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint handle, out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint hwnd, out NativeRect bounds);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out System.Drawing.Point cursor);
    [DllImport("user32.dll")] private static extern bool PostMessageW(nint hwnd, uint message, nint wParam, nint lParam);
}
