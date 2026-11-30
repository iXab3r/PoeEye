using Avalonia.Controls;

namespace PoeShared.Overlays;

public interface IOverlayWindowController : IDisposable
{
    bool IsVisible { get; }
    bool IsEnabled { get; set; }
    IDisposable RegisterChild(DesktopOverlayWindow window);
    IReadOnlyList<Window> GetChildren();
    void RememberActiveWindow();
    void ActivateLastActiveWindow();
}

public sealed class OverlayWindowController(Func<Window?> activeWindow) : IOverlayWindowController
{
    private readonly List<DesktopOverlayWindow> windows = [];
    private bool enabled = true;
    private Window? previouslyActive;

    public bool IsVisible => windows.Any(window => window.IsVisible);
    public bool IsEnabled
    {
        get => enabled;
        set
        {
            if (enabled == value) return;
            enabled = value;
            if (!enabled)
                foreach (var window in windows) window.Hide();
        }
    }

    public IDisposable RegisterChild(DesktopOverlayWindow window)
    {
        if (windows.Contains(window)) throw new InvalidOperationException("The overlay is already registered.");
        windows.Add(window);
        return new Registration(() => windows.Remove(window));
    }

    public IReadOnlyList<Window> GetChildren() => windows.ToArray();
    public void RememberActiveWindow() => previouslyActive = activeWindow();
    public void ActivateLastActiveWindow() => (previouslyActive ?? activeWindow())?.Activate();

    public void Dispose()
    {
        foreach (var window in windows.ToArray()) window.Close();
        windows.Clear();
    }

    private sealed class Registration(Action dispose) : IDisposable
    {
        private Action? action = dispose;
        public void Dispose() => Interlocked.Exchange(ref action, null)?.Invoke();
    }
}
