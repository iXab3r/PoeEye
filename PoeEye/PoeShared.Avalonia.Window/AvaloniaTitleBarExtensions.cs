namespace PoeShared.Windowing;

internal static class AvaloniaTitleBarExtensions
{
    internal static TitleBarDisplayMode ResolveForAvalonia(this TitleBarDisplayMode mode) =>
        mode == TitleBarDisplayMode.Default ? TitleBarDisplayMode.System : mode;
}
