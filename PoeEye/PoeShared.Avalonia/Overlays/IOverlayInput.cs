using Avalonia.Controls;

namespace PoeShared.Overlays;

public interface IOverlayInput
{
    /// <summary>Enable pointer interaction for editing, or pass clicks to windows underneath.</summary>
    void SetEditing(Window window, bool editing);
}
