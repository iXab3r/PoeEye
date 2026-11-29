using System.ComponentModel;
using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace PoeShared.Overlays.Windows;

public sealed partial class WindowsOverlayInput : IOverlayInput
{
    public void SetEditing(Window window, bool editing)
    {
        const int exStyle = -20, layered = 0x80000, transparent = 0x20, noActivate = 0x08000000;
        var hwnd = window.TryGetPlatformHandle()?.Handle ?? throw new InvalidOperationException("Overlay window has no platform handle.");
        var style = GetWindowLongW(hwnd, exStyle) | layered | noActivate;
        style = editing ? style & ~transparent : style | transparent;
        if (SetWindowLongW(hwnd, exStyle, style) == 0 && Marshal.GetLastPInvokeError() != 0)
            throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    [LibraryImport("user32.dll")]
    private static partial int GetWindowLongW(nint hwnd, int index);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial int SetWindowLongW(nint hwnd, int index, int style);
}
