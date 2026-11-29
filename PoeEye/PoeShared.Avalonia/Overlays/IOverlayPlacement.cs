namespace PoeShared.Overlays;

public interface IOverlayPlacement
{
    int OverlaySize { get; }
    int? OverlayX { get; set; }
    int? OverlayY { get; set; }
}
