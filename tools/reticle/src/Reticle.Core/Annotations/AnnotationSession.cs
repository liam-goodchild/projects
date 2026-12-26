using System.Drawing;
using Reticle.Core.Config;

namespace Reticle.Core.Annotations;

public sealed class AnnotationSession
{
    public const int StandardWheelDelta = 120;
    public const float MinStrokeWidth = 1f;
    public const float MaxStrokeWidth = 32f;
    public const float DefaultStrokeWidth = 3f;
    public const float MinHighlighterWidth = 8f;
    public const float MaxHighlighterWidth = 64f;
    public const float DefaultHighlighterWidth = 18f;
    public const float MinFontSizePixels = 10f;
    public const float MaxFontSizePixels = 96f;
    public const float DefaultFontSizePixels = 18f;
    public const int MinBlurBlockSize = 4;
    public const int MaxBlurBlockSize = 48;
    public const int DefaultBlurBlockSize = 12;

    private readonly List<AnnotationItem> _items = [];
    private readonly List<Point> _activeFreehandPoints = [];
    private float _strokeWidth = DefaultStrokeWidth;
    private float _highlighterWidth = DefaultHighlighterWidth;
    private float _fontSizePixels = DefaultFontSizePixels;
    private int _blurBlockSize = DefaultBlurBlockSize;
    private Point? _gestureStart;

    public AnnotationSession()
        : this(Color.FromArgb(ReticleSettings.DefaultAnnotationColorArgb))
    {
    }

    public AnnotationSession(Color initialColor)
    {
        ActiveColor = Color.FromArgb(255, initialColor.R, initialColor.G, initialColor.B);
    }

    public AnnotationTool ActiveTool { get; set; } = AnnotationTool.None;

    public Color ActiveColor { get; set; }

    public float StrokeWidth
    {
        get => _strokeWidth;
        set => _strokeWidth = Math.Clamp(value, MinStrokeWidth, MaxStrokeWidth);
    }

    public float HighlighterWidth
    {
        get => _highlighterWidth;
        set => _highlighterWidth = Math.Clamp(value, MinHighlighterWidth, MaxHighlighterWidth);
    }

    public float FontSizePixels
    {
        get => _fontSizePixels;
        set => _fontSizePixels = Math.Clamp(value, MinFontSizePixels, MaxFontSizePixels);
    }

    public int BlurBlockSize
    {
        get => _blurBlockSize;
        set => _blurBlockSize = Math.Clamp(value, MinBlurBlockSize, MaxBlurBlockSize);
    }

    public IReadOnlyList<AnnotationItem> Items => _items;

    public AnnotationItem? PreviewItem { get; private set; }

    public bool IsDrawing => _gestureStart.HasValue;

    public bool CanUndo => _items.Count > 0;

    public float CurrentToolSize => ActiveTool switch
    {
        AnnotationTool.Highlighter => HighlighterWidth,
        AnnotationTool.Text => FontSizePixels,
        AnnotationTool.BlurPixelate => BlurBlockSize,
        _ => StrokeWidth,
    };

    public void AdjustSizeFromMouseWheel(int wheelDelta)
    {
        if (wheelDelta == 0)
        {
            return;
        }

        float notches = wheelDelta / (float)StandardWheelDelta;
        if (Math.Abs(notches) < 0.25f)
        {
            notches = Math.Sign(wheelDelta) * 0.25f;
        }

        switch (ActiveTool)
        {
            case AnnotationTool.Text:
                FontSizePixels += notches * 2f;
                break;

            case AnnotationTool.Highlighter:
                HighlighterWidth += notches * 2f;
                break;

            case AnnotationTool.BlurPixelate:
                int step = (int)Math.Round(notches * 2f);
                if (step == 0)
                {
                    step = Math.Sign(wheelDelta);
                }

                BlurBlockSize += step;
                break;

            default:
                StrokeWidth += notches * 1f;
                break;
        }
    }

    public void BeginPointerStroke(Point startPoint)
    {
        if (ActiveTool is AnnotationTool.None or AnnotationTool.Text)
        {
            return;
        }

        _gestureStart = startPoint;
        _activeFreehandPoints.Clear();
        _activeFreehandPoints.Add(startPoint);
        PreviewItem = BuildGestureItem(startPoint, startPoint);
    }

    public void UpdatePointerStroke(Point currentPoint)
    {
        if (!_gestureStart.HasValue)
        {
            return;
        }

        if (ActiveTool is AnnotationTool.Pen or AnnotationTool.Highlighter)
        {
            Point last = _activeFreehandPoints[^1];
            if (last != currentPoint)
            {
                _activeFreehandPoints.Add(currentPoint);
            }
        }

        PreviewItem = BuildGestureItem(_gestureStart.Value, currentPoint);
    }

    public bool CompletePointerStroke(Point? endPoint = null)
    {
        if (!_gestureStart.HasValue)
        {
            return false;
        }

        if (endPoint.HasValue)
        {
            UpdatePointerStroke(endPoint.Value);
        }

        AnnotationItem? candidate = PreviewItem;
        _gestureStart = null;
        _activeFreehandPoints.Clear();
        PreviewItem = null;

        if (candidate is null || !IsMeaningfulItem(candidate))
        {
            return false;
        }

        _items.Add(candidate);
        return true;
    }

    public void CancelPointerStroke()
    {
        _gestureStart = null;
        _activeFreehandPoints.Clear();
        PreviewItem = null;
    }

    public bool CommitText(Point position, string? text, string fontFamily = "Segoe UI")
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string safeFamily = string.IsNullOrWhiteSpace(fontFamily) ? "Segoe UI" : fontFamily.Trim();
        _items.Add(new TextAnnotation(position, text, ActiveColor, FontSizePixels, safeFamily));
        return true;
    }

    public void Add(AnnotationItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        _items.Add(item);
    }

    public bool Undo()
    {
        if (_items.Count == 0)
        {
            return false;
        }

        _items.RemoveAt(_items.Count - 1);
        return true;
    }

    public void Clear()
    {
        CancelPointerStroke();
        _items.Clear();
    }

    private AnnotationItem? BuildGestureItem(Point start, Point current)
    {
        return ActiveTool switch
        {
            AnnotationTool.Pen => new PenAnnotation(_activeFreehandPoints.ToArray(), ActiveColor, StrokeWidth),
            AnnotationTool.Highlighter => new HighlighterAnnotation(_activeFreehandPoints.ToArray(), ActiveColor, HighlighterWidth),
            AnnotationTool.Line => new LineAnnotation(start, current, ActiveColor, StrokeWidth),
            AnnotationTool.Arrow => new ArrowAnnotation(start, current, ActiveColor, StrokeWidth),
            AnnotationTool.Rectangle => new RectangleAnnotation(
                AnnotationItem.NormalizeRectangle(start, current),
                ActiveColor,
                StrokeWidth),
            AnnotationTool.BlurPixelate => new BlurPixelateAnnotation(
                AnnotationItem.NormalizeRectangle(start, current),
                BlurBlockSize),
            _ => null,
        };
    }

    private static bool IsMeaningfulItem(AnnotationItem item)
    {
        return item switch
        {
            PenAnnotation pen => pen.Points.Count > 0,
            HighlighterAnnotation highlighter => highlighter.Points.Count > 0,
            LineAnnotation line => line.Start != line.End,
            ArrowAnnotation arrow => arrow.Start != arrow.End,
            RectangleAnnotation rect => rect.Bounds.Width > 0 && rect.Bounds.Height > 0,
            BlurPixelateAnnotation blur => blur.Bounds.Width > 0 && blur.Bounds.Height > 0,
            TextAnnotation text => !string.IsNullOrWhiteSpace(text.Text),
            _ => false,
        };
    }
}
