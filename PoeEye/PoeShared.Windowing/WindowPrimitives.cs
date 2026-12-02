namespace PoeShared.Windowing;

public enum WindowResizeMode { NoResize, CanMinimize, CanResize, CanResizeWithGrip }
public enum WindowState { Normal, Minimized, Maximized, FullScreen }
public enum WindowStartupLocation { Manual, CenterScreen, CenterOwner }

public readonly record struct WindowInsets(double Left, double Top, double Right, double Bottom)
{
    public WindowInsets(double uniform) : this(uniform, uniform, uniform, uniform) { }
    public override string ToString() => FormattableString.Invariant($"{Left},{Top},{Right},{Bottom}");
}

public readonly record struct Argb32(byte A, byte R, byte G, byte B)
{
    public override string ToString() => $"#{A:X2}{R:X2}{G:X2}{B:X2}";
}

[Flags]
public enum WindowModifiers { None = 0, Alt = 1, Control = 2, Shift = 4, Meta = 8 }
public enum WindowMouseButton { Left, Middle, Right, XButton1, XButton2 }

public sealed class WindowKeyEventArgs(WindowKey key, WindowPhysicalKey physicalKey, WindowModifiers modifiers) : EventArgs
{
    public WindowKey Key { get; } = key;
    public WindowPhysicalKey PhysicalKey { get; } = physicalKey;
    public WindowModifiers Modifiers { get; } = modifiers;
    public bool Handled { get; set; }
}

/// <summary>Pointer position in logical units relative to the window client area, including its custom title bar.</summary>
public sealed class WindowPointerEventArgs(double x, double y, WindowModifiers modifiers, WindowMouseButton? button, int clickCount) : EventArgs
{
    public double X { get; } = x;
    public double Y { get; } = y;
    public WindowModifiers Modifiers { get; } = modifiers;
    public WindowMouseButton? Button { get; } = button;
    public int ClickCount { get; } = clickCount;
    public bool Handled { get; set; }
}
