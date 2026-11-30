using System.Reactive.Concurrency;
using Avalonia.Threading;

namespace PoeShared.Input.Windows;

public sealed class WindowsGlobalHotkeys : IGlobalHotkeys
{
    private readonly IScheduler input;
    private readonly IScheduler ui;
    private readonly IWindowTracker foreground;

    public WindowsGlobalHotkeys()
        : this(ImmediateScheduler.Instance, new SynchronizationContextScheduler(new AvaloniaSynchronizationContext(), true), new WindowsWindowTracker()) { }

    public WindowsGlobalHotkeys(IScheduler input, IScheduler ui, IWindowTracker foreground)
    {
        this.input = input;
        this.ui = ui;
        this.foreground = foreground;
    }

    public IDisposable Register<TAction>(IEnumerable<KeyValuePair<TAction, HotkeyBinding>> bindings,
        Action<TAction, bool> changed) where TAction : notnull => new WindowsHotkeyListener<TAction>(bindings, changed, input, ui, foreground);
}
