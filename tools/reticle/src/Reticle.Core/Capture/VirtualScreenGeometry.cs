using System.Drawing;
using System.Runtime.InteropServices;
using Reticle.Core.Config;

namespace Reticle.Core.Capture;

public enum SelectionHandle
{
    None = 0,
    TopLeft,
    Top,
    TopRight,
    Right,
    BottomRight,
    Bottom,
    BottomLeft,
    Left,
    Move,
}

public sealed record DockedToolbarLayout(
    Rectangle AnnotationToolbarBounds,
    Rectangle ActionToolbarBounds);

public static class VirtualScreenGeometry
{
    private const int SmCxScreen = 0;
    private const int SmCyScreen = 1;
    private const int SmXVirtualScreen = 76;
    private const int SmYVirtualScreen = 77;
    private const int SmCxVirtualScreen = 78;
    private const int SmCyVirtualScreen = 79;

    private static readonly SelectionHandle[] OrderedResizeHandles =
    [
        SelectionHandle.TopLeft,
        SelectionHandle.TopRight,
        SelectionHandle.BottomRight,
        SelectionHandle.BottomLeft,
        SelectionHandle.Top,
        SelectionHandle.Right,
        SelectionHandle.Bottom,
        SelectionHandle.Left,
    ];

    public static Rectangle GetVirtualScreenBounds()
    {
        int left = GetSystemMetrics(SmXVirtualScreen);
        int top = GetSystemMetrics(SmYVirtualScreen);
        int width = GetSystemMetrics(SmCxVirtualScreen);
        int height = GetSystemMetrics(SmCyVirtualScreen);

        if (width <= 0 || height <= 0)
        {
            left = 0;
            top = 0;
            width = Math.Max(1, GetSystemMetrics(SmCxScreen));
            height = Math.Max(1, GetSystemMetrics(SmCyScreen));
        }

        return new Rectangle(left, top, width, height);
    }

    public static Rectangle CreateDragSelection(Point anchor, Point current, Rectangle virtualBounds)
    {
        ValidateVirtualBounds(virtualBounds);

        int ax = Math.Clamp(anchor.X, virtualBounds.Left, virtualBounds.Right);
        int ay = Math.Clamp(anchor.Y, virtualBounds.Top, virtualBounds.Bottom);
        int cx = Math.Clamp(current.X, virtualBounds.Left, virtualBounds.Right);
        int cy = Math.Clamp(current.Y, virtualBounds.Top, virtualBounds.Bottom);

        int left = Math.Min(ax, cx);
        int top = Math.Min(ay, cy);
        int right = Math.Max(ax, cx);
        int bottom = Math.Max(ay, cy);

        return new Rectangle(left, top, right - left, bottom - top);
    }

    public static Rectangle ClampSelection(Rectangle selection, Rectangle virtualBounds, int minSize = 1)
    {
        ValidateVirtualBounds(virtualBounds);

        int effectiveMinWidth = Math.Clamp(minSize, 1, virtualBounds.Width);
        int effectiveMinHeight = Math.Clamp(minSize, 1, virtualBounds.Height);

        int width = Math.Clamp(selection.Width, effectiveMinWidth, virtualBounds.Width);
        int height = Math.Clamp(selection.Height, effectiveMinHeight, virtualBounds.Height);

        int left = Math.Clamp(selection.Left, virtualBounds.Left, virtualBounds.Right - width);
        int top = Math.Clamp(selection.Top, virtualBounds.Top, virtualBounds.Bottom - height);

        return new Rectangle(left, top, width, height);
    }

    public static Rectangle? RestoreSavedSelection(
        SavedSelectionBounds? savedSelection,
        Rectangle virtualBounds,
        int minSize = 1)
    {
        if (savedSelection is null || savedSelection.Width <= 0 || savedSelection.Height <= 0)
        {
            return null;
        }

        Rectangle raw = new(
            savedSelection.X,
            savedSelection.Y,
            savedSelection.Width,
            savedSelection.Height);

        return ClampSelection(raw, virtualBounds, minSize);
    }

    public static SavedSelectionBounds ToSavedSelection(Rectangle selection)
    {
        return new SavedSelectionBounds(selection.X, selection.Y, selection.Width, selection.Height);
    }

    public static Rectangle MoveSelection(Rectangle initialSelection, Point delta, Rectangle virtualBounds)
    {
        ValidateVirtualBounds(virtualBounds);

        Rectangle clampedInitial = ClampSelection(initialSelection, virtualBounds);
        int targetLeft = Math.Clamp(
            clampedInitial.Left + delta.X,
            virtualBounds.Left,
            virtualBounds.Right - clampedInitial.Width);
        int targetTop = Math.Clamp(
            clampedInitial.Top + delta.Y,
            virtualBounds.Top,
            virtualBounds.Bottom - clampedInitial.Height);

        return new Rectangle(targetLeft, targetTop, clampedInitial.Width, clampedInitial.Height);
    }

    public static Rectangle MoveSelection(
        Rectangle initialSelection,
        Point dragStart,
        Point currentPoint,
        Rectangle virtualBounds)
    {
        return MoveSelection(
            initialSelection,
            new Point(currentPoint.X - dragStart.X, currentPoint.Y - dragStart.Y),
            virtualBounds);
    }

    public static Rectangle GetHandleBounds(Rectangle selection, SelectionHandle handle, int handleSize = 8)
    {
        int size = Math.Max(2, handleSize);
        int half = size / 2;
        Point center = GetHandleCenter(selection, handle);
        return new Rectangle(center.X - half, center.Y - half, size, size);
    }

    public static IReadOnlyList<(SelectionHandle Handle, Rectangle Bounds)> GetResizeHandles(
        Rectangle selection,
        int handleSize = 8)
    {
        List<(SelectionHandle Handle, Rectangle Bounds)> handles = new(OrderedResizeHandles.Length);
        foreach (SelectionHandle handle in OrderedResizeHandles)
        {
            handles.Add((handle, GetHandleBounds(selection, handle, handleSize)));
        }

        return handles;
    }

    public static SelectionHandle HitTest(Rectangle selection, Point point, int handleHitRadius = 6)
    {
        if (selection.Width <= 0 || selection.Height <= 0)
        {
            return SelectionHandle.None;
        }

        int radius = Math.Max(1, handleHitRadius);
        foreach (SelectionHandle handle in OrderedResizeHandles)
        {
            Point center = GetHandleCenter(selection, handle);
            if (Math.Abs(point.X - center.X) <= radius && Math.Abs(point.Y - center.Y) <= radius)
            {
                return handle;
            }
        }

        return selection.Contains(point) ? SelectionHandle.Move : SelectionHandle.None;
    }

    public static Rectangle ResizeSelection(
        Rectangle initialSelection,
        SelectionHandle handle,
        Point delta,
        Rectangle virtualBounds,
        int minSize = 1)
    {
        ValidateVirtualBounds(virtualBounds);

        if (handle == SelectionHandle.None)
        {
            return ClampSelection(initialSelection, virtualBounds, minSize);
        }

        if (handle == SelectionHandle.Move)
        {
            return MoveSelection(initialSelection, delta, virtualBounds);
        }

        Rectangle current = ClampSelection(initialSelection, virtualBounds, minSize);
        int minWidth = Math.Clamp(minSize, 1, virtualBounds.Width);
        int minHeight = Math.Clamp(minSize, 1, virtualBounds.Height);

        int left = current.Left;
        int right = current.Right;
        int top = current.Top;
        int bottom = current.Bottom;

        if (handle is SelectionHandle.TopLeft or SelectionHandle.Left or SelectionHandle.BottomLeft)
        {
            left = Math.Clamp(current.Left + delta.X, virtualBounds.Left, right - minWidth);
        }
        else if (handle is SelectionHandle.TopRight or SelectionHandle.Right or SelectionHandle.BottomRight)
        {
            right = Math.Clamp(current.Right + delta.X, left + minWidth, virtualBounds.Right);
        }

        if (handle is SelectionHandle.TopLeft or SelectionHandle.Top or SelectionHandle.TopRight)
        {
            top = Math.Clamp(current.Top + delta.Y, virtualBounds.Top, bottom - minHeight);
        }
        else if (handle is SelectionHandle.BottomLeft or SelectionHandle.Bottom or SelectionHandle.BottomRight)
        {
            bottom = Math.Clamp(current.Bottom + delta.Y, top + minHeight, virtualBounds.Bottom);
        }

        return new Rectangle(left, top, right - left, bottom - top);
    }

    public static Rectangle ResizeSelection(
        Rectangle initialSelection,
        SelectionHandle handle,
        Point dragStart,
        Point currentPoint,
        Rectangle virtualBounds,
        int minSize = 1)
    {
        return ResizeSelection(
            initialSelection,
            handle,
            new Point(currentPoint.X - dragStart.X, currentPoint.Y - dragStart.Y),
            virtualBounds,
            minSize);
    }

    public static Rectangle ToVirtualBitmapCropRectangle(Rectangle physicalSelection, Rectangle virtualBounds)
    {
        ValidateVirtualBounds(virtualBounds);
        Rectangle clamped = ClampSelection(physicalSelection, virtualBounds);
        return new Rectangle(
            clamped.Left - virtualBounds.Left,
            clamped.Top - virtualBounds.Top,
            clamped.Width,
            clamped.Height);
    }

    public static Point ComputeCursorDrawLocation(
        Point cursorScreenPosition,
        Point cursorHotspot,
        Rectangle capturedPhysicalRegion)
    {
        return new Point(
            cursorScreenPosition.X - cursorHotspot.X - capturedPhysicalRegion.Left,
            cursorScreenPosition.Y - cursorHotspot.Y - capturedPhysicalRegion.Top);
    }

    public static DockedToolbarLayout ComputeToolbarLayout(
        Rectangle selection,
        Size annotationToolbarSize,
        Size actionToolbarSize,
        Rectangle virtualBounds,
        int margin = 6,
        int edgePadding = 4)
    {
        ValidateVirtualBounds(virtualBounds);

        int safeMargin = Math.Max(0, margin);
        int safePadding = Math.Max(0, edgePadding);

        int minActionX = virtualBounds.Left + safePadding;
        int maxActionX = Math.Max(minActionX, virtualBounds.Right - safePadding - actionToolbarSize.Width);
        int minActionY = virtualBounds.Top + safePadding;
        int maxActionY = Math.Max(minActionY, virtualBounds.Bottom - safePadding - actionToolbarSize.Height);

        int actionX = Math.Clamp(selection.Right - actionToolbarSize.Width, minActionX, maxActionX);
        int actionY;
        if (selection.Bottom + safeMargin + actionToolbarSize.Height <= virtualBounds.Bottom - safePadding)
        {
            actionY = selection.Bottom + safeMargin;
        }
        else if (selection.Top - safeMargin - actionToolbarSize.Height >= virtualBounds.Top + safePadding)
        {
            actionY = selection.Top - safeMargin - actionToolbarSize.Height;
        }
        else
        {
            actionX = Math.Clamp(selection.Right - safeMargin - actionToolbarSize.Width, minActionX, maxActionX);
            actionY = Math.Clamp(selection.Bottom - safeMargin - actionToolbarSize.Height, minActionY, maxActionY);
        }

        Rectangle actionBounds = new(actionX, actionY, actionToolbarSize.Width, actionToolbarSize.Height);

        int minAnnotX = virtualBounds.Left + safePadding;
        int maxAnnotX = Math.Max(minAnnotX, virtualBounds.Right - safePadding - annotationToolbarSize.Width);
        int minAnnotY = virtualBounds.Top + safePadding;
        int maxAnnotY = Math.Max(minAnnotY, virtualBounds.Bottom - safePadding - annotationToolbarSize.Height);

        int annotX;
        int annotY = Math.Clamp(selection.Bottom - annotationToolbarSize.Height, minAnnotY, maxAnnotY);
        if (selection.Right + safeMargin + annotationToolbarSize.Width <= virtualBounds.Right - safePadding)
        {
            annotX = selection.Right + safeMargin;
        }
        else if (selection.Left - safeMargin - annotationToolbarSize.Width >= virtualBounds.Left + safePadding)
        {
            annotX = selection.Left - safeMargin - annotationToolbarSize.Width;
        }
        else
        {
            annotX = Math.Clamp(selection.Right - safeMargin - annotationToolbarSize.Width, minAnnotX, maxAnnotX);
            annotY = Math.Clamp(selection.Bottom - safeMargin - annotationToolbarSize.Height, minAnnotY, maxAnnotY);
        }

        Rectangle annotationBounds = new(annotX, annotY, annotationToolbarSize.Width, annotationToolbarSize.Height);

        if (annotationBounds.IntersectsWith(actionBounds))
        {
            int shiftedAboveY = actionBounds.Top - safeMargin - annotationToolbarSize.Height;
            if (shiftedAboveY >= minAnnotY)
            {
                annotationBounds = new Rectangle(
                    annotationBounds.X,
                    shiftedAboveY,
                    annotationToolbarSize.Width,
                    annotationToolbarSize.Height);
            }
            else
            {
                int shiftedActionX = Math.Clamp(
                    annotationBounds.Left - safeMargin - actionToolbarSize.Width,
                    minActionX,
                    maxActionX);
                actionBounds = new Rectangle(
                    shiftedActionX,
                    actionBounds.Y,
                    actionToolbarSize.Width,
                    actionToolbarSize.Height);
            }
        }

        return new DockedToolbarLayout(annotationBounds, actionBounds);
    }

    public static Rectangle ComputeDimensionBadgeBounds(
        Rectangle selection,
        Size badgeSize,
        Rectangle virtualBounds,
        int margin = 6,
        int edgePadding = 4)
    {
        ValidateVirtualBounds(virtualBounds);

        int safeMargin = Math.Max(0, margin);
        int safePadding = Math.Max(0, edgePadding);

        int minX = virtualBounds.Left + safePadding;
        int maxX = Math.Max(minX, virtualBounds.Right - safePadding - badgeSize.Width);
        int minY = virtualBounds.Top + safePadding;
        int maxY = Math.Max(minY, virtualBounds.Bottom - safePadding - badgeSize.Height);

        int x = Math.Clamp(selection.Left, minX, maxX);
        int y;
        if (selection.Top - safeMargin - badgeSize.Height >= minY)
        {
            y = selection.Top - safeMargin - badgeSize.Height;
        }
        else
        {
            x = Math.Clamp(selection.Left + safeMargin, minX, maxX);
            y = Math.Clamp(selection.Top + safeMargin, minY, maxY);
        }

        return new Rectangle(x, y, badgeSize.Width, badgeSize.Height);
    }

    public static Rectangle ComputeTopPillBounds(Size pillSize, Rectangle virtualBounds, int topMargin = 16)
    {
        ValidateVirtualBounds(virtualBounds);

        int minX = virtualBounds.Left;
        int maxX = Math.Max(minX, virtualBounds.Right - pillSize.Width);
        int x = Math.Clamp(virtualBounds.Left + ((virtualBounds.Width - pillSize.Width) / 2), minX, maxX);
        int y = Math.Clamp(
            virtualBounds.Top + Math.Max(0, topMargin),
            virtualBounds.Top,
            Math.Max(virtualBounds.Top, virtualBounds.Bottom - pillSize.Height));

        return new Rectangle(x, y, pillSize.Width, pillSize.Height);
    }

    public static Rectangle ComputeOuterBorderBounds(Rectangle captureRegion, int borderThickness)
    {
        int thickness = Math.Max(1, borderThickness);
        return Rectangle.Inflate(captureRegion, thickness, thickness);
    }

    public static Rectangle ComputeFloatingBarBounds(
        Rectangle captureRegion,
        Size barSize,
        Rectangle virtualBounds,
        int margin = 10,
        int edgePadding = 6)
    {
        ValidateVirtualBounds(virtualBounds);

        int safeMargin = Math.Max(0, margin);
        int safePadding = Math.Max(0, edgePadding);

        int minX = virtualBounds.Left + safePadding;
        int maxX = Math.Max(minX, virtualBounds.Right - safePadding - barSize.Width);
        int minY = virtualBounds.Top + safePadding;
        int maxY = Math.Max(minY, virtualBounds.Bottom - safePadding - barSize.Height);

        int centeredX = Math.Clamp(
            captureRegion.Left + ((captureRegion.Width - barSize.Width) / 2),
            minX,
            maxX);

        if (captureRegion.Bottom + safeMargin + barSize.Height <= virtualBounds.Bottom - safePadding)
        {
            return new Rectangle(centeredX, captureRegion.Bottom + safeMargin, barSize.Width, barSize.Height);
        }

        if (captureRegion.Top - safeMargin - barSize.Height >= minY)
        {
            return new Rectangle(centeredX, captureRegion.Top - safeMargin - barSize.Height, barSize.Width, barSize.Height);
        }

        return new Rectangle(centeredX, minY, barSize.Width, barSize.Height);
    }

    private static Point GetHandleCenter(Rectangle selection, SelectionHandle handle)
    {
        int midX = selection.Left + (selection.Width / 2);
        int midY = selection.Top + (selection.Height / 2);

        return handle switch
        {
            SelectionHandle.TopLeft => new Point(selection.Left, selection.Top),
            SelectionHandle.Top => new Point(midX, selection.Top),
            SelectionHandle.TopRight => new Point(selection.Right, selection.Top),
            SelectionHandle.Right => new Point(selection.Right, midY),
            SelectionHandle.BottomRight => new Point(selection.Right, selection.Bottom),
            SelectionHandle.Bottom => new Point(midX, selection.Bottom),
            SelectionHandle.BottomLeft => new Point(selection.Left, selection.Bottom),
            SelectionHandle.Left => new Point(selection.Left, midY),
            _ => new Point(midX, midY),
        };
    }

    private static void ValidateVirtualBounds(Rectangle virtualBounds)
    {
        if (virtualBounds.Width <= 0 || virtualBounds.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(virtualBounds));
        }
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);
}
