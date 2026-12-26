using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using Reticle.Core.Capture;

namespace Reticle.Core.Annotations;

public static class AnnotationRenderer
{
    private const int DefaultHighlighterAlpha = 108;

    public static Bitmap RenderCopy(
        Bitmap sourceBitmap,
        IEnumerable<AnnotationItem> items,
        AnnotationItem? previewItem = null,
        Point originOffset = default)
    {
        ArgumentNullException.ThrowIfNull(sourceBitmap);
        ArgumentNullException.ThrowIfNull(items);

        Bitmap copy = sourceBitmap.Clone(
            new Rectangle(0, 0, sourceBitmap.Width, sourceBitmap.Height),
            PixelFormat.Format32bppRgb);

        try
        {
            RenderOnto(copy, items, previewItem, originOffset);
            return copy;
        }
        catch
        {
            copy.Dispose();
            throw;
        }
    }

    public static Bitmap RenderCroppedSelection(
        Bitmap virtualScreenBitmap,
        Rectangle virtualBounds,
        Rectangle physicalSelection,
        IEnumerable<AnnotationItem> items,
        AnnotationItem? previewItem = null,
        bool itemsInVirtualCoordinates = true)
    {
        ArgumentNullException.ThrowIfNull(virtualScreenBitmap);
        ArgumentNullException.ThrowIfNull(items);

        Rectangle clampedSelection = VirtualScreenGeometry.ClampSelection(physicalSelection, virtualBounds);
        Rectangle cropRect = VirtualScreenGeometry.ToVirtualBitmapCropRectangle(clampedSelection, virtualBounds);

        int safeLeft = Math.Clamp(cropRect.Left, 0, Math.Max(0, virtualScreenBitmap.Width - 1));
        int safeTop = Math.Clamp(cropRect.Top, 0, Math.Max(0, virtualScreenBitmap.Height - 1));
        int safeWidth = Math.Clamp(cropRect.Width, 1, virtualScreenBitmap.Width - safeLeft);
        int safeHeight = Math.Clamp(cropRect.Height, 1, virtualScreenBitmap.Height - safeTop);

        Bitmap cropped = virtualScreenBitmap.Clone(
            new Rectangle(safeLeft, safeTop, safeWidth, safeHeight),
            PixelFormat.Format32bppRgb);

        try
        {
            Point offset = itemsInVirtualCoordinates ? clampedSelection.Location : Point.Empty;
            RenderOnto(cropped, items, previewItem, offset);
            return cropped;
        }
        catch
        {
            cropped.Dispose();
            throw;
        }
    }

    public static void RenderOnto(
        Bitmap targetBitmap,
        IEnumerable<AnnotationItem> items,
        AnnotationItem? previewItem = null,
        Point originOffset = default)
    {
        ArgumentNullException.ThrowIfNull(targetBitmap);
        ArgumentNullException.ThrowIfNull(items);

        Point translation = new(-originOffset.X, -originOffset.Y);

        foreach (AnnotationItem item in items)
        {
            RenderSingleItem(targetBitmap, translation == Point.Empty ? item : item.Translate(translation));
        }

        if (previewItem is not null)
        {
            RenderSingleItem(
                targetBitmap,
                translation == Point.Empty ? previewItem : previewItem.Translate(translation));
        }
    }

    private static void RenderSingleItem(Bitmap targetBitmap, AnnotationItem item)
    {
        if (item is BlurPixelateAnnotation blur)
        {
            ApplyPixelate(targetBitmap, blur.Bounds, blur.BlockSize);
            return;
        }

        using Graphics graphics = Graphics.FromImage(targetBitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        switch (item)
        {
            case PenAnnotation pen:
                DrawFreehand(graphics, pen.Points, pen.Color, pen.StrokeWidth);
                break;

            case HighlighterAnnotation highlighter:
                Color markerColor = highlighter.Color.A < 255
                    ? highlighter.Color
                    : Color.FromArgb(
                        DefaultHighlighterAlpha,
                        highlighter.Color.R,
                        highlighter.Color.G,
                        highlighter.Color.B);
                DrawFreehand(graphics, highlighter.Points, markerColor, highlighter.StrokeWidth);
                break;

            case LineAnnotation line:
                DrawLine(graphics, line.Start, line.End, line.Color, line.StrokeWidth);
                break;

            case ArrowAnnotation arrow:
                DrawArrow(graphics, arrow.Start, arrow.End, arrow.Color, arrow.StrokeWidth);
                break;

            case RectangleAnnotation rectangle:
                DrawRectangle(graphics, rectangle.Bounds, rectangle.Color, rectangle.StrokeWidth);
                break;

            case TextAnnotation text:
                DrawText(graphics, text);
                break;
        }
    }

    private static void DrawFreehand(Graphics graphics, IReadOnlyList<Point> points, Color color, float strokeWidth)
    {
        if (points.Count == 0)
        {
            return;
        }

        float width = Math.Max(1f, strokeWidth);
        if (points.Count == 1 || AllPointsIdentical(points))
        {
            using SolidBrush dotBrush = new(color);
            Point center = points[0];
            graphics.FillEllipse(dotBrush, center.X - (width / 2f), center.Y - (width / 2f), width, width);
            return;
        }

        using GraphicsPath path = new();
        Point[] pointArray = points is Point[] existing ? existing : points.ToArray();
        path.AddLines(pointArray);

        using Pen pen = new(color, width)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round,
        };
        graphics.DrawPath(pen, path);
    }

    private static bool AllPointsIdentical(IReadOnlyList<Point> points)
    {
        Point first = points[0];
        for (int i = 1; i < points.Count; i++)
        {
            if (points[i] != first)
            {
                return false;
            }
        }

        return true;
    }

    private static void DrawLine(Graphics graphics, Point start, Point end, Color color, float strokeWidth)
    {
        float width = Math.Max(1f, strokeWidth);
        if (start == end)
        {
            using SolidBrush dotBrush = new(color);
            graphics.FillEllipse(dotBrush, start.X - (width / 2f), start.Y - (width / 2f), width, width);
            return;
        }

        using Pen pen = new(color, width)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
        };
        graphics.DrawLine(pen, start, end);
    }

    private static void DrawArrow(Graphics graphics, Point start, Point end, Color color, float strokeWidth)
    {
        float width = Math.Max(1f, strokeWidth);
        float dx = end.X - start.X;
        float dy = end.Y - start.Y;
        float distance = MathF.Sqrt((dx * dx) + (dy * dy));

        if (distance < 1f)
        {
            DrawLine(graphics, start, end, color, width);
            return;
        }

        float headLength = MathF.Min(distance, MathF.Max(12f, width * 3.5f));
        float headHalfWidth = MathF.Max(7f, width * 2.5f);

        float ux = dx / distance;
        float uy = dy / distance;
        float px = -uy;
        float py = ux;

        PointF shaftEnd = new(
            end.X - (ux * headLength * 0.65f),
            end.Y - (uy * headLength * 0.65f));

        if (distance > headLength * 0.75f)
        {
            using Pen shaftPen = new(color, width)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Flat,
            };
            graphics.DrawLine(shaftPen, start, shaftEnd);
        }

        float baseX = end.X - (ux * headLength);
        float baseY = end.Y - (uy * headLength);

        PointF[] headPolygon =
        [
            new PointF(end.X, end.Y),
            new PointF(baseX + (px * headHalfWidth), baseY + (py * headHalfWidth)),
            new PointF(baseX - (px * headHalfWidth), baseY - (py * headHalfWidth)),
        ];

        using SolidBrush headBrush = new(color);
        graphics.FillPolygon(headBrush, headPolygon);
    }

    private static void DrawRectangle(Graphics graphics, Rectangle bounds, Color color, float strokeWidth)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        using Pen pen = new(color, Math.Max(1f, strokeWidth))
        {
            LineJoin = LineJoin.Miter,
        };
        graphics.DrawRectangle(pen, bounds);
    }

    private static void DrawText(Graphics graphics, TextAnnotation textAnnotation)
    {
        if (string.IsNullOrWhiteSpace(textAnnotation.Text))
        {
            return;
        }

        float size = Math.Max(8f, textAnnotation.FontSizePixels);
        using Font font = CreateFontSafe(textAnnotation.FontFamily, size);
        using SolidBrush brush = new(textAnnotation.Color);
        graphics.DrawString(textAnnotation.Text, font, brush, textAnnotation.Position);
    }

    private static Font CreateFontSafe(string fontFamily, float sizePixels)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(fontFamily))
            {
                return new Font(fontFamily, sizePixels, FontStyle.Regular, GraphicsUnit.Pixel);
            }
        }
        catch
        {
        }

        return new Font(FontFamily.GenericSansSerif, sizePixels, FontStyle.Regular, GraphicsUnit.Pixel);
    }

    private static void ApplyPixelate(Bitmap targetBitmap, Rectangle requestedBounds, int requestedBlockSize)
    {
        Rectangle canvasBounds = new(0, 0, targetBitmap.Width, targetBitmap.Height);
        Rectangle region = Rectangle.Intersect(canvasBounds, requestedBounds);
        if (region.Width <= 0 || region.Height <= 0)
        {
            return;
        }

        BitmapData data = targetBitmap.LockBits(region, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            ApplyPixelateBuffer(data.Scan0, data.Stride, region.Width, region.Height, requestedBlockSize);
        }
        finally
        {
            targetBitmap.UnlockBits(data);
        }
    }

    public static void ApplyPixelateBuffer(
        IntPtr scan0,
        int dataStride,
        int width,
        int height,
        int requestedBlockSize)
    {
        if (width <= 0 || height <= 0)
        {
            return;
        }

        if (scan0 == IntPtr.Zero)
        {
            throw new ArgumentNullException(nameof(scan0));
        }

        int stride = checked(Math.Abs(dataStride));
        int minRowBytes = checked(width * 4);
        if (stride < minRowBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(dataStride));
        }

        int blockSize = Math.Max(2, requestedBlockSize);
        int byteCount = checked(stride * height);
        IntPtr basePtr = dataStride < 0
            ? scan0 + checked((nint)dataStride * (height - 1))
            : scan0;

        byte[] buffer = new byte[byteCount];
        Marshal.Copy(basePtr, buffer, 0, buffer.Length);

        for (int blockY = 0; blockY < height; blockY += blockSize)
        {
            int currentBlockHeight = Math.Min(blockSize, height - blockY);
            for (int blockX = 0; blockX < width; blockX += blockSize)
            {
                int currentBlockWidth = Math.Min(blockSize, width - blockX);
                long sumB = 0;
                long sumG = 0;
                long sumR = 0;
                long sumA = 0;
                int count = currentBlockWidth * currentBlockHeight;

                for (int y = blockY; y < blockY + currentBlockHeight; y++)
                {
                    int bufferRow = dataStride < 0 ? (height - 1 - y) : y;
                    int rowOffset = bufferRow * stride;
                    for (int x = blockX; x < blockX + currentBlockWidth; x++)
                    {
                        int idx = rowOffset + (x * 4);
                        sumB += buffer[idx];
                        sumG += buffer[idx + 1];
                        sumR += buffer[idx + 2];
                        sumA += buffer[idx + 3];
                    }
                }

                byte avgB = (byte)(sumB / count);
                byte avgG = (byte)(sumG / count);
                byte avgR = (byte)(sumR / count);
                byte avgA = (byte)(sumA / count);

                for (int y = blockY; y < blockY + currentBlockHeight; y++)
                {
                    int bufferRow = dataStride < 0 ? (height - 1 - y) : y;
                    int rowOffset = bufferRow * stride;
                    for (int x = blockX; x < blockX + currentBlockWidth; x++)
                    {
                        int idx = rowOffset + (x * 4);
                        buffer[idx] = avgB;
                        buffer[idx + 1] = avgG;
                        buffer[idx + 2] = avgR;
                        buffer[idx + 3] = avgA;
                    }
                }
            }
        }

        Marshal.Copy(buffer, 0, basePtr, buffer.Length);
    }
}
