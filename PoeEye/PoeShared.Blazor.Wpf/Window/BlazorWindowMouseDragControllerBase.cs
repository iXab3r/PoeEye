using PoeShared.Windowing.Wpf;
using PoeShared.Logging;
using INativeWindow = PoeShared.Windowing.INativeWindow;
using System;
using System.Drawing;
using System.Diagnostics;
using System.Reactive.Disposables;
using System.Windows.Input;
using System.Windows.Threading;
using PoeShared.Scaffolding;
using PInvoke;
using Cursor = System.Windows.Forms.Cursor;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using UIElement = System.Windows.UIElement;

namespace PoeShared.Blazor.Wpf;

/// <summary>
/// Base class for implementing mouse-based window dragging behavior in a window which follows
/// the thread-safe windowing model (<see cref="INativeWindow"/>, including Blazor-hosted windows).
/// Manages mouse capture, drag threshold detection, and cursor changes during drag operations.
/// </summary>
public abstract class BlazorWindowMouseDragControllerBase : DisposableReactiveObject
{
    protected static readonly IFluentLog DragLog = typeof(BlazorWindowMouseDragControllerBase).PrepareLogger();
    private static readonly TimeSpan DragGapWarningThreshold = TimeSpan.FromMilliseconds(120);
    private static readonly TimeSpan DragPollingInterval = TimeSpan.FromMilliseconds(16);

    private bool changedCursor;
    private bool draggingStarted;
    private bool changedCursorBack;
    private Cursor originalCursor;
    private Point dragStartPoint;
    private Point lastCursorPosition;
    private bool hasLastCursorPosition;
    private DateTimeOffset lastMouseMoveAt = DateTimeOffset.MinValue;
    private long mouseMoveCount;
    private readonly DispatcherTimer dragTimer;

    public BlazorWindowMouseDragControllerBase(INativeWindow blazorWindow, UIElement contentControl)
    {
        BlazorWindow = blazorWindow;
        ContentControl = contentControl;

        StartPoint = GetCursorPosition();
        var initialWindowRect = blazorWindow.GetWindowRect().ToDrawingRectangle();
        WindowInitialPosition = initialWindowRect.Location;
        WindowInitialSize = initialWindowRect.Size;

        if (!ContentControl.CaptureMouse())
        {
            DragLog.Warn($"Failed to capture mouse inside window {blazorWindow}; cursor polling will drive the drag session");
        }

        originalCursor = Cursor.Current;
        ContentControl.MouseUp += ControlOnMouseUp;
        ContentControl.MouseMove += ControlOnMouseMove;

        dragTimer = new DispatcherTimer(DispatcherPriority.Input, ContentControl.Dispatcher)
        {
            Interval = DragPollingInterval
        };
        dragTimer.Tick += DragTimerOnTick;
        dragTimer.Start();

        HandleMouseMove();

        Disposable.Create(() =>
        {
            dragTimer.Stop();
            dragTimer.Tick -= DragTimerOnTick;
            ContentControl.MouseUp -= ControlOnMouseUp;
            ContentControl.MouseMove -= ControlOnMouseMove;

            if (changedCursorBack == false)
            {
                changedCursorBack = true;
                Cursor.Current = originalCursor;
            }

            try
            {
                ContentControl.ReleaseMouseCapture();
            }
            catch (Exception)
            {
                //not critical at this point
            }
        }).AddTo(Anchors);
    }

    /// <summary>
    /// Gets the associated window being dragged.
    /// </summary>
    public INativeWindow BlazorWindow { get; }

    /// <summary>
    /// Gets the content control where mouse interaction is captured.
    /// </summary>
    public UIElement ContentControl { get; }

    /// <summary>
    ///  Gets the dimensions in pixels, of the rectangle that a drag operation must
    ///  extend to be considered a drag. The rectangle is centered on a drag point.
    /// </summary>
    public Size DragSize { get; init; }

    /// <summary>
    /// Gets the original window position when the drag began.
    /// </summary>
    public Point WindowInitialPosition { get; }

    /// <summary>
    /// Gets the original window size when the drag began.
    /// </summary>
    public Size WindowInitialSize { get; }

    /// <summary>
    /// Gets the cursor position when the drag was initiated.
    /// </summary>
    public Point StartPoint { get; }

    /// <summary>
    /// Gets a value indicating whether the drag operation is still active.
    /// </summary>
    public bool IsDragging => !Anchors.IsDisposed && draggingStarted;

    /// <summary>
    /// Gets the current screen coordinates of the mouse cursor.
    /// </summary>
    public Point CursorPosition => GetCursorPosition();

    /// <summary>
    /// Called during a drag operation when the mouse is moved.
    /// Subclasses must implement logic for repositioning/resizing the window.
    /// </summary>
    /// <param name="cursorPosition">The current mouse cursor position.</param>
    protected virtual void HandleMove(Point cursorPosition)
    {
        var diffX = cursorPosition.X - dragStartPoint.X;
        var diffY = cursorPosition.Y - dragStartPoint.Y;
        HandleMove(diffX, diffY);
    }
    
    /// <summary>
    /// Called during a drag operation when the mouse is moved, delta takes into consideration start point, cursor position, etc
    /// </summary>
    protected abstract void HandleMove(int deltaX, int deltaY);

    /// <summary>
    /// Optionally overrides the cursor shown during dragging.
    /// </summary>
    /// <returns>A custom cursor to use during dragging, or <c>null</c> to use the default.</returns>
    protected virtual Cursor GetOverrideCursor()
    {
        return null;
    }

    private void HandleMouseMove()
    {
        if (Anchors.IsDisposed)
        {
            return;
        }

        var current = GetCursorPosition();
        var now = DateTimeOffset.UtcNow;
        var moveIndex = ++mouseMoveCount;

        if (!IsPrimaryButtonPressed())
        {
            if (draggingStarted)
            {
                DragLog.Warn(
                    $"Primary mouse button is no longer pressed while drag controller is still active. " +
                    $"Stopping drag defensively. MoveCount={moveIndex}, Cursor={current}, WindowRect={BlazorWindow.GetWindowRect()}, MouseCaptured={ContentControl.IsMouseCaptured}");
            }
            else
            {
                DragLog.Debug(
                    $"Primary mouse button was released before drag threshold was reached. Stopping drag session. " +
                    $"MoveCount={moveIndex}, Cursor={current}, WindowRect={BlazorWindow.GetWindowRect()}, MouseCaptured={ContentControl.IsMouseCaptured}");
            }

            Dispose();
            return;
        }

        if (hasLastCursorPosition && current == lastCursorPosition)
        {
            lastMouseMoveAt = now;
            return;
        }

        if (draggingStarted && lastMouseMoveAt != DateTimeOffset.MinValue)
        {
            var gap = now - lastMouseMoveAt;
            if (gap >= DragGapWarningThreshold)
            {
                var cursorDelta = hasLastCursorPosition
                    ? new Size(current.X - lastCursorPosition.X, current.Y - lastCursorPosition.Y)
                    : Size.Empty;
                DragLog.Warn(
                    $"Drag move dispatch gap detected: GapMs={gap.TotalMilliseconds:F0}, MoveCount={moveIndex}, Cursor={current}, CursorDelta={cursorDelta}, WindowRect={BlazorWindow.GetWindowRect()}, MouseCaptured={ContentControl.IsMouseCaptured}");
            }
        }

        lastMouseMoveAt = now;
        lastCursorPosition = current;
        hasLastCursorPosition = true;

        switch (draggingStarted)
        {
            case false when Math.Abs(current.X - StartPoint.X) < DragSize.Width && Math.Abs(current.Y - StartPoint.Y) < DragSize.Height:
                return;
            case false:
                draggingStarted = true;
                dragStartPoint = current;
                break;
        }

        if (changedCursor == false)
        {
            changedCursor = true;
            var overrideCursor = GetOverrideCursor();
            if (overrideCursor != null)
            {
                originalCursor = Cursor.Current;
                Cursor.Current = overrideCursor;
            }
            else
            {
                changedCursorBack = true;
            }
        }

        var sw = Stopwatch.StartNew();
        HandleMove(current);
        if (sw.Elapsed >= DragGapWarningThreshold)
        {
            DragLog.Warn(
                $"Drag move handling itself was slow: ElapsedMs={sw.Elapsed.TotalMilliseconds:F0}, MoveCount={moveIndex}, Cursor={current}, WindowRect={BlazorWindow.GetWindowRect()}");
        }
    }

    private void ControlOnMouseMove(object sender, MouseEventArgs e)
    {
        HandleMouseMove();
    }

    private void DragTimerOnTick(object sender, EventArgs e)
    {
        HandleMouseMove();
    }

    private void ControlOnMouseUp(object sender, MouseButtonEventArgs e)
    {
        DragLog.Debug(
            $"MouseUp observed by drag controller. Disposing drag session. Cursor={GetCursorPosition()}, WindowRect={BlazorWindow.GetWindowRect()}, MouseCaptured={ContentControl.IsMouseCaptured}");
        Dispose();
    }

    private static Point GetCursorPosition()
    {
        return System.Windows.Forms.Cursor.Position;
    }

    private static bool IsPrimaryButtonPressed()
    {
        // Cursor.Position is current, so the button state must also be current rather than
        // GetKeyState/Control.MouseButtons' last processed UI message under dispatcher load.
        var physicalButton = System.Windows.Forms.SystemInformation.MouseButtonsSwapped
            ? User32.VirtualKey.VK_RBUTTON
            : User32.VirtualKey.VK_LBUTTON;
        return (User32.GetAsyncKeyState((int)physicalButton) & 0x8000) != 0;
    }
}
