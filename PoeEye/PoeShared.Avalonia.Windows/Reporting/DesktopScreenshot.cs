using System.ComponentModel;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace PoeShared.Reporting.Windows;

internal static class DesktopScreenshot
{
    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, SizeImage;
        public int XPelsPerMeter, YPelsPerMeter;
        public uint ColorsUsed, ColorsImportant;
    }

    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, ref BitmapInfo info, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll", SetLastError = true)] private static extern bool BitBlt(nint dest, int x, int y, int width, int height, nint source, int sx, int sy, uint operation);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();

    public static void Save(PixelRect bounds, string path)
    {
        var screen = GetDC(0);
        nint buffer = 0, dib = 0, previous = 0;
        try
        {
            buffer = CreateCompatibleDC(screen);
            var info = new BitmapInfo { Size = (uint)Marshal.SizeOf<BitmapInfo>(), Width = bounds.Width,
                Height = -bounds.Height, Planes = 1, BitCount = 32 };
            dib = CreateDIBSection(screen, ref info, 0, out var pixels, 0, 0);
            if (screen == 0 || buffer == 0 || dib == 0) throw new IOException("Cannot allocate the desktop screenshot.");
            previous = SelectObject(buffer, dib);
            if (!BitBlt(buffer, 0, 0, bounds.Width, bounds.Height, screen, bounds.X, bounds.Y, 0x40CC0020))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            GdiFlush();
            using var bitmap = new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Opaque, pixels,
                bounds.Size, new Vector(96, 96), checked(bounds.Width * 4));
            bitmap.Save(path, new PngBitmapEncoderOptions());
        }
        finally
        {
            if (previous != 0) SelectObject(buffer, previous);
            if (dib != 0) DeleteObject(dib);
            if (buffer != 0) DeleteDC(buffer);
            if (screen != 0) ReleaseDC(0, screen);
        }
    }
}
