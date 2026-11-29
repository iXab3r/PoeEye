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

    public JsonConfigProvider(JsonTypeInfo<TConfig> contract, Func<TConfig> read, Action<TConfig> write)
    {
        this.contract = contract;
        this.write = write;
        changes = new(JsonSerializer.SerializeToUtf8Bytes(read(), contract));
        WhenChanged = changes.Select(Deserialize);
    }

    public TConfig ActualConfig => Deserialize(changes.Value);
    public IObservable<TConfig> WhenChanged { get; }

    public IObservable<T> ListenTo<T>(Expression<Func<TConfig, T>> fieldToMonitor) =>
        WhenChanged.Select(fieldToMonitor.Compile(preferInterpretation: true)).DistinctUntilChanged();

    public void Save(TConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var snapshot = JsonSerializer.SerializeToUtf8Bytes(config, contract);
        lock (gate)
        {
            // Also write on the first save of an imported profile, even if the user kept its values.
            write(Deserialize(snapshot));
            if (!changes.Value.AsSpan().SequenceEqual(snapshot)) changes.OnNext(snapshot);
        }
    }

    private TConfig Deserialize(byte[] snapshot) =>
        JsonSerializer.Deserialize(snapshot, contract) ?? throw new JsonException("Expected a configuration object.");

    public void Dispose() => changes.Dispose();
}
