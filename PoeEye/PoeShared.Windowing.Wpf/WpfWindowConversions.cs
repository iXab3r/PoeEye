using WpfTypes = System.Windows;
using Media = System.Windows.Media;

namespace PoeShared.Windowing.Wpf;

public static class WpfWindowConversions
{
    public static WindowKeyEventArgs ToWindowEventArgs(this System.Windows.Input.KeyEventArgs e)
    {
        var key = e.Key switch
        {
            System.Windows.Input.Key.System => e.SystemKey,
            System.Windows.Input.Key.ImeProcessed => e.ImeProcessedKey,
            System.Windows.Input.Key.DeadCharProcessed => e.DeadCharProcessedKey,
            _ => e.Key
        };
        return new WindowKeyEventArgs((WindowKey)key, WpfPhysicalKeyboard.Read(e),
            (WindowModifiers)e.KeyboardDevice.Modifiers) { Handled = e.Handled };
    }

    public static WindowPointerEventArgs ToWindowEventArgs(this System.Windows.Input.MouseEventArgs e, System.Windows.IInputElement relativeTo)
    {
        var point = e.GetPosition(relativeTo);
        var button = e as System.Windows.Input.MouseButtonEventArgs;
        return new WindowPointerEventArgs(point.X, point.Y, (WindowModifiers)System.Windows.Input.Keyboard.Modifiers,
            button == null ? null : (WindowMouseButton)button.ChangedButton, button?.ClickCount ?? 0) { Handled = e.Handled };
    }

    public static WindowRect ToWindowRect(this System.Drawing.Rectangle value) => new(value.X, value.Y, value.Width, value.Height);
    public static System.Drawing.Rectangle ToDrawingRectangle(this WindowRect value) => new(value.X, value.Y, value.Width, value.Height);
    public static WindowPoint ToWindowPoint(this System.Drawing.Point value) => new(value.X, value.Y);
    public static System.Drawing.Point ToDrawingPoint(this WindowPoint value) => new(value.X, value.Y);
    public static WindowSize ToWindowSize(this System.Drawing.Size value) => new(value.Width, value.Height);
    public static System.Drawing.Size ToDrawingSize(this WindowSize value) => new(value.Width, value.Height);

    public static Argb32 ToArgb32(this Media.Color value) => new(value.A, value.R, value.G, value.B);
    public static Media.Color ToWpfColor(this Argb32 value) => Media.Color.FromArgb(value.A, value.R, value.G, value.B);
    public static WindowInsets ToWindowInsets(this WpfTypes.Thickness value) => new(value.Left, value.Top, value.Right, value.Bottom);
    public static WpfTypes.Thickness ToWpfThickness(this WindowInsets value) => new(value.Left, value.Top, value.Right, value.Bottom);

    public static WindowResizeMode ToWindowResizeMode(this WpfTypes.ResizeMode value) => value switch
    {
        WpfTypes.ResizeMode.NoResize => WindowResizeMode.NoResize,
        WpfTypes.ResizeMode.CanMinimize => WindowResizeMode.CanMinimize,
        WpfTypes.ResizeMode.CanResize => WindowResizeMode.CanResize,
        WpfTypes.ResizeMode.CanResizeWithGrip => WindowResizeMode.CanResizeWithGrip,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, "No corresponding window value")
    };

    public static WpfTypes.ResizeMode ToWpfResizeMode(this WindowResizeMode value) => value switch
    {
        WindowResizeMode.NoResize => WpfTypes.ResizeMode.NoResize,
        WindowResizeMode.CanMinimize => WpfTypes.ResizeMode.CanMinimize,
        WindowResizeMode.CanResize => WpfTypes.ResizeMode.CanResize,
        WindowResizeMode.CanResizeWithGrip => WpfTypes.ResizeMode.CanResizeWithGrip,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, "No corresponding window value")
    };

    public static WindowState ToWindowState(this WpfTypes.WindowState value) => value switch
    {
        WpfTypes.WindowState.Normal => WindowState.Normal,
        WpfTypes.WindowState.Minimized => WindowState.Minimized,
        WpfTypes.WindowState.Maximized => WindowState.Maximized,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, "No corresponding window value")
    };

    public static WpfTypes.WindowState ToWpfWindowState(this WindowState value) => value switch
    {
        WindowState.Normal => WpfTypes.WindowState.Normal,
        WindowState.Minimized => WpfTypes.WindowState.Minimized,
        WindowState.Maximized => WpfTypes.WindowState.Maximized,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, "No corresponding window value")
    };

    public static WindowStartupLocation ToWindowStartupLocation(this WpfTypes.WindowStartupLocation value) => value switch
    {
        WpfTypes.WindowStartupLocation.Manual => WindowStartupLocation.Manual,
        WpfTypes.WindowStartupLocation.CenterScreen => WindowStartupLocation.CenterScreen,
        WpfTypes.WindowStartupLocation.CenterOwner => WindowStartupLocation.CenterOwner,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, "No corresponding window value")
    };

    public static WpfTypes.WindowStartupLocation ToWpfWindowStartupLocation(this WindowStartupLocation value) => value switch
    {
        WindowStartupLocation.Manual => WpfTypes.WindowStartupLocation.Manual,
        WindowStartupLocation.CenterScreen => WpfTypes.WindowStartupLocation.CenterScreen,
        WindowStartupLocation.CenterOwner => WpfTypes.WindowStartupLocation.CenterOwner,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, "No corresponding window value")
    };
}
