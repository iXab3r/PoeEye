namespace PoeShared.Input;

public interface IGlobalHotkeys
{
    /// <summary>Register shortcuts on the UI thread. Disposing the registration releases its hooks.</summary>
    IDisposable Register<TAction>(IEnumerable<KeyValuePair<TAction, HotkeyBinding>> bindings,
        Action<TAction, bool> changed) where TAction : notnull;
}
