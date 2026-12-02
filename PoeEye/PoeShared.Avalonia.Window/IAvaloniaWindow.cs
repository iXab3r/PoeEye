using System.Diagnostics.CodeAnalysis;

namespace PoeShared.Windowing;

/// <summary>A window configured through its controller before its Avalonia content is created.</summary>
public interface IAvaloniaWindow : INativeWindow
{
    Unity.IUnityContainer? Container { get; set; }
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)]
    Type? ViewType { get; set; }
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)]
    Type? ViewTypeForTitleBar { get; set; }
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

internal sealed class AvaloniaWindowAccessor(IAvaloniaWindow window) : IAvaloniaWindowAccessor
{
    private int shortcutLeases;
    public IAvaloniaWindow Window { get; } = window;
    public bool AreWindowShortcutsSuppressed => Volatile.Read(ref shortcutLeases) > 0;
    public IDisposable SuppressWindowShortcuts()
    {
        Interlocked.Increment(ref shortcutLeases);
        return System.Reactive.Disposables.Disposable.Create(() => Interlocked.Decrement(ref shortcutLeases));
    }
}
