using System.Reactive;
using System.Linq.Expressions;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using PoeShared.Modularity;

namespace PoeShared.Configuration;

/// <summary>A typed provider for hosts that supply a JSON contract and their own storage or migration policy.</summary>
public sealed class JsonConfigProvider<TConfig> : IConfigProvider<TConfig>, IDisposable where TConfig : class, IPoeEyeConfig, new()
{
    private readonly object gate = new();
    private readonly JsonTypeInfo<TConfig> contract;
    private readonly Action<TConfig> write;
    private readonly BehaviorSubject<byte[]> changes;
    private readonly Subject<Unit> saved = new();
    private TConfig actualConfig;

    public JsonConfigProvider(JsonTypeInfo<TConfig> contract, Func<TConfig> read, Action<TConfig> write)
    {
        this.contract = contract;
        this.write = write;
        actualConfig = read();
        changes = new(JsonSerializer.SerializeToUtf8Bytes(actualConfig, contract));
        WhenChanged = changes.Select(Deserialize);
    }

    public TConfig ActualConfig => Volatile.Read(ref actualConfig);
    public IObservable<TConfig> WhenChanged { get; }
    public IObservable<Unit> WhenSaved => saved;

    public IObservable<T> ListenTo<T>(Expression<Func<TConfig, T>> fieldToMonitor) =>
        WhenChanged.Select(fieldToMonitor.Compile(preferInterpretation: true)).DistinctUntilChanged();

    public void Save(TConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        lock (gate)
        {
            var snapshot = JsonSerializer.SerializeToUtf8Bytes(config, contract);
            // Also write on the first save of an imported profile, even if the user kept its values.
            var persisted = Deserialize(snapshot);
            write(persisted);
            if (!changes.Value.AsSpan().SequenceEqual(snapshot))
            {
                if (!ReferenceEquals(config, actualConfig)) Volatile.Write(ref actualConfig, persisted);
                changes.OnNext(snapshot);
            }
            saved.OnNext(Unit.Default);
        }
    }

    internal void Synchronize(Action action)
    {
        lock (gate) action();
    }

    internal void Update(Action<TConfig> update)
    {
        lock (gate)
        {
            var snapshot = Deserialize(JsonSerializer.SerializeToUtf8Bytes(actualConfig, contract));
            update(snapshot);
            Save(snapshot);
        }
    }

    internal void SaveCurrent()
    {
        lock (gate) Save(actualConfig);
    }

    private TConfig Deserialize(byte[] snapshot) =>
        JsonSerializer.Deserialize(snapshot, contract) ?? throw new JsonException("Expected a configuration object.");

    public void Dispose()
    {
        saved.Dispose();
        changes.Dispose();
    }
}

public static class ConfigProviderExtensions
{
    /// <summary>Persist the live configuration. For JSON providers this is atomic with respect to another Save.</summary>
    public static void SaveCurrent<T>(this IConfigProvider<T> provider) where T : class, IPoeEyeConfig, new()
    {
        if (provider is JsonConfigProvider<T> json) json.SaveCurrent();
        else provider.Save(provider.ActualConfig);
    }
}
