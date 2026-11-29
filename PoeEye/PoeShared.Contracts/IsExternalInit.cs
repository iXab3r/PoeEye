#if NETSTANDARD2_1
namespace System.Runtime.CompilerServices;

// Older PoeShared assemblies used this type in the signatures of init-only setters.
[System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
public sealed class IsExternalInit { }
#else
[assembly: System.Runtime.CompilerServices.TypeForwardedTo(typeof(System.Runtime.CompilerServices.IsExternalInit))]
#endif
