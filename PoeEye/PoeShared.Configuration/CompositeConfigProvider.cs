using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Subjects;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DynamicData;
using PoeShared.Modularity;

namespace PoeShared.Configuration;

/// <summary>Exposes typed sections through the original aggregate configuration API.</summary>
public sealed class CompositeConfigProvider : IConfigProvider, IDisposable
{
    private readonly Dictionary<Type, ISection> sections = new();
    private readonly SourceCache<IPoeEyeConfig, string> cache = new(config => ConfigKey(config.GetType()));
    private readonly CompositeDisposable subscriptions = new();
    private readonly Subject<Unit> changed = new();
    private readonly ISubject<Unit> notifications;
    private readonly Action save;
    private readonly ThreadLocal<SaveBatch?> activeBatch = new();

    public CompositeConfigProvider(Action save, IObservable<Unit> changes)
    {
        this.save = save;
        notifications = Subject.Synchronize(changed);
        subscriptions.Add(changes.Subscribe(_ =>
        {
            // A root save can replace live section instances whose serialized values stayed the same.
            cache.Edit(update => update.AddOrUpdate(sections.Values.Select(section => section.Actual)));
            PublishChange();
        }));
    }

    public IObservable<Unit> ConfigHasChanged => notifications;
    public IObservableCache<IPoeEyeConfig, string> Configs => cache;

    public void AddSection<T>(IConfigProvider<T> provider) where T : IPoeEyeConfig =>
        AddSectionCore(provider, null);

    /// <summary>Includes an independently persisted section in aggregate saves when its live values change.</summary>
    public void AddIndependentSection<T>(IConfigProvider<T> provider, JsonTypeInfo<T> contract) where T : IPoeEyeConfig =>
        AddSectionCore(provider, contract);

    private void AddSectionCore<T>(IConfigProvider<T> provider, JsonTypeInfo<T>? independentContract) where T : IPoeEyeConfig
    {
        var section = new Section<T>(provider, independentContract);
        sections.Add(typeof(T), section);
        cache.AddOrUpdate(provider.ActualConfig);
        subscriptions.Add(provider.WhenChanged.Subscribe(snapshot =>
        {
            var changedValues = section.RecordSnapshot(snapshot);
            cache.AddOrUpdate(provider.ActualConfig);
            if (changedValues) PublishChange();
        }));
    }

    public void Save()
    {
        if (activeBatch.Value != null)
        {
            SaveSections();
            return;
        }

        var batch = new SaveBatch();
        activeBatch.Value = batch;
        try { SaveSections(); }
        finally
        {
            activeBatch.Value = null;
            if (batch.Changed) PublishChange();
        }
    }

    private void SaveSections()
    {
        // The shared backing file is committed once for all of its sections.
        save();
        foreach (var section in sections.Values) section.SaveIfChanged();
    }

    private void PublishChange()
    {
        if (activeBatch.Value is { } batch) batch.Changed = true;
        else notifications.OnNext(Unit.Default);
    }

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
        changed.Dispose();
        activeBatch.Dispose();
        cache.Dispose();
    }

    private sealed class SaveBatch
    {
        public bool Changed { get; set; }
    }

    private interface ISection
    {
        IPoeEyeConfig Actual { get; }
        void Save(IPoeEyeConfig item);
        void SaveIfChanged();
    }

    private sealed class Section<T> : ISection where T : IPoeEyeConfig
    {
        private readonly IConfigProvider<T> provider;
        private readonly JsonTypeInfo<T>? contract;
        private byte[]? saved;

        public Section(IConfigProvider<T> provider, JsonTypeInfo<T>? contract)
        {
            this.provider = provider;
            this.contract = contract;
            RecordSnapshot(provider.ActualConfig);
        }

        public IPoeEyeConfig Actual => provider.ActualConfig;

        public void Save(IPoeEyeConfig item)
        {
            provider.Save((T)item);
            RecordSnapshot(provider.ActualConfig);
        }

        public void SaveIfChanged()
        {
            if (contract == null) return;
            var current = provider.ActualConfig;
            var snapshot = JsonSerializer.SerializeToUtf8Bytes(current, contract);
            if (snapshot.AsSpan().SequenceEqual(Volatile.Read(ref saved))) return;
            Save(current);
        }

        public bool RecordSnapshot(T snapshot)
        {
            if (contract == null) return false;
            var next = JsonSerializer.SerializeToUtf8Bytes(snapshot, contract);
            var previous = Interlocked.Exchange(ref saved, next);
            return !next.AsSpan().SequenceEqual(previous);
        }
    }
}
