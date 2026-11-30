using System.Linq.Expressions;
using System.Reactive.Linq;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using PoeShared.Modularity;

namespace PoeShared.Configuration;

/// <summary>Exposes a separately observable section of one atomically persisted JSON configuration.</summary>
public sealed class JsonConfigSectionProvider<TRoot, TSection> : IConfigProvider<TSection>
    where TRoot : class, IPoeEyeConfig, new()
    where TSection : class, IPoeEyeConfig, new()
{
    private readonly JsonConfigProvider<TRoot> root;
    private readonly Func<TRoot, TSection> select;
    private readonly Action<TRoot, TSection> replace;

    public JsonConfigSectionProvider(JsonConfigProvider<TRoot> root, JsonTypeInfo<TSection> contract,
        Func<TRoot, TSection> select, Action<TRoot, TSection> replace)
    {
        this.root = root;
        this.select = select;
        this.replace = replace;
        WhenChanged = root.WhenChanged
            .Select(snapshot => JsonSerializer.Serialize(select(snapshot), contract))
            .DistinctUntilChanged()
            .Select(json => JsonSerializer.Deserialize(json, contract) ?? throw new JsonException("Expected a configuration section."));
    }

    public bool IsBackedBy(JsonConfigProvider<TRoot> provider) => ReferenceEquals(root, provider);

    public TSection ActualConfig => select(root.ActualConfig);
    public IObservable<TSection> WhenChanged { get; }

    public IObservable<T> ListenTo<T>(Expression<Func<TSection, T>> fieldToMonitor) =>
        WhenChanged.Select(fieldToMonitor.Compile(preferInterpretation: true)).DistinctUntilChanged();

    public void Save(TSection config)
    {
        ArgumentNullException.ThrowIfNull(config);
        root.Update(snapshot => replace(snapshot, config));
    }
}
