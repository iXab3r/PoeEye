namespace PoeShared.Input.Windows;

public sealed class WindowsGlobalHotkeys : IGlobalHotkeys
{
    public IDisposable Register<TAction>(IEnumerable<KeyValuePair<TAction, HotkeyBinding>> bindings,
        Action<TAction, bool> changed) where TAction : notnull => new WindowsHotkeyListener<TAction>(bindings, changed);
}
