using System.Reactive;
using DynamicData;
using JetBrains.Annotations;

namespace PoeShared.Modularity;

public interface IConfigProvider 
{
    IObservable<Unit> ConfigHasChanged { [NotNull] get; }
    
    IObservableCache<IPoeEyeConfig, string> Configs { get; }

    void Save();

    void Save(IPoeEyeConfig config);

    TConfig GetActualConfig<TConfig>() where TConfig : IPoeEyeConfig, new();
}
