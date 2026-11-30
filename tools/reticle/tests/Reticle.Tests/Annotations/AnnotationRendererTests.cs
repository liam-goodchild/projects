using System.Drawing;
using Reticle.Core.Annotations;
using Xunit;

namespace Reticle.Tests.Annotations;

public sealed class AnnotationRendererTests
{
    [Fact]
    public void AnnotationSession_ScalesActiveToolSizesWithMouseWheelAndClampsBounds()
    {
        AnnotationSession session = new(Color.FromArgb(255, 220, 30, 30));

        session.ActiveTool = AnnotationTool.Pen;
        float initialStroke = session.StrokeWidth;
        session.AdjustSizeFromMouseWheel(120);
        Assert.True(session.StrokeWidth > initialStroke);
        session.AdjustSizeFromMouseWheel(-120 * 50);
        Assert.Equal(AnnotationSession.MinStrokeWidth, session.StrokeWidth);
        session.AdjustSizeFromMouseWheel(120 * 100);
        Assert.Equal(AnnotationSession.MaxStrokeWidth, session.StrokeWidth);

        session.ActiveTool = AnnotationTool.Text;
        float initialFont = session.FontSizePixels;
        session.AdjustSizeFromMouseWheel(240);
        Assert.True(session.FontSizePixels > initialFont);
        session.AdjustSizeFromMouseWheel(-120 * 100);
        Assert.Equal(AnnotationSession.MinFontSizePixels, session.FontSizePixels);

        session.ActiveTool = AnnotationTool.Highlighter;
        float initialHighlighter = session.HighlighterWidth;
        session.AdjustSizeFromMouseWheel(120);
        Assert.True(session.HighlighterWidth > initialHighlighter);

        session.ActiveTool = AnnotationTool.BlurPixelate;
        int initialBlock = session.BlurBlockSize;
        session.AdjustSizeFromMouseWheel(120);
        Assert.True(session.BlurBlockSize > initialBlock);
    }

    [Fact]
    public void AnnotationSession_ManagesInteractiveStrokesTextAndMultiStepUndoStack()
    {
        AnnotationSession session = new(Color.Crimson)
        {
            ActiveTool = AnnotationTool.Pen,
            StrokeWidth = 4f,
        };

        Assert.False(session.CanUndo);
        Assert.False(session.Undo());

        session.BeginPointerStroke(new Point(10, 10));
        session.UpdatePointerStroke(new Point(30, 10));
        session.UpdatePointerStroke(new Point(50, 20));
        Assert.NotNull(session.PreviewItem);
        Assert.Empty(session.Items);

        session.CompletePointerStroke();
        Assert.Null(session.PreviewItem);
        Assert.Single(session.Items);
        Assert.IsType<PenAnnotation>(session.Items[0]);

        session.ActiveTool = AnnotationTool.Rectangle;
        session.BeginPointerStroke(new Point(80, 90));
        session.UpdatePointerStroke(new Point(20, 30));
        session.CompletePointerStroke();
        Assert.Equal(2, session.Items.Count);
        RectangleAnnotation rect = Assert.IsType<RectangleAnnotation>(session.Items[1]);
        Assert.Equal(new Rectangle(20, 30, 60, 60), rect.Bounds);

        Assert.False(session.CommitText(new Point(15, 15), "   "));
        Assert.True(session.CommitText(new Point(15, 15), "Hello Reticle"));
        Assert.Equal(3, session.Items.Count);

        session.ActiveTool = AnnotationTool.Line;
        session.BeginPointerStroke(new Point(5, 5));
        session.UpdatePointerStroke(new Point(50, 50));
        session.CancelPointerStroke();
        Assert.Null(session.PreviewItem);
        Assert.Equal(3, session.Items.Count);

        Assert.True(session.CanUndo);
        Assert.True(session.Undo());
        Assert.Equal(2, session.Items.Count);
        Assert.True(session.Undo());
        Assert.Single(session.Items);
        Assert.True(session.Undo());
        Assert.Empty(session.Items);
        Assert.False(session.CanUndo);
        Assert.False(session.Undo());
    }

    [Fact]
    public void AnnotationRenderer_DrawsPenLineArrowAndRectangleWithoutMutatingOriginalInRenderCopy()
    {
        Color white = Color.FromArgb(255, 255, 255, 255);
        using Bitmap source = CreateSolidBitmap(240, 200, white);

        Color penColor = Color.FromArgb(255, 220, 20, 60);
        Color lineColor = Color.FromArgb(255, 20, 140, 60);
        Color arrowColor = Color.FromArgb(255, 30, 80, 220);
        Color rectColor = Color.FromArgb(255, 200, 110, 10);

        AnnotationItem[] items =
        [
            new PenAnnotation([new Point(10, 20), new Point(70, 20)], penColor, 6f),
            new LineAnnotation(new Point(10, 55), new Point(90, 55), lineColor, 6f),
            new ArrowAnnotation(new Point(20, 100), new Point(140, 100), arrowColor, 4f),
            new RectangleAnnotation(new Rectangle(150, 30, 60, 50), rectColor, 4f),
        ];

        using Bitmap rendered = AnnotationRenderer.RenderCopy(source, items);

        Assert.Equal(white, source.GetPixel(40, 20));
        Assert.Equal(penColor, rendered.GetPixel(40, 20));
        Assert.Equal(lineColor, rendered.GetPixel(50, 55));
        Assert.Equal(arrowColor, rendered.GetPixel(60, 100));
        Assert.NotEqual(white, rendered.GetPixel(132, 95));
        Assert.NotEqual(white, rendered.GetPixel(132, 105));
        Assert.Equal(rectColor, rendered.GetPixel(180, 30));
        Assert.Equal(white, rendered.GetPixel(180, 55));
    }

    [Fact]
    public void AnnotationRenderer_RendersSemiTransparentHighlighterAndVisibleText()
    {
        Color background = Color.FromArgb(255, 40, 60, 200);
        using Bitmap canvas = CreateSolidBitmap(220, 140, background);

        HighlighterAnnotation highlighter = new(
            [new Point(20, 30), new Point(160, 30)],
            Color.FromArgb(255, 255, 240, 0),
            20f);

        TextAnnotation text = new(
            new Point(20, 75),
            "CONFIRMED",
            Color.White,
            24f);

        AnnotationRenderer.RenderOnto(canvas, [highlighter, text]);

        Color blended = canvas.GetPixel(90, 30);
        Assert.True(blended.R > background.R);
        Assert.True(blended.G > background.G);
        Assert.True(blended.B < background.B && blended.B > 20);

        bool foundTextGlyphPixel = false;
        for (int y = 75; y < 115 && !foundTextGlyphPixel; y++)
        {
            for (int x = 20; x < 180; x++)
            {
                Color pixel = canvas.GetPixel(x, y);
                if (pixel.R > 200 && pixel.G > 200 && pixel.B > 200)
                {
                    foundTextGlyphPixel = true;
                    break;
                }
            }
        }

        Assert.True(foundTextGlyphPixel);
    }

    [Fact]
    public void AnnotationRenderer_PixelatesRedactedRegionAndTranslatesVirtualCoordinatesOnCrop()
    {
        using Bitmap virtualBitmap = new(200, 160);
        for (int y = 0; y < virtualBitmap.Height; y++)
        {
            for (int x = 0; x < virtualBitmap.Width; x++)
            {
                Color cell = ((x + y) & 1) == 0 ? Color.Black : Color.White;
                virtualBitmap.SetPixel(x, y, cell);
            }
        }

        Rectangle virtualBounds = new(-100, -50, 200, 160);
        Rectangle selection = new(-60, -20, 100, 80);

        BlurPixelateAnnotation blurInVirtualCoords = new(new Rectangle(-40, 0, 40, 40), BlockSize: 10);
        LineAnnotation lineInVirtualCoords = new(new Point(-55, 50), new Point(30, 50), Color.Red, 5f);

        using Bitmap compositedCrop = AnnotationRenderer.RenderCroppedSelection(
            virtualBitmap,
            virtualBounds,
            selection,
            [blurInVirtualCoords, lineInVirtualCoords]);

        Assert.Equal(100, compositedCrop.Width);
        Assert.Equal(80, compositedCrop.Height);

        Color blurredSample = compositedCrop.GetPixel(30, 30);
        Assert.InRange(blurredSample.R, 110, 145);
        Assert.InRange(blurredSample.G, 110, 145);
        Assert.InRange(blurredSample.B, 110, 145);

        Color unblurredCorner = compositedCrop.GetPixel(2, 2);
        Assert.True(unblurredCorner.R == 0 || unblurredCorner.R == 255);

        Color translatedLine = compositedCrop.GetPixel(40, 70);
        Assert.True(translatedLine.R > 200 && translatedLine.G < 40 && translatedLine.B < 40);
    }

    private static Bitmap CreateSolidBitmap(int width, int height, Color color)
    {
        Bitmap bmp = new(width, height);
        using Graphics g = Graphics.FromImage(bmp);
        g.Clear(color);
        return bmp;
    }
}
