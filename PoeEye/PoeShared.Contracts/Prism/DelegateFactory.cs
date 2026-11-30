namespace PoeShared.Prism;

public sealed class DelegateFactory<T>(Func<T> create) : IFactory<T>
{
    public T Create() => create();
}

public sealed class DelegateFactory<T, TArg>(Func<TArg, T> create) : IFactory<T, TArg>
{
    public T Create(TArg argument) => create(argument);
}
