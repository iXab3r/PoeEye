namespace PoeShared.Windowing;

/// <summary>Desktop coordinates and outer dimensions in physical pixels.</summary>
public readonly record struct WindowPoint(int X, int Y);
public readonly record struct WindowSize(int Width, int Height);
public readonly record struct WindowRect(int X, int Y, int Width, int Height)
{
    public WindowPoint Location => new(X, Y);
    public WindowSize Size => new(Width, Height);
}
