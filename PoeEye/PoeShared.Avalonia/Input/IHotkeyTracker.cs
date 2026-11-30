namespace PoeShared.Input;

public enum HotkeyTrackingMode { Hold, Click }

public interface IHotkeyTracker : IDisposable
{
    bool IsActive { get; }
    HotkeyTrackingMode Mode { get; set; }
    event Action<bool>? StateChanged;
    void Process(bool pressed);
    void Reset();
}

public sealed class HotkeyTracker : IHotkeyTracker
{
    private bool pressed;
    public bool IsActive { get; private set; }
    public HotkeyTrackingMode Mode { get; set; }
    public event Action<bool>? StateChanged;

    public void Process(bool pressed)
    {
        if (this.pressed == pressed) return;
        this.pressed = pressed;
        if (Mode == HotkeyTrackingMode.Hold) SetActive(pressed);
        else if (!pressed) SetActive(!IsActive);
    }

    public void Reset()
    {
        pressed = false;
        if (Mode == HotkeyTrackingMode.Hold) SetActive(false);
        else IsActive = false;
    }

    private void SetActive(bool active)
    {
        if (IsActive == active) return;
        IsActive = active;
        StateChanged?.Invoke(active);
    }

    public void Dispose()
    {
        StateChanged = null;
        Reset();
    }
}
