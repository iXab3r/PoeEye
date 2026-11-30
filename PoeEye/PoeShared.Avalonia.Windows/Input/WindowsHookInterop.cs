using System.Runtime.InteropServices;

namespace PoeShared.Input.Windows;

internal static partial class WindowsHookInterop
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    internal delegate nint HookProc(int code, nuint message, nint data);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Message
    {
        public nint Window;
        public uint Id;
        public nuint Word;
        public nint Long;
        public uint Time;
        public int X, Y;
        public uint Private;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial nint SetWindowsHookExW(int id, nint callback, nint module, uint thread);
    [LibraryImport("user32.dll")] internal static partial int UnhookWindowsHookEx(nint hook);
    [LibraryImport("user32.dll")] internal static partial nint CallNextHookEx(nint hook, int code, nuint message, nint data);
    [LibraryImport("user32.dll")] internal static partial short GetAsyncKeyState(int vk);
    [LibraryImport("kernel32.dll")] internal static partial nint GetModuleHandleW(nint name);
    [LibraryImport("kernel32.dll")] internal static partial uint GetCurrentThreadId();
    [LibraryImport("user32.dll")] internal static partial int PeekMessageW(out Message message, nint window, uint first, uint last, uint remove);
    [LibraryImport("user32.dll")] internal static partial int GetMessageW(out Message message, nint window, uint first, uint last);
    [LibraryImport("user32.dll")] internal static partial int PostThreadMessageW(uint thread, uint message, nuint word, nint value);
    [LibraryImport("user32.dll")] internal static partial int TranslateMessage(in Message message);
    [LibraryImport("user32.dll")] internal static partial nint DispatchMessageW(in Message message);
    [LibraryImport("user32.dll")] internal static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] internal static partial uint GetWindowThreadProcessId(nint window, out uint process);
}
