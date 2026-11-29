using Avalonia.Input;

namespace PoeShared.Input;

public enum MouseKey { None, Left, Right, Middle, X1, X2, WheelUp, WheelDown }

public sealed record Shortcut(Key Key, KeyModifiers Modifiers, MouseKey Mouse = MouseKey.None)
{
    public override string ToString()
    {
        if (Mouse == MouseKey.None) return new KeyGesture(Key, Modifiers).ToString();
        var name = Mouse switch { MouseKey.X1 => "MouseXButton1", MouseKey.X2 => "MouseXButton2",
            MouseKey.WheelDown or MouseKey.WheelUp => Mouse.ToString(), _ => "Mouse" + Mouse };
        return Modifiers == KeyModifiers.None ? name : $"{Modifiers}+{name}";
    }
}

public sealed class HotkeyBinding
{
    public Shortcut? Primary { get; set; }
    public Shortcut? Alternative { get; set; }
    public bool Suppress { get; set; } = true;
    public bool IgnoreModifiers { get; set; }
    public bool HasModifiers => Primary?.Modifiers > 0 || Alternative?.Modifiers > 0;
}
