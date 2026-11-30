using System.Reactive;
using System.Reactive.Disposables;
using DynamicData;
using PoeShared.Modularity;

namespace PoeShared.Configuration;

/// <summary>Exposes typed sections through the original aggregate configuration API.</summary>
public sealed class CompositeConfigProvider : IConfigProvider, IDisposable
{
    private readonly Dictionary<Type, ISection> sections = new();
    private readonly SourceCache<IPoeEyeConfig, string> cache = new(config => ConfigKey(config.GetType()));
    private readonly CompositeDisposable subscriptions = new();
    private readonly Action save;

    public CompositeConfigProvider(Action save, IObservable<Unit> changes)
    {
        this.save = save;
        ConfigHasChanged = changes;
        // A root save can replace live section instances whose serialized values stayed the same.
        subscriptions.Add(changes.Subscribe(_ => cache.Edit(update =>
            update.AddOrUpdate(sections.Values.Select(section => section.Actual)))));
    }

    public IObservable<Unit> ConfigHasChanged { get; }
    public IObservableCache<IPoeEyeConfig, string> Configs => cache;

    public void AddSection<T>(IConfigProvider<T> provider) where T : IPoeEyeConfig
    {
        sections.Add(typeof(T), new Section<T>(provider));
        subscriptions.Add(provider.WhenChanged.Subscribe(_ => cache.AddOrUpdate(provider.ActualConfig)));
    }

    public void Save() => save();

    public void Save(IPoeEyeConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        Resolve(config.GetType()).Save(config);
    }

    public T GetActualConfig<T>() where T : IPoeEyeConfig, new() => (T)Resolve(typeof(T)).Actual;

    private ISection Resolve(Type type) => sections.TryGetValue(type, out var section) ? section :
        throw new InvalidOperationException($"No configuration section for {type.FullName} is registered.");

    private static string ConfigKey(Type type) => $"{type.Namespace}.{type.Name}";

    public void Dispose()
    {
        subscriptions.Dispose();
        cache.Dispose();
    }

    private interface ISection
    {
        IPoeEyeConfig Actual { get; }
        void Save(IPoeEyeConfig item);
    }

    private sealed class Section<T>(IConfigProvider<T> provider) : ISection where T : IPoeEyeConfig
    {
        public IPoeEyeConfig Actual => provider.ActualConfig;
        public void Save(IPoeEyeConfig item) => provider.Save((T)item);
    }
}
