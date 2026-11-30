using System.Diagnostics.CodeAnalysis;
using PoeShared.Prism;
using Unity;
using Unity.Lifetime;

namespace PoeShared.Avalonia.Unity;

/// <summary>Registers statically known Unity products and closed factories for trimmed desktop applications.</summary>
public static class UnityRegistrations
{
    public static void RegisterProduct<T, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TImplementation>(
        this IUnityContainer container, ITypeLifetimeManager? lifetime = null) where TImplementation : T =>
        container.RegisterType<T, TImplementation>(lifetime ?? new TransientLifetimeManager());

    public static void RegisterClosedFactory<T>(this IUnityContainer container) =>
        container.RegisterFactory<IFactory<T>>(c => new DelegateFactory<T>(() => c.Resolve<T>()));

    public static void RegisterClosedFactory<T, TArg>(this IUnityContainer container) =>
        container.RegisterFactory<IFactory<T, TArg>>(c => new Factory<T, TArg>(c));
}
