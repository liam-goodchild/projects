using System.Drawing;
using System.Windows.Forms;
using Reticle.App.Services;
using Reticle.Core.Annotations;
using Reticle.Core.Capture;
using Reticle.Core.Config;

namespace Reticle.App.Overlay;

public enum OverlayMode
{
    Screenshot = 0,
    Video = 1,
}

public enum OverlayOutcome
{
    None = 0,
    Cancelled = 1,
    CopiedScreenshot = 2,
    SavedScreenshot = 3,
    PrintedScreenshot = 4,
    StartVideoRecording = 5,
}

public enum SelectionInteractionKind
{
    None = 0,
    Creating = 1,
    Moving = 2,
    Resizing = 3,
    Annotating = 4,
}

public sealed record CaptureOverlayResult(
    OverlayOutcome Outcome,
    OverlayMode Mode,
    Rectangle? SelectedRegion,
    bool IsFullscreen,
    string? SavedFilePath = null);

public sealed class CaptureOverlayState
{
    public const int MinSelectionSize = 4;

    private readonly ReticleSettings _settings;
    private Point _gestureStartPoint;
    private Rectangle _gestureInitialSelection;

    public CaptureOverlayState(
        Rectangle virtualBounds,
        ReticleSettings settings,
        OverlayMode initialMode = OverlayMode.Screenshot)
    {
        if (virtualBounds.Width <= 0 || virtualBounds.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(virtualBounds));
        }

        ArgumentNullException.ThrowIfNull(settings);

        VirtualBounds = virtualBounds;
        _settings = settings;
        Mode = initialMode;
        Annotations = new AnnotationSession(Color.FromArgb(settings.LastAnnotationColorArgb));

        if (settings.KeepSelection)
        {
            Selection = VirtualScreenGeometry.RestoreSavedSelection(
                settings.LastSelection,
                virtualBounds,
                MinSelectionSize);
        }
    }

    public Rectangle VirtualBounds { get; }

    public OverlayMode Mode { get; private set; }

    public Rectangle? Selection { get; private set; }

    public bool HasSelection => Selection is { Width: > 0, Height: > 0 };

    public AnnotationSession Annotations { get; }

    public SelectionInteractionKind Interaction { get; private set; }

    public SelectionHandle ActiveHandle { get; private set; }

    public SelectionHandle HoverHandle { get; private set; }

    public Point? ActiveTextPosition { get; private set; }

    public OverlayOutcome Outcome { get; private set; }

    public string? SavedFilePath { get; private set; }

    public bool IsInteractingWithSelection =>
        Interaction is SelectionInteractionKind.Creating
            or SelectionInteractionKind.Moving
            or SelectionInteractionKind.Resizing;

    public bool ShowFrozenDesktop => Mode == OverlayMode.Screenshot;

    public bool ShowAnnotationToolbar =>
        Mode == OverlayMode.Screenshot && HasSelection && !IsInteractingWithSelection;

    public bool ShowScreenshotActionToolbar =>
        Mode == OverlayMode.Screenshot && HasSelection && !IsInteractingWithSelection;

    public bool ShowVideoActionToolbar =>
        Mode == OverlayMode.Video && !IsInteractingWithSelection;

    public string DimensionBadgeText =>
        HasSelection ? $"{Selection!.Value.Width} \u00D7 {Selection.Value.Height}" : string.Empty;

    public void SetMode(OverlayMode mode)
    {
        if (Mode == mode)
        {
            return;
        }

        ActiveTextPosition = null;
        if (Annotations.IsDrawing)
        {
            Annotations.CancelPointerStroke();
        }

        if (Interaction == SelectionInteractionKind.Annotating)
        {
            Interaction = SelectionInteractionKind.None;
        }

        Mode = mode;
    }

    public void SelectTool(AnnotationTool tool)
    {
        ActiveTextPosition = null;
        Annotations.CancelPointerStroke();
        Annotations.ActiveTool = Annotations.ActiveTool == tool ? AnnotationTool.None : tool;
    }

    public void SetAnnotationColor(Color color)
    {
        Color opaque = Color.FromArgb(255, color.R, color.G, color.B);
        Annotations.ActiveColor = opaque;
        _settings.LastAnnotationColorArgb = opaque.ToArgb();
    }

    public void HandleMouseWheel(int wheelDelta)
    {
        if (Mode == OverlayMode.Screenshot)
        {
            Annotations.AdjustSizeFromMouseWheel(wheelDelta);
        }
    }

    public void SetSelection(Rectangle physicalSelection)
    {
        Rectangle clamped = VirtualScreenGeometry.ClampSelection(
            physicalSelection,
            VirtualBounds,
            MinSelectionSize);
        Selection = clamped;
        PersistSelectionIfConfigured(clamped);
    }

    public void SelectFullscreen()
    {
        Selection = VirtualBounds;
        PersistSelectionIfConfigured(VirtualBounds);
    }

    public void BeginInlineText(Point physicalPoint)
    {
        if (!HasSelection || Mode != OverlayMode.Screenshot)
        {
            return;
        }

        ActiveTextPosition = ClampPointToSelection(physicalPoint);
    }

    public bool CommitInlineText(string? text)
    {
        if (!ActiveTextPosition.HasValue)
        {
            return false;
        }

        Point target = ActiveTextPosition.Value;
        ActiveTextPosition = null;
        return Annotations.CommitText(target, text);
    }

    public void CancelInlineText()
    {
        ActiveTextPosition = null;
    }

    public void PointerDown(Point physicalPoint)
    {
        HoverHandle = HasSelection
            ? VirtualScreenGeometry.HitTest(Selection!.Value, physicalPoint)
            : SelectionHandle.None;

        if (Mode == OverlayMode.Screenshot
            && HasSelection
            && Annotations.ActiveTool != AnnotationTool.None)
        {
            Rectangle activeSelection = Selection!.Value;
            if (activeSelection.Contains(physicalPoint))
            {
                if (Annotations.ActiveTool == AnnotationTool.Text)
                {
                    BeginInlineText(physicalPoint);
                    return;
                }

                Interaction = SelectionInteractionKind.Annotating;
                Annotations.BeginPointerStroke(ClampPointToSelection(physicalPoint));
                return;
            }

            SelectionHandle edgeHandle = VirtualScreenGeometry.HitTest(activeSelection, physicalPoint);
            if (edgeHandle is not SelectionHandle.None and not SelectionHandle.Move)
            {
                Interaction = SelectionInteractionKind.Resizing;
                ActiveHandle = edgeHandle;
                _gestureStartPoint = physicalPoint;
                _gestureInitialSelection = activeSelection;
            }

            return;
        }

        if (HasSelection)
        {
            Rectangle currentSelection = Selection!.Value;
            SelectionHandle hit = VirtualScreenGeometry.HitTest(currentSelection, physicalPoint);
            if (hit == SelectionHandle.Move)
            {
                Interaction = SelectionInteractionKind.Moving;
                ActiveHandle = SelectionHandle.Move;
                _gestureStartPoint = physicalPoint;
                _gestureInitialSelection = currentSelection;
                return;
            }

            if (hit != SelectionHandle.None)
            {
                Interaction = SelectionInteractionKind.Resizing;
                ActiveHandle = hit;
                _gestureStartPoint = physicalPoint;
                _gestureInitialSelection = currentSelection;
                return;
            }
        }

        Interaction = SelectionInteractionKind.Creating;
        ActiveHandle = SelectionHandle.None;
        _gestureStartPoint = physicalPoint;
        Selection = VirtualScreenGeometry.CreateDragSelection(physicalPoint, physicalPoint, VirtualBounds);
    }

    public void PointerMove(Point physicalPoint)
    {
        switch (Interaction)
        {
            case SelectionInteractionKind.Creating:
                Selection = VirtualScreenGeometry.CreateDragSelection(
                    _gestureStartPoint,
                    physicalPoint,
                    VirtualBounds);
                break;

            case SelectionInteractionKind.Moving:
                Selection = VirtualScreenGeometry.MoveSelection(
                    _gestureInitialSelection,
                    _gestureStartPoint,
                    physicalPoint,
                    VirtualBounds);
                break;

            case SelectionInteractionKind.Resizing:
                Selection = VirtualScreenGeometry.ResizeSelection(
                    _gestureInitialSelection,
                    ActiveHandle,
                    _gestureStartPoint,
                    physicalPoint,
                    VirtualBounds,
                    MinSelectionSize);
                break;

            case SelectionInteractionKind.Annotating:
                Annotations.UpdatePointerStroke(ClampPointToSelection(physicalPoint));
                break;
        }

        HoverHandle = HasSelection
            ? VirtualScreenGeometry.HitTest(Selection!.Value, physicalPoint)
            : SelectionHandle.None;
    }

    public void PointerUp(Point physicalPoint)
    {
        switch (Interaction)
        {
            case SelectionInteractionKind.Creating:
                Rectangle dragged = VirtualScreenGeometry.CreateDragSelection(
                    _gestureStartPoint,
                    physicalPoint,
                    VirtualBounds);
                if (dragged.Width < MinSelectionSize || dragged.Height < MinSelectionSize)
                {
                    Selection = null;
                }
                else
                {
                    Selection = dragged;
                    PersistSelectionIfConfigured(dragged);
                }

                break;

            case SelectionInteractionKind.Moving:
                Rectangle moved = VirtualScreenGeometry.MoveSelection(
                    _gestureInitialSelection,
                    _gestureStartPoint,
                    physicalPoint,
                    VirtualBounds);
                Selection = moved;
                PersistSelectionIfConfigured(moved);
                break;

            case SelectionInteractionKind.Resizing:
                Rectangle resized = VirtualScreenGeometry.ResizeSelection(
                    _gestureInitialSelection,
                    ActiveHandle,
                    _gestureStartPoint,
                    physicalPoint,
                    VirtualBounds,
                    MinSelectionSize);
                Selection = resized;
                PersistSelectionIfConfigured(resized);
                break;

            case SelectionInteractionKind.Annotating:
                Annotations.CompletePointerStroke(ClampPointToSelection(physicalPoint));
                break;
        }

        Interaction = SelectionInteractionKind.None;
        ActiveHandle = SelectionHandle.None;
        HoverHandle = HasSelection
            ? VirtualScreenGeometry.HitTest(Selection!.Value, physicalPoint)
            : SelectionHandle.None;
    }

    public void HandleRightClick()
    {
        if (Interaction == SelectionInteractionKind.Annotating || Annotations.IsDrawing)
        {
            Annotations.CancelPointerStroke();
            Interaction = SelectionInteractionKind.None;
            return;
        }

        if (ActiveTextPosition.HasValue)
        {
            ActiveTextPosition = null;
            return;
        }

        Outcome = OverlayOutcome.Cancelled;
    }

    public bool CopyScreenshot(Bitmap frozenVirtualDesktop, ScreenshotActionService actionService)
    {
        ArgumentNullException.ThrowIfNull(frozenVirtualDesktop);
        ArgumentNullException.ThrowIfNull(actionService);

        if (Mode != OverlayMode.Screenshot || !HasSelection)
        {
            return false;
        }

        actionService.CopyAnnotatedSelection(
            frozenVirtualDesktop,
            VirtualBounds,
            Selection!.Value,
            Annotations.Items);
        Outcome = OverlayOutcome.CopiedScreenshot;
        return true;
    }

    public bool SaveScreenshot(Bitmap frozenVirtualDesktop, ScreenshotActionService actionService)
    {
        ArgumentNullException.ThrowIfNull(frozenVirtualDesktop);
        ArgumentNullException.ThrowIfNull(actionService);

        if (Mode != OverlayMode.Screenshot || !HasSelection)
        {
            return false;
        }

        using Bitmap composited = AnnotationRenderer.RenderCroppedSelection(
            frozenVirtualDesktop,
            VirtualBounds,
            Selection!.Value,
            Annotations.Items);

        ScreenshotSaveResult saveResult = actionService.SaveWithDialog(composited, _settings);
        if (!saveResult.Saved)
        {
            return false;
        }

        SavedFilePath = saveResult.SavedFilePath;
        Outcome = OverlayOutcome.SavedScreenshot;
        return true;
    }

    public bool PrintScreenshot(Bitmap frozenVirtualDesktop, ScreenshotActionService actionService)
    {
        ArgumentNullException.ThrowIfNull(frozenVirtualDesktop);
        ArgumentNullException.ThrowIfNull(actionService);

        if (Mode != OverlayMode.Screenshot || !HasSelection)
        {
            return false;
        }

        using Bitmap composited = AnnotationRenderer.RenderCroppedSelection(
            frozenVirtualDesktop,
            VirtualBounds,
            Selection!.Value,
            Annotations.Items);

        if (!actionService.Print(composited))
        {
            return false;
        }

        Outcome = OverlayOutcome.PrintedScreenshot;
        return true;
    }

    public bool ConfirmVideoSelection()
    {
        if (Mode != OverlayMode.Video || !HasSelection)
        {
            return false;
        }

        Rectangle clamped = VirtualScreenGeometry.ClampSelection(
            Selection!.Value,
            VirtualBounds,
            MinSelectionSize);
        Selection = clamped;
        PersistSelectionIfConfigured(clamped);
        Outcome = OverlayOutcome.StartVideoRecording;
        return true;
    }

    public bool ConfirmVideoFullscreen()
    {
        SetMode(OverlayMode.Video);
        SelectFullscreen();
        Outcome = OverlayOutcome.StartVideoRecording;
        return true;
    }

    public void Cancel()
    {
        ActiveTextPosition = null;
        Annotations.CancelPointerStroke();
        Interaction = SelectionInteractionKind.None;
        Outcome = OverlayOutcome.Cancelled;
    }

    public bool HandleKeyDown(
        Keys keyCode,
        bool control,
        bool shift,
        bool alt,
        Bitmap frozenVirtualDesktop,
        ScreenshotActionService actionService)
    {
        ArgumentNullException.ThrowIfNull(frozenVirtualDesktop);
        ArgumentNullException.ThrowIfNull(actionService);

        if (alt)
        {
            return false;
        }

        if (!control && !shift && keyCode == Keys.Escape)
        {
            if (ActiveTextPosition.HasValue)
            {
                ActiveTextPosition = null;
                return true;
            }

            if (Interaction == SelectionInteractionKind.Annotating || Annotations.IsDrawing)
            {
                Annotations.CancelPointerStroke();
                Interaction = SelectionInteractionKind.None;
                return true;
            }

            Cancel();
            return true;
        }

        if (!control && !shift && keyCode == Keys.Return && Mode == OverlayMode.Video && HasSelection)
        {
            return ConfirmVideoSelection();
        }

        if (control && !shift)
        {
            switch (keyCode)
            {
                case Keys.A:
                    SelectFullscreen();
                    return true;

                case Keys.Z:
                    if (Mode == OverlayMode.Screenshot)
                    {
                        Annotations.Undo();
                        return true;
                    }

                    return false;

                case Keys.C:
                    if (Mode == OverlayMode.Screenshot && HasSelection)
                    {
                        CopyScreenshot(frozenVirtualDesktop, actionService);
                        return true;
                    }

                    return false;

                case Keys.S:
                    if (Mode == OverlayMode.Screenshot && HasSelection)
                    {
                        SaveScreenshot(frozenVirtualDesktop, actionService);
                        return true;
                    }

                    return false;

                case Keys.P:
                    if (Mode == OverlayMode.Screenshot && HasSelection)
                    {
                        PrintScreenshot(frozenVirtualDesktop, actionService);
                        return true;
                    }

                    return false;
            }
        }

        return false;
    }

    public CaptureOverlayResult BuildResult()
    {
        bool isFullscreen = Selection.HasValue && Selection.Value == VirtualBounds;
        return new CaptureOverlayResult(Outcome, Mode, Selection, isFullscreen, SavedFilePath);
    }

    private Point ClampPointToSelection(Point point)
    {
        if (!HasSelection)
        {
            return point;
        }

        Rectangle bounds = Selection!.Value;
        int x = Math.Clamp(point.X, bounds.Left, Math.Max(bounds.Left, bounds.Right - 1));
        int y = Math.Clamp(point.Y, bounds.Top, Math.Max(bounds.Top, bounds.Bottom - 1));
        return new Point(x, y);
    }

    private void PersistSelectionIfConfigured(Rectangle selection)
    {
        if (_settings.KeepSelection)
        {
            _settings.LastSelection = VirtualScreenGeometry.ToSavedSelection(selection);
        }
    }
}
