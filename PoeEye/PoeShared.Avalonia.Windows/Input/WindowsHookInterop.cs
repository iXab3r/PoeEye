using System.Runtime.InteropServices;

namespace PoeShared.Input.Windows;

internal static partial class WindowsHookInterop
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    internal delegate nint HookProc(int code, nuint message, nint data);
    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial nint SetWindowsHookExW(int id, nint callback, nint module, uint thread);
    [LibraryImport("user32.dll")] internal static partial int UnhookWindowsHookEx(nint hook);
    [LibraryImport("user32.dll")] internal static partial nint CallNextHookEx(nint hook, int code, nuint message, nint data);
    [LibraryImport("user32.dll")] internal static partial short GetAsyncKeyState(int vk);
    [LibraryImport("kernel32.dll")] internal static partial nint GetModuleHandleW(nint name);
}
