using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace PoeShared.Overlays;

/// <summary>A topmost, pixel-sized overlay that can switch between click-through and drag editing.</summary>
public class DesktopOverlayWindow : Window
{
    private readonly IOverlayPlacement settings;
    private readonly IOverlayInput input;
    private bool moving;

    public DesktopOverlayWindow(IOverlayPlacement settings, IOverlayInput input)
    {
        this.settings = settings;
        this.input = input;
        WindowDecorations = WindowDecorations.None;
        CanResize = false;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        PointerPressed += (_, e) =>
        {
            if (moving && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                BeginMoveDrag(e);
        };
        ScalingChanged += (_, _) => SetPixelSize(RenderScaling);
    }

    public void UpdatePlacement(bool visible, bool editing)
    {
        if (moving && !editing) RememberPosition();
        bool interactionChanged = moving != editing;
        moving = editing;
        if (!visible)
        {
            if (IsVisible) Hide();
            return;
        }
        bool resized = Math.Abs(Width * RenderScaling - settings.OverlaySize) >= 0.5;
        if (resized && moving) RememberPosition();
        if (!IsVisible)
        {
            PlaceOnScreen();
            Show();
            input.SetEditing(this, moving);
        }
        else
        {
            if (resized) PlaceOnScreen();
            if (interactionChanged) input.SetEditing(this, moving);
        }
    }

    public void RememberPosition()
    {
        if (!moving || !IsVisible) return;
        settings.OverlayX = Position.X;
        settings.OverlayY = Position.Y;
    }

    // The legacy OverlayBounds stores device pixels, including on scaled monitors.
    private void SetPixelSize(double scaling) => Width = Height = settings.OverlaySize / scaling;

    private void PlaceOnScreen()
    {
        PixelPoint? saved = settings.OverlayX is int x && settings.OverlayY is int y ? new(x, y) : null;
        var screen = (saved.HasValue ? Screens.ScreenFromPoint(saved.Value) : null) ?? Screens.Primary;
        if (screen == null) return;
        var area = screen.WorkingArea;
        int side = settings.OverlaySize;
        SetPixelSize(screen.Scaling);
        Position = new PixelPoint(
            Math.Clamp(saved?.X ?? area.Right - side - 16, area.X, Math.Max(area.X, area.Right - side)),
            Math.Clamp(saved?.Y ?? area.Y + 16, area.Y, Math.Max(area.Y, area.Bottom - side)));
    }

    public void ResetPosition() { settings.OverlayX = settings.OverlayY = null; PlaceOnScreen(); }
}
