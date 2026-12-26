using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Reticle.Core.Annotations;
using DrawingColor = System.Drawing.Color;
using MediaColor = System.Windows.Media.Color;

namespace Reticle.App.Overlay;

public sealed record OverlayToolbarItemDescriptor(
    string Id,
    string Label,
    string Glyph,
    string Tooltip,
    bool IsToggle,
    bool IsActive,
    bool IsEnabled);

public sealed class OverlayVisualControlHandle
{
    internal OverlayVisualControlHandle(Border root, int buttonCount)
    {
        Root = root;
        ButtonCount = buttonCount;
    }

    public int ButtonCount { get; }

    internal Border Root { get; }
}

public static class OverlayToolbarBuilder
{
    private static readonly SolidColorBrush PanelBackground = CreateFrozenBrush(26, 28, 34, 236);
    private static readonly SolidColorBrush PanelBorder = CreateFrozenBrush(72, 78, 92, 220);
    private static readonly SolidColorBrush ButtonNormal = CreateFrozenBrush(40, 44, 52, 255);
    private static readonly SolidColorBrush ButtonActive = CreateFrozenBrush(59, 130, 246, 255);
    private static readonly SolidColorBrush RecordAccent = CreateFrozenBrush(220, 38, 38, 255);
    private static readonly SolidColorBrush ButtonDisabled = CreateFrozenBrush(34, 36, 42, 160);
    private static readonly SolidColorBrush TextPrimary = CreateFrozenBrush(244, 246, 250, 255);
    private static readonly SolidColorBrush TextMuted = CreateFrozenBrush(130, 138, 152, 255);

    public static IReadOnlyList<OverlayToolbarItemDescriptor> BuildModePillDescriptors(OverlayMode activeMode)
    {
        return
        [
            new OverlayToolbarItemDescriptor(
                "Screenshot",
                "Screenshot",
                "\uD83D\uDCF7",
                "Screenshot mode (frozen screen + inline annotations)",
                IsToggle: true,
                IsActive: activeMode == OverlayMode.Screenshot,
                IsEnabled: true),
            new OverlayToolbarItemDescriptor(
                "Video",
                "Video",
                "\uD83C\uDFA5",
                "Video mode (live region .mp4 screen recording)",
                IsToggle: true,
                IsActive: activeMode == OverlayMode.Video,
                IsEnabled: true),
        ];
    }

    public static IReadOnlyList<OverlayToolbarItemDescriptor> BuildAnnotationToolbarDescriptors(AnnotationSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        return
        [
            new OverlayToolbarItemDescriptor(
                "Pen",
                "Pen",
                "\u270E",
                "Pen (scroll wheel adjusts thickness)",
                IsToggle: true,
                IsActive: session.ActiveTool == AnnotationTool.Pen,
                IsEnabled: true),
            new OverlayToolbarItemDescriptor(
                "Line",
                "Line",
                "\u2571",
                "Line (scroll wheel adjusts thickness)",
                IsToggle: true,
                IsActive: session.ActiveTool == AnnotationTool.Line,
                IsEnabled: true),
            new OverlayToolbarItemDescriptor(
                "Arrow",
                "Arrow",
                "\u2197",
                "Arrow (scroll wheel adjusts thickness)",
                IsToggle: true,
                IsActive: session.ActiveTool == AnnotationTool.Arrow,
                IsEnabled: true),
            new OverlayToolbarItemDescriptor(
                "Rectangle",
                "Rect",
                "\u25AD",
                "Rectangle (scroll wheel adjusts thickness)",
                IsToggle: true,
                IsActive: session.ActiveTool == AnnotationTool.Rectangle,
                IsEnabled: true),
            new OverlayToolbarItemDescriptor(
                "Highlighter",
                "Marker",
                "\u25AE",
                "Highlighter (scroll wheel adjusts width)",
                IsToggle: true,
                IsActive: session.ActiveTool == AnnotationTool.Highlighter,
                IsEnabled: true),
            new OverlayToolbarItemDescriptor(
                "Text",
                "Text",
                "T",
                "Text (scroll wheel adjusts font size)",
                IsToggle: true,
                IsActive: session.ActiveTool == AnnotationTool.Text,
                IsEnabled: true),
            new OverlayToolbarItemDescriptor(
                "BlurPixelate",
                "Blur",
                "\u2592",
                "Pixelate / Blur redaction (scroll wheel adjusts block size)",
                IsToggle: true,
                IsActive: session.ActiveTool == AnnotationTool.BlurPixelate,
                IsEnabled: true),
            new OverlayToolbarItemDescriptor(
                "Color",
                "Color",
                "\u25CF",
                "Pick annotation color",
                IsToggle: false,
                IsActive: false,
                IsEnabled: true),
            new OverlayToolbarItemDescriptor(
                "Undo",
                "Undo",
                "\u21B6",
                "Undo last annotation (Ctrl+Z)",
                IsToggle: false,
                IsActive: false,
                IsEnabled: session.CanUndo),
        ];
    }

    public static IReadOnlyList<OverlayToolbarItemDescriptor> BuildScreenshotActionDescriptors(bool hasSelection)
    {
        return
        [
            new OverlayToolbarItemDescriptor(
                "Copy",
                "Copy",
                "\u2398",
                "Copy to clipboard (Ctrl+C)",
                IsToggle: false,
                IsActive: false,
                IsEnabled: hasSelection),
            new OverlayToolbarItemDescriptor(
                "Save",
                "Save",
                "\uD83D\uDCBE",
                "Save screenshot (Ctrl+S)",
                IsToggle: false,
                IsActive: false,
                IsEnabled: hasSelection),
            new OverlayToolbarItemDescriptor(
                "Print",
                "Print",
                "\uD83D\uDDA8",
                "Print screenshot (Ctrl+P)",
                IsToggle: false,
                IsActive: false,
                IsEnabled: hasSelection),
            new OverlayToolbarItemDescriptor(
                "Fullscreen",
                "Full",
                "\u26F6",
                "Select fullscreen (Ctrl+A)",
                IsToggle: false,
                IsActive: false,
                IsEnabled: true),
            new OverlayToolbarItemDescriptor(
                "Cancel",
                "Close",
                "\u2715",
                "Close overlay (Esc)",
                IsToggle: false,
                IsActive: false,
                IsEnabled: true),
        ];
    }

    public static IReadOnlyList<OverlayToolbarItemDescriptor> BuildVideoActionDescriptors(bool hasSelection)
    {
        return
        [
            new OverlayToolbarItemDescriptor(
                "Record",
                "Record",
                "\u25CF",
                "Confirm region for video recording (Enter)",
                IsToggle: false,
                IsActive: hasSelection,
                IsEnabled: hasSelection),
            new OverlayToolbarItemDescriptor(
                "Fullscreen",
                "Fullscreen",
                "\u26F6",
                "Select fullscreen (Ctrl+A)",
                IsToggle: false,
                IsActive: false,
                IsEnabled: true),
            new OverlayToolbarItemDescriptor(
                "Cancel",
                "Cancel",
                "\u2715",
                "Cancel (Esc)",
                IsToggle: false,
                IsActive: false,
                IsEnabled: true),
        ];
    }

    public static OverlayVisualControlHandle CreateModePill(
        OverlayMode activeMode,
        Action<OverlayMode> onModeSelected)
    {
        Border border = BuildModePillElement(activeMode, onModeSelected);
        return new OverlayVisualControlHandle(border, 2);
    }

    public static OverlayVisualControlHandle CreateAnnotationToolbar(
        AnnotationSession session,
        Action<AnnotationTool> onSelectTool,
        Action onPickColor,
        Action onUndo)
    {
        Border border = BuildAnnotationToolbarElement(session, onSelectTool, onPickColor, onUndo);
        return new OverlayVisualControlHandle(border, 9);
    }

    public static OverlayVisualControlHandle CreateScreenshotActionToolbar(
        bool hasSelection,
        Action onCopy,
        Action onSave,
        Action onPrint,
        Action onFullscreen,
        Action onCancel)
    {
        Border border = BuildScreenshotActionToolbarElement(
            hasSelection,
            onCopy,
            onSave,
            onPrint,
            onFullscreen,
            onCancel);
        return new OverlayVisualControlHandle(border, 5);
    }

    public static OverlayVisualControlHandle CreateVideoActionToolbar(
        bool hasSelection,
        Action onConfirmRecord,
        Action onSelectFullscreen,
        Action onCancel)
    {
        Border border = BuildVideoActionToolbarElement(
            hasSelection,
            onConfirmRecord,
            onSelectFullscreen,
            onCancel);
        return new OverlayVisualControlHandle(border, 3);
    }

    internal static Border BuildModePillElement(
        OverlayMode activeMode,
        Action<OverlayMode> onModeSelected)
    {
        ArgumentNullException.ThrowIfNull(onModeSelected);

        StackPanel panel = new()
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
        };

        foreach (OverlayToolbarItemDescriptor item in BuildModePillDescriptors(activeMode))
        {
            OverlayMode targetMode = item.Id == "Video" ? OverlayMode.Video : OverlayMode.Screenshot;
            System.Windows.Controls.Button button = CreateStyledButton(
                $"{item.Glyph}  {item.Label}",
                item.Tooltip,
                item.IsActive,
                item.IsEnabled,
                accentBrush: targetMode == OverlayMode.Video && item.IsActive ? RecordAccent : ButtonActive,
                minWidth: 108,
                height: 30,
                margin: new Thickness(2));
            button.Click += (_, e) =>
            {
                e.Handled = true;
                onModeSelected(targetMode);
            };
            panel.Children.Add(button);
        }

        return WrapInToolbarContainer(panel, cornerRadius: 16, padding: new Thickness(4));
    }

    internal static Border BuildAnnotationToolbarElement(
        AnnotationSession session,
        Action<AnnotationTool> onSelectTool,
        Action onPickColor,
        Action onUndo)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(onSelectTool);
        ArgumentNullException.ThrowIfNull(onPickColor);
        ArgumentNullException.ThrowIfNull(onUndo);

        StackPanel panel = new()
        {
            Orientation = System.Windows.Controls.Orientation.Vertical,
        };

        foreach (OverlayToolbarItemDescriptor item in BuildAnnotationToolbarDescriptors(session))
        {
            if (item.Id == "Color")
            {
                DrawingColor activeColor = session.ActiveColor;
                SolidColorBrush swatchBrush = new(
                    MediaColor.FromArgb(255, activeColor.R, activeColor.G, activeColor.B));
                swatchBrush.Freeze();

                Border swatch = new()
                {
                    Width = 16,
                    Height = 16,
                    CornerRadius = new CornerRadius(8),
                    Background = swatchBrush,
                    BorderBrush = TextPrimary,
                    BorderThickness = new Thickness(1.5),
                };

                System.Windows.Controls.Button colorBtn = new()
                {
                    Content = swatch,
                    ToolTip = item.Tooltip,
                    Width = 34,
                    Height = 30,
                    Margin = new Thickness(2),
                    Background = ButtonNormal,
                    BorderBrush = PanelBorder,
                    BorderThickness = new Thickness(1),
                    Focusable = false,
                    Cursor = System.Windows.Input.Cursors.Hand,
                };
                colorBtn.Click += (_, e) =>
                {
                    e.Handled = true;
                    onPickColor();
                };
                panel.Children.Add(colorBtn);
                continue;
            }

            System.Windows.Controls.Button button = CreateStyledButton(
                item.Glyph,
                $"{item.Label}: {item.Tooltip}",
                item.IsActive,
                item.IsEnabled,
                ButtonActive,
                minWidth: 34,
                height: 30,
                margin: new Thickness(2));

            if (item.Id == "Undo")
            {
                button.Click += (_, e) =>
                {
                    e.Handled = true;
                    onUndo();
                };
            }
            else
            {
                AnnotationTool tool = Enum.Parse<AnnotationTool>(item.Id);
                button.Click += (_, e) =>
                {
                    e.Handled = true;
                    onSelectTool(tool);
                };
            }

            panel.Children.Add(button);
        }

        if (session.ActiveTool != AnnotationTool.None)
        {
            TextBlock sizeLabel = new()
            {
                Text = $"{Math.Round(session.CurrentToolSize)}px",
                Foreground = TextMuted,
                FontSize = 10,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                Margin = new Thickness(0, 2, 0, 2),
            };
            panel.Children.Add(sizeLabel);
        }

        return WrapInToolbarContainer(panel, cornerRadius: 8, padding: new Thickness(3));
    }

    internal static Border BuildScreenshotActionToolbarElement(
        bool hasSelection,
        Action onCopy,
        Action onSave,
        Action onPrint,
        Action onFullscreen,
        Action onCancel)
    {
        ArgumentNullException.ThrowIfNull(onCopy);
        ArgumentNullException.ThrowIfNull(onSave);
        ArgumentNullException.ThrowIfNull(onPrint);
        ArgumentNullException.ThrowIfNull(onFullscreen);
        ArgumentNullException.ThrowIfNull(onCancel);

        StackPanel panel = new()
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
        };

        foreach (OverlayToolbarItemDescriptor item in BuildScreenshotActionDescriptors(hasSelection))
        {
            System.Windows.Controls.Button button = CreateStyledButton(
                $"{item.Glyph} {item.Label}",
                item.Tooltip,
                item.IsActive,
                item.IsEnabled,
                ButtonActive,
                minWidth: 58,
                height: 30,
                margin: new Thickness(2));

            Action callback = item.Id switch
            {
                "Copy" => onCopy,
                "Save" => onSave,
                "Print" => onPrint,
                "Fullscreen" => onFullscreen,
                _ => onCancel,
            };

            button.Click += (_, e) =>
            {
                e.Handled = true;
                callback();
            };
            panel.Children.Add(button);
        }

        return WrapInToolbarContainer(panel, cornerRadius: 8, padding: new Thickness(3));
    }

    internal static Border BuildVideoActionToolbarElement(
        bool hasSelection,
        Action onConfirmRecord,
        Action onSelectFullscreen,
        Action onCancel)
    {
        ArgumentNullException.ThrowIfNull(onConfirmRecord);
        ArgumentNullException.ThrowIfNull(onSelectFullscreen);
        ArgumentNullException.ThrowIfNull(onCancel);

        StackPanel panel = new()
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
        };

        foreach (OverlayToolbarItemDescriptor item in BuildVideoActionDescriptors(hasSelection))
        {
            System.Windows.Controls.Button button = CreateStyledButton(
                $"{item.Glyph} {item.Label}",
                item.Tooltip,
                item.IsActive,
                item.IsEnabled,
                item.Id == "Record" ? RecordAccent : ButtonActive,
                minWidth: 82,
                height: 30,
                margin: new Thickness(2));

            Action callback = item.Id switch
            {
                "Record" => onConfirmRecord,
                "Fullscreen" => onSelectFullscreen,
                _ => onCancel,
            };

            button.Click += (_, e) =>
            {
                e.Handled = true;
                callback();
            };
            panel.Children.Add(button);
        }

        return WrapInToolbarContainer(panel, cornerRadius: 8, padding: new Thickness(3));
    }

    private static System.Windows.Controls.Button CreateStyledButton(
        string text,
        string tooltip,
        bool isActive,
        bool isEnabled,
        SolidColorBrush accentBrush,
        double minWidth,
        double height,
        Thickness margin)
    {
        SolidColorBrush background = !isEnabled
            ? ButtonDisabled
            : isActive
                ? accentBrush
                : ButtonNormal;

        return new System.Windows.Controls.Button
        {
            Content = text,
            ToolTip = tooltip,
            IsEnabled = isEnabled,
            MinWidth = minWidth,
            Height = height,
            Margin = margin,
            Padding = new Thickness(8, 2, 8, 2),
            Background = background,
            Foreground = isEnabled ? TextPrimary : TextMuted,
            BorderBrush = PanelBorder,
            BorderThickness = new Thickness(1),
            FontSize = 12,
            FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Normal,
            Focusable = false,
            Cursor = isEnabled ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow,
        };
    }

    private static Border WrapInToolbarContainer(UIElement child, double cornerRadius, Thickness padding)
    {
        return new Border
        {
            Background = PanelBackground,
            BorderBrush = PanelBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(cornerRadius),
            Padding = padding,
            Child = child,
            SnapsToDevicePixels = true,
            UseLayoutRounding = true,
        };
    }

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b, byte a)
    {
        SolidColorBrush brush = new(MediaColor.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}
