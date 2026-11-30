using System.Text.Json.Serialization;
using Avalonia.Input;

namespace PoeShared.Input;

public enum MouseKey { None, Left, Right, Middle, X1, X2, WheelUp, WheelDown }

public sealed record Shortcut(Key Key, KeyModifiers Modifiers, MouseKey Mouse = MouseKey.None)
{
    [JsonIgnore]
    public bool IsModifierKey => Mouse == MouseKey.None && Key is Key.LeftCtrl or Key.RightCtrl or
        Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin;

    [JsonIgnore]
    public bool CanSuppress => Mouse is MouseKey.None or MouseKey.Middle or MouseKey.X1 or MouseKey.X2;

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
    [JsonIgnore]
    public bool HandleApplicationKeys { get; set; } = true;
    [JsonIgnore]
    public bool CanSuppressHotkey => Primary?.CanSuppress != false && Alternative?.CanSuppress != false;
    public bool SuppressKey(Shortcut shortcut) => Suppress && CanSuppressHotkey && !shortcut.IsModifierKey;
    public bool HasModifiers => Primary?.Modifiers > 0 || Alternative?.Modifiers > 0;
}
