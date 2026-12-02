using PoeShared.Blazor.Wpf;

namespace PoeShared.Windowing;

/// <summary>A window configured through its controller before its Avalonia content is created.</summary>
public interface IAvaloniaWindow : INativeWindow
{
    Unity.IUnityContainer? Container { get; set; }
    Type? ViewType { get; set; }
    Type? ViewTypeForTitleBar { get; set; }
    object? DataContext { get; set; }
}

/// <summary>Desktop composition boundary for an application-supplied Window.</summary>
public interface IAvaloniaWindowHost : IAvaloniaWindow
{
    Avalonia.Controls.Window GetOrCreateView();
    void Attach(Avalonia.Controls.Window window);
}

public interface IAvaloniaWindowConfigurator
{
    void Configure(IAvaloniaWindow window);
}

public interface IAvaloniaWindowAccessor
{
    IAvaloniaWindow Window { get; }
    bool AreWindowShortcutsSuppressed { get; }
    IDisposable SuppressWindowShortcuts();
}

internal sealed class AvaloniaWindowAccessor(IAvaloniaWindow window) : IAvaloniaWindowAccessor, IDisposable
{
    private readonly PoeShared.Services.SharedResourceLatch shortcuts = new("WindowShortcuts");
    public IAvaloniaWindow Window { get; } = window;
    public bool AreWindowShortcutsSuppressed => shortcuts.IsBusy;
    public IDisposable SuppressWindowShortcuts() => shortcuts.Rent();
    public void Dispose() => shortcuts.Dispose();
}
