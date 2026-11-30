using System.ComponentModel;
using System.Reactive.Disposables;
using System.Runtime.CompilerServices;

namespace PoeShared.Scaffolding;

/// <summary>Property notifications and disposable ownership without a UI framework dependency.</summary>
public abstract class ReactiveComponent : IDisposableReactiveObject
{
    public CompositeDisposable Anchors { get; } = new();
    public event PropertyChangedEventHandler PropertyChanged;

    public void RaisePropertyChanged([CallerMemberName] string propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    public virtual void Dispose() => Anchors.Dispose();
}
