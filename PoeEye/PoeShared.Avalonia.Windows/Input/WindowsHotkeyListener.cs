using System.ComponentModel;
using System.Runtime.InteropServices;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.Win32.Input;

using static PoeShared.Input.Windows.WindowsHookInterop;

namespace PoeShared.Input.Windows;

// Only configured inputs enter the state machine. Both assignments can hold the same action at once.
internal sealed class WindowsHotkeyListener<TAction> : IDisposable where TAction : notnull
{
    private sealed record Registration(TAction Action, KeyModifiers Modifiers, bool Ignore, bool Suppress);
    private readonly Dictionary<int, List<Registration>> bindings = new();
    private readonly Dictionary<int, List<Registration>> active = new();
    private readonly HashSet<int> down = new(), suppressed = new();
    private readonly Action<TAction, bool> changed;
    private readonly HookProc keyboard, mouse;
    private nint keyboardHook, mouseHook;
    private bool disposed;

    public WindowsHotkeyListener(IEnumerable<KeyValuePair<TAction, HotkeyBinding>> entries, Action<TAction, bool> changed)
    {
        this.changed = changed;
        foreach (var (action, binding) in entries)
        foreach (var chord in new[] { binding.Primary, binding.Alternative }.Distinct().OfType<Shortcut>())
        {
            int code = chord.Mouse == MouseKey.None ? KeyInterop.VirtualKeyFromKey(chord.Key) : -(int)chord.Mouse;
            if (code == 0) continue;
            if (!bindings.TryGetValue(code, out var registrations)) bindings[code] = registrations = [];
            registrations.Add(new(action, chord.Modifiers, binding.IgnoreModifiers && !binding.HasModifiers, binding.Suppress));
        }
        keyboard = OnKeyboard;
        mouse = OnMouse;
        try
        {
            if (bindings.Count != 0) keyboardHook = Install(13, keyboard);
            if (bindings.Keys.Any(code => code < 0)) mouseHook = Install(14, mouse);
        }
        catch { Dispose(); throw; }
    }

    private static nint Install(int id, HookProc callback)
    {
        var hook = SetWindowsHookExW(id, Marshal.GetFunctionPointerForDelegate(callback), GetModuleHandleW(0), 0);
        return hook != 0 ? hook : throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    private nint OnKeyboard(int code, nuint message, nint data)
    {
        if (code == 0)
        {
            int vk = Marshal.ReadInt32(data);
            bool pressed = (Marshal.ReadInt32(data, 8) & 0x80) == 0;
            if (!pressed && Modifier(vk) is var modifier && modifier != 0)
            {
                foreach (var pair in active.ToArray())
                    Release(pair.Key, pair.Value.Where(r => (r.Modifiers & modifier) != 0).ToList());
            }
            if (Handle(vk, pressed)) return 1;
        }
        return CallNextHookEx(0, code, message, data);
    }

    private nint OnMouse(int code, nuint message, nint data)
    {
        if (code == 0)
        {
            var button = message switch
            {
                0x201 or 0x202 => MouseKey.Left, 0x204 or 0x205 => MouseKey.Right,
                0x207 or 0x208 => MouseKey.Middle,
                0x20A => (Marshal.ReadInt32(data, 8) >> 16) > 0 ? MouseKey.WheelUp : MouseKey.WheelDown,
                0x20B or 0x20C => (Marshal.ReadInt32(data, 8) >> 16) == 1 ? MouseKey.X1 : MouseKey.X2,
                _ => MouseKey.None
            };
            if (button != MouseKey.None)
            {
                bool suppress = Handle(-(int)button, message is 0x201 or 0x204 or 0x207 or 0x20A or 0x20B);
                if (message == 0x20A) Handle(-(int)button, false);
                if (suppress) return 1;
            }
        }
        return CallNextHookEx(0, code, message, data);
    }

    private bool Handle(int code, bool pressed)
    {
        if (!bindings.TryGetValue(code, out var registrations)) return false;
        if (!pressed)
        {
            down.Remove(code);
            if (active.TryGetValue(code, out var old)) Release(code, old.ToList());
            return suppressed.Remove(code);
        }
        if (!down.Add(code)) return suppressed.Contains(code);
        var modifiers = CurrentModifiers();
        var matches = registrations.Where(r => r.Ignore || r.Modifiers == modifiers).Distinct().ToList();
        if (matches.Count == 0) return false;
        foreach (var action in matches.Select(r => r.Action).Distinct())
            if (!Active(action)) Notify(action, true);
        active[code] = matches;
        if (matches.Any(r => r.Suppress)) suppressed.Add(code);
        return suppressed.Contains(code);
    }

    private void Release(int code, List<Registration> released)
    {
        var list = active[code];
        foreach (var r in released) list.Remove(r);
        if (list.Count == 0) active.Remove(code);
        foreach (var action in released.Select(r => r.Action).Distinct())
            if (!Active(action)) Notify(action, false);
    }

    private bool Active(TAction action) => active.Values.Any(list => list.Any(r => EqualityComparer<TAction>.Default.Equals(r.Action, action)));
    private void Notify(TAction action, bool pressed) =>
        Dispatcher.UIThread.Post(() => { if (!disposed) changed(action, pressed); });

    private static KeyModifiers Modifier(int vk) => vk switch
    {
        0xA0 or 0xA1 => KeyModifiers.Shift, 0xA2 or 0xA3 => KeyModifiers.Control,
        0xA4 or 0xA5 => KeyModifiers.Alt, 0x5B or 0x5C => KeyModifiers.Meta, _ => 0
    };

    private static KeyModifiers CurrentModifiers()
    {
        KeyModifiers result = 0;
        if (GetAsyncKeyState(0x10) < 0) result |= KeyModifiers.Shift;
        if (GetAsyncKeyState(0x11) < 0) result |= KeyModifiers.Control;
        if (GetAsyncKeyState(0x12) < 0) result |= KeyModifiers.Alt;
        if (GetAsyncKeyState(0x5B) < 0 || GetAsyncKeyState(0x5C) < 0) result |= KeyModifiers.Meta;
        return result;
    }

    public void Dispose()
    {
        disposed = true;
        if (keyboardHook != 0) UnhookWindowsHookEx(keyboardHook);
        if (mouseHook != 0) UnhookWindowsHookEx(mouseHook);
        keyboardHook = mouseHook = 0;
    }

}
