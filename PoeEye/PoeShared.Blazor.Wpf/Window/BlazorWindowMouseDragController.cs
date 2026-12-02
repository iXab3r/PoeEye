using PoeShared.Windowing.Wpf;
using PoeShared.Logging;
using INativeWindow = PoeShared.Windowing.INativeWindow;
using System.Drawing;
using System.Reactive.Disposables;
using System.Windows.Forms;
using PoeShared.Scaffolding;

namespace PoeShared.Blazor.Wpf;

/// <summary>
/// Implements the default window drag behavior for a <see cref="INativeWindow"/>, enabling the window
/// to be repositioned via mouse dragging
/// </summary>
public class BlazorWindowMouseDragController : BlazorWindowMouseDragControllerBase
{
    public BlazorWindowMouseDragController(
        INativeWindow blazorWindow,
        System.Windows.UIElement contentControl) : base(blazorWindow, contentControl)
    {
        DragSize = SystemInformation.DragSize;
        DragLog.Debug($"Window dragging has been started: {new { StartPoint, WindowInitialPosition, DragSize }}");
        Disposable.Create(() =>
        {
            DragLog.Debug($"Window dragging has stopped: {new
            {
                StartPoint,
                EndPoint = CursorPosition,
                WindowInitialPosition,
                WindowInitialSize,
                WindowPosition = new Point(blazorWindow.Left, blazorWindow.Top),
                WindowSize = new Point(blazorWindow.Width, blazorWindow.Height),
                DragSize
            }}");
        }).AddTo(Anchors);
    }

    protected override Cursor GetOverrideCursor()
    {
        return Cursors.SizeAll;
    }

    protected override void HandleMove(int deltaX, int deltaY)
    {
        BlazorWindow.SetWindowPos(new Point(WindowInitialPosition.X + deltaX, WindowInitialPosition.Y + deltaY).ToWindowPoint());
    }
}