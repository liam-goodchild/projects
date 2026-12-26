using System.Drawing;

namespace Reticle.Core.Annotations;

public enum AnnotationTool
{
    None = 0,
    Pen,
    Line,
    Arrow,
    Rectangle,
    Highlighter,
    Text,
    BlurPixelate,
}

public abstract record AnnotationItem(AnnotationTool Tool, Color Color, float Size)
{
    public abstract AnnotationItem Translate(Point delta);

    public static Rectangle NormalizeRectangle(Point first, Point second)
    {
        int left = Math.Min(first.X, second.X);
        int top = Math.Min(first.Y, second.Y);
        int right = Math.Max(first.X, second.X);
        int bottom = Math.Max(first.Y, second.Y);
        return new Rectangle(left, top, right - left, bottom - top);
    }
}

public sealed record PenAnnotation(
    IReadOnlyList<Point> Points,
    Color Color,
    float StrokeWidth)
    : AnnotationItem(AnnotationTool.Pen, Color, StrokeWidth)
{
    public override AnnotationItem Translate(Point delta)
    {
        Point[] shifted = new Point[Points.Count];
        for (int i = 0; i < Points.Count; i++)
        {
            shifted[i] = new Point(Points[i].X + delta.X, Points[i].Y + delta.Y);
        }

        return this with { Points = shifted };
    }
}

public sealed record HighlighterAnnotation(
    IReadOnlyList<Point> Points,
    Color Color,
    float StrokeWidth)
    : AnnotationItem(AnnotationTool.Highlighter, Color, StrokeWidth)
{
    public override AnnotationItem Translate(Point delta)
    {
        Point[] shifted = new Point[Points.Count];
        for (int i = 0; i < Points.Count; i++)
        {
            shifted[i] = new Point(Points[i].X + delta.X, Points[i].Y + delta.Y);
        }

        return this with { Points = shifted };
    }
}

public sealed record LineAnnotation(
    Point Start,
    Point End,
    Color Color,
    float StrokeWidth)
    : AnnotationItem(AnnotationTool.Line, Color, StrokeWidth)
{
    public override AnnotationItem Translate(Point delta)
    {
        return this with
        {
            Start = new Point(Start.X + delta.X, Start.Y + delta.Y),
            End = new Point(End.X + delta.X, End.Y + delta.Y),
        };
    }
}

public sealed record ArrowAnnotation(
    Point Start,
    Point End,
    Color Color,
    float StrokeWidth)
    : AnnotationItem(AnnotationTool.Arrow, Color, StrokeWidth)
{
    public override AnnotationItem Translate(Point delta)
    {
        return this with
        {
            Start = new Point(Start.X + delta.X, Start.Y + delta.Y),
            End = new Point(End.X + delta.X, End.Y + delta.Y),
        };
    }
}

public sealed record RectangleAnnotation(
    Rectangle Bounds,
    Color Color,
    float StrokeWidth)
    : AnnotationItem(AnnotationTool.Rectangle, Color, StrokeWidth)
{
    public override AnnotationItem Translate(Point delta)
    {
        return this with
        {
            Bounds = new Rectangle(Bounds.X + delta.X, Bounds.Y + delta.Y, Bounds.Width, Bounds.Height),
        };
    }
}

public sealed record TextAnnotation(
    Point Position,
    string Text,
    Color Color,
    float FontSizePixels,
    string FontFamily = "Segoe UI")
    : AnnotationItem(AnnotationTool.Text, Color, FontSizePixels)
{
    public override AnnotationItem Translate(Point delta)
    {
        return this with
        {
            Position = new Point(Position.X + delta.X, Position.Y + delta.Y),
        };
    }
}

public sealed record BlurPixelateAnnotation(
    Rectangle Bounds,
    int BlockSize = 12)
    : AnnotationItem(AnnotationTool.BlurPixelate, Color.Transparent, BlockSize)
{
    public override AnnotationItem Translate(Point delta)
    {
        return this with
        {
            Bounds = new Rectangle(Bounds.X + delta.X, Bounds.Y + delta.Y, Bounds.Width, Bounds.Height),
        };
    }
}
