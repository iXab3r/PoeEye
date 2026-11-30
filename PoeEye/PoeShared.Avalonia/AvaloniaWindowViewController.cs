using Avalonia.Controls;

namespace PoeShared.ApplicationModel;

public interface IWindowViewController
{
    bool IsVisible { get; }
    bool Topmost { get; set; }
    void Activate();
    void Minimize();
    void Hide();
    void Close();
}

public sealed class AvaloniaWindowViewController(Window window) : IWindowViewController
{
    public bool IsVisible => window.IsVisible;
    public bool Topmost { get => window.Topmost; set => window.Topmost = value; }

    public void Activate()
    {
        window.ShowInTaskbar = true;
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Show();
        window.Activate();
    }

    public void Minimize() => window.WindowState = WindowState.Minimized;
    public void Hide() => window.Hide();
    public void Close() => window.Close();
}
