using System.Runtime.CompilerServices;

// Existing consumers reference PoeShared's original init-only setter modifier.
[assembly: TypeForwardedTo(typeof(IsExternalInit))]
