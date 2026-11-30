using System.Linq.Expressions;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using PoeShared.Modularity;

namespace PoeShared.Configuration;

public interface IConfigSectionRegistry
{
    IConfigProvider<T> Register<T>(JsonTypeInfo<T> contract, Func<T> defaults) where T : class, IPoeEyeConfig;
}

/// <summary>Registers source-generated contracts for additional sections in an existing profile.</summary>
public sealed class ConfigSectionRegistry : IConfigSectionRegistry, IDisposable
{
    private readonly Dictionary<Type, ISection> sections = new();
    private readonly CompositeDisposable registrations = new();
    private LegacyConfigDocument? document;
    private Action<Action>? synchronize;
    private Action? save;
    private CompositeConfigProvider? aggregate;

    public void LoadFrom(LegacyConfigDocument value) => document = value;

    public void WriteTo(LegacyConfigDocument value)
    {
        foreach (var section in sections.Values) section.Write(value);
    }

    public void Connect<TRoot>(JsonConfigProvider<TRoot> root, CompositeConfigProvider aggregate)
        where TRoot : class, IPoeEyeConfig, new()
    {
        synchronize = root.Synchronize;
        save = root.SaveCurrent;
        this.aggregate = aggregate;
        registrations.Add(root.WhenSaved.Subscribe(_ =>
        {
            foreach (var section in sections.Values.ToArray()) section.PublishCurrent();
        }));
    }

    public IConfigProvider<T> Register<T>(JsonTypeInfo<T> contract, Func<T> defaults) where T : class, IPoeEyeConfig
    {
        var execute = synchronize ?? throw new InvalidOperationException("The profile has not been connected.");
        ExternalSection<T>? provider = null;
        execute(() =>
        {
            var existing = document?.GetSection(typeof(T).FullName!);
            var value = existing?.Deserialize(contract) ?? defaults();
            var created = new ExternalSection<T>(contract, value, execute, save!);
            try { aggregate!.AddSection(created); }
            catch { created.Dispose(); throw; }
            sections.Add(typeof(T), created);
            registrations.Add(created);
            provider = created;
        });
        return provider!;
    }

    public void Dispose() => registrations.Dispose();

    private interface ISection
    {
        void Write(LegacyConfigDocument document);
        void PublishCurrent();
    }

    private sealed class ExternalSection<T> : IConfigProvider<T>, ISection, IDisposable where T : class, IPoeEyeConfig
    {
        private readonly JsonTypeInfo<T> contract;
        private readonly BehaviorSubject<byte[]> changes;
        private readonly Action<Action> synchronize;
        private readonly Action persist;
        private T actual;

        public ExternalSection(JsonTypeInfo<T> contract, T value, Action<Action> synchronize, Action persist)
        {
            this.contract = contract;
            this.synchronize = synchronize;
            this.persist = persist;
            actual = value;
            changes = new(JsonSerializer.SerializeToUtf8Bytes(value, contract));
            WhenChanged = changes.Select(Deserialize);
        }

        public T ActualConfig => Volatile.Read(ref actual);
        public IObservable<T> WhenChanged { get; }

        public IObservable<TValue> ListenTo<TValue>(Expression<Func<T, TValue>> fieldToMonitor) =>
            WhenChanged.Select(fieldToMonitor.Compile(preferInterpretation: true)).DistinctUntilChanged();

        public void Save(T config)
        {
            ArgumentNullException.ThrowIfNull(config);
            synchronize(() =>
            {
                var bytes = JsonSerializer.SerializeToUtf8Bytes(config, contract);
                var previous = ActualConfig;
                if (!ReferenceEquals(config, previous)) Volatile.Write(ref actual, Deserialize(bytes));
                try { persist(); }
                catch
                {
                    Volatile.Write(ref actual, previous);
                    throw;
                }
            });
        }

        public void Write(LegacyConfigDocument document)
        {
            var current = ActualConfig;
            var type = typeof(T);
            var section = document.GetOrAddSection(type.Assembly.GetName().Name!, type.FullName!,
                current is IPoeEyeConfigVersioned versioned ? versioned.Version : 0);
            if (JsonSerializer.SerializeToNode(current, contract) is not JsonObject serialized)
                throw new JsonException($"Section {type.FullName} must be a JSON object.");
            foreach (var (name, value) in serialized) section[name] = value?.DeepClone();
        }

        public void PublishCurrent() => Publish(JsonSerializer.SerializeToUtf8Bytes(ActualConfig, contract));

        private void Publish(byte[] bytes)
        {
            if (!changes.Value.AsSpan().SequenceEqual(bytes)) changes.OnNext(bytes);
        }

        private T Deserialize(byte[] bytes) =>
            JsonSerializer.Deserialize(bytes, contract) ?? throw new JsonException("Expected a configuration section.");

        public void Dispose() => changes.Dispose();
    }
}
