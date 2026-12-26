using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Reticle.App.Services;
using Reticle.Core.Annotations;
using Reticle.Core.Capture;
using Reticle.Core.Config;
using DrawingBitmap = System.Drawing.Bitmap;
using DrawingColor = System.Drawing.Color;
using DrawingPoint = System.Drawing.Point;
using DrawingRectangle = System.Drawing.Rectangle;
using DrawingSize = System.Drawing.Size;
using FormsColorDialog = System.Windows.Forms.ColorDialog;
using FormsDialogResult = System.Windows.Forms.DialogResult;
using FormsKeys = System.Windows.Forms.Keys;
using MediaColor = System.Windows.Media.Color;
using WpfCursor = System.Windows.Input.Cursor;
using WpfCursors = System.Windows.Input.Cursors;
using WpfImage = System.Windows.Controls.Image;
using WpfPath = System.Windows.Shapes.Path;
using WpfPoint = System.Windows.Point;
using WpfRectangle = System.Windows.Shapes.Rectangle;
using WpfSize = System.Windows.Size;
using WpfTextBox = System.Windows.Controls.TextBox;

namespace Reticle.App.Overlay;

public sealed class CaptureOverlayWindow : Window
{
    private const int WmDpiChanged = 0x02E0;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoOwnerZOrder = 0x0200;
    private static readonly IntPtr HwndTopmost = new(-1);

    private readonly DrawingBitmap _frozenDesktopBitmap;
    private readonly BitmapSource _frozenDesktopSource;
    private readonly ReticleSettings _settings;
    private readonly SettingsStore _settingsStore;
    private readonly ScreenshotActionService _actionService;
    private readonly Action<string, string> _errorReporter;

    private readonly Canvas _rootCanvas;
    private readonly WpfImage _frozenDesktopImage;
    private readonly WpfPath _dimmingPath;
    private readonly WpfImage _annotatedSelectionImage;
    private readonly WpfRectangle _selectionBorder;
    private readonly WpfRectangle[] _handleVisuals;
    private readonly Border _dimensionBadge;
    private readonly TextBlock _dimensionBadgeText;
    private readonly WpfTextBox _inlineTextBox;

    private Border? _modePillElement;
    private Border? _annotationToolbarElement;
    private Border? _screenshotActionToolbarElement;
    private Border? _videoActionToolbarElement;

    private HwndSource? _hwndSource;
    private DpiScale _dpiScale = new(1.0, 1.0);
    private bool _isPointerCapturedOnCanvas;

    public CaptureOverlayWindow(
        DrawingBitmap frozenDesktopBitmap,
        DrawingRectangle virtualBounds,
        ReticleSettings settings,
        SettingsStore settingsStore,
        ScreenshotActionService actionService,
        OverlayMode initialMode = OverlayMode.Screenshot,
        Action<string, string>? errorReporter = null)
    {
        ArgumentNullException.ThrowIfNull(frozenDesktopBitmap);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(settingsStore);
        ArgumentNullException.ThrowIfNull(actionService);

        _frozenDesktopBitmap = frozenDesktopBitmap;
        _frozenDesktopSource = ConvertToBitmapSource(frozenDesktopBitmap);
        _settings = settings;
        _settingsStore = settingsStore;
        _actionService = actionService;
        _errorReporter = errorReporter ?? ShowErrorDialog;

        State = new CaptureOverlayState(virtualBounds, settings, initialMode);

        Title = "Reticle Capture";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = System.Windows.Media.Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;

        Left = virtualBounds.Left;
        Top = virtualBounds.Top;
        Width = virtualBounds.Width;
        Height = virtualBounds.Height;

        SolidColorBrush hitTestSurface = new(MediaColor.FromArgb(1, 0, 0, 0));
        hitTestSurface.Freeze();

        _rootCanvas = new Canvas
        {
            Background = hitTestSurface,
            ClipToBounds = true,
            Focusable = true,
        };

        _frozenDesktopImage = new WpfImage
        {
            Source = _frozenDesktopSource,
            Stretch = Stretch.Fill,
            IsHitTestVisible = false,
            SnapsToDevicePixels = true,
        };
        RenderOptions.SetBitmapScalingMode(_frozenDesktopImage, BitmapScalingMode.NearestNeighbor);
        _rootCanvas.Children.Add(_frozenDesktopImage);

        SolidColorBrush dimBrush = new(MediaColor.FromArgb(140, 0, 0, 0));
        dimBrush.Freeze();
        _dimmingPath = new WpfPath
        {
            Fill = dimBrush,
            IsHitTestVisible = false,
        };
        _rootCanvas.Children.Add(_dimmingPath);

        _annotatedSelectionImage = new WpfImage
        {
            Stretch = Stretch.Fill,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
            SnapsToDevicePixels = true,
        };
        RenderOptions.SetBitmapScalingMode(_annotatedSelectionImage, BitmapScalingMode.NearestNeighbor);
        _rootCanvas.Children.Add(_annotatedSelectionImage);

        _selectionBorder = new WpfRectangle
        {
            StrokeThickness = 1.5,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };
        _rootCanvas.Children.Add(_selectionBorder);

        SolidColorBrush handleFill = new(MediaColor.FromArgb(255, 255, 255, 255));
        handleFill.Freeze();
        SolidColorBrush handleStroke = new(MediaColor.FromArgb(255, 30, 41, 59));
        handleStroke.Freeze();

        _handleVisuals = new WpfRectangle[8];
        for (int i = 0; i < _handleVisuals.Length; i++)
        {
            WpfRectangle handleRect = new()
            {
                Fill = handleFill,
                Stroke = handleStroke,
                StrokeThickness = 1,
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false,
            };
            _handleVisuals[i] = handleRect;
            _rootCanvas.Children.Add(handleRect);
        }

        SolidColorBrush badgeBackground = new(MediaColor.FromArgb(220, 15, 23, 42));
        badgeBackground.Freeze();
        SolidColorBrush badgeForeground = new(MediaColor.FromArgb(255, 248, 250, 252));
        badgeForeground.Freeze();

        _dimensionBadgeText = new TextBlock
        {
            Foreground = badgeForeground,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
        };
        _dimensionBadge = new Border
        {
            Background = badgeBackground,
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6, 2, 6, 2),
            Child = _dimensionBadgeText,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };
        _rootCanvas.Children.Add(_dimensionBadge);

        SolidColorBrush inlineBoxBg = new(MediaColor.FromArgb(180, 15, 23, 42));
        inlineBoxBg.Freeze();
        _inlineTextBox = new WpfTextBox
        {
            Background = inlineBoxBg,
            BorderBrush = handleFill,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(4, 2, 4, 2),
            MinWidth = 120,
            AcceptsReturn = false,
            Visibility = Visibility.Collapsed,
        };
        _inlineTextBox.PreviewKeyDown += OnInlineTextBoxPreviewKeyDown;
        _rootCanvas.Children.Add(_inlineTextBox);

        Content = _rootCanvas;

        SourceInitialized += OnWindowSourceInitialized;
        Loaded += OnWindowLoaded;
        Closed += OnWindowClosed;

        _rootCanvas.MouseLeftButtonDown += OnCanvasMouseLeftButtonDown;
        _rootCanvas.MouseMove += OnCanvasMouseMove;
        _rootCanvas.MouseLeftButtonUp += OnCanvasMouseLeftButtonUp;
        _rootCanvas.MouseRightButtonUp += OnCanvasMouseRightButtonUp;
        PreviewMouseWheel += OnWindowPreviewMouseWheel;
        PreviewKeyDown += OnWindowPreviewKeyDown;
    }

    public CaptureOverlayState State { get; }

    public CaptureOverlayResult Result => State.BuildResult();

    public bool CommitPendingInlineTextIfAny()
    {
        if (!State.ActiveTextPosition.HasValue)
        {
            return false;
        }

        bool committed = State.CommitInlineText(_inlineTextBox.Text);
        _inlineTextBox.Text = string.Empty;
        return committed;
    }

    public bool ExecuteCopyScreenshot()
    {
        CommitPendingInlineTextIfAny();
        try
        {
            if (State.CopyScreenshot(_frozenDesktopBitmap, _actionService))
            {
                Close();
                return true;
            }
        }
        catch (Exception ex)
        {
            RebuildToolbars();
            RefreshVisualState();
            _errorReporter("Reticle", $"Unable to copy screenshot: {ex.Message}");
        }

        return false;
    }

    public bool ExecuteSaveScreenshot()
    {
        CommitPendingInlineTextIfAny();
        try
        {
            if (State.SaveScreenshot(_frozenDesktopBitmap, _actionService))
            {
                Close();
                return true;
            }
        }
        catch (Exception ex)
        {
            RebuildToolbars();
            RefreshVisualState();
            _errorReporter("Reticle", $"Unable to save screenshot: {ex.Message}");
        }

        return false;
    }

    public bool ExecutePrintScreenshot()
    {
        CommitPendingInlineTextIfAny();
        try
        {
            if (State.PrintScreenshot(_frozenDesktopBitmap, _actionService))
            {
                Close();
                return true;
            }
        }
        catch (Exception ex)
        {
            RebuildToolbars();
            RefreshVisualState();
            _errorReporter("Reticle", $"Unable to print screenshot: {ex.Message}");
        }

        return false;
    }

    private void OnWindowSourceInitialized(object? sender, EventArgs e)
    {
        _hwndSource = PresentationSource.FromVisual(this) as HwndSource;
        _hwndSource?.AddHook(WndProc);
        SyncPhysicalWindowBounds();
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        SyncPhysicalWindowBounds();
        RebuildToolbars();
        RefreshVisualState();
        Activate();
        _rootCanvas.Focus();
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }

        _settingsStore.Save(_settings);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmDpiChanged)
        {
            handled = true;
            SyncPhysicalWindowBounds();
            RebuildToolbars();
            RefreshVisualState();
        }

        return IntPtr.Zero;
    }

    private void SyncPhysicalWindowBounds()
    {
        _dpiScale = VisualTreeHelper.GetDpi(this);
        double scaleX = _dpiScale.DpiScaleX > 0 ? _dpiScale.DpiScaleX : 1.0;
        double scaleY = _dpiScale.DpiScaleY > 0 ? _dpiScale.DpiScaleY : 1.0;

        DrawingRectangle vb = State.VirtualBounds;
        Width = vb.Width / scaleX;
        Height = vb.Height / scaleY;
        _rootCanvas.Width = Width;
        _rootCanvas.Height = Height;

        _frozenDesktopImage.Width = Width;
        _frozenDesktopImage.Height = Height;
        Canvas.SetLeft(_frozenDesktopImage, 0);
        Canvas.SetTop(_frozenDesktopImage, 0);

        if (_hwndSource is { Handle: var handle } && handle != IntPtr.Zero)
        {
            SetWindowPos(
                handle,
                HwndTopmost,
                vb.Left,
                vb.Top,
                vb.Width,
                vb.Height,
                SwpNoActivate | SwpNoOwnerZOrder);
        }
    }

    private void OnCanvasMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject dep && IsInsideToolbarOrTextBox(dep))
        {
            return;
        }

        CommitPendingInlineTextIfAny();

        DrawingPoint physicalPoint = DipToPhysicalScreenPoint(e.GetPosition(_rootCanvas));
        State.PointerDown(physicalPoint);

        if (!State.ActiveTextPosition.HasValue)
        {
            _isPointerCapturedOnCanvas = _rootCanvas.CaptureMouse();
            _rootCanvas.Focus();
        }

        RebuildToolbars();
        RefreshVisualState();
        e.Handled = true;
    }

    private void OnCanvasMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        DrawingPoint physicalPoint = DipToPhysicalScreenPoint(e.GetPosition(_rootCanvas));
        State.PointerMove(physicalPoint);
        UpdateCursorForState();

        if (State.Interaction != SelectionInteractionKind.None)
        {
            RefreshVisualState();
        }
    }

    private void OnCanvasMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isPointerCapturedOnCanvas)
        {
            _rootCanvas.ReleaseMouseCapture();
            _isPointerCapturedOnCanvas = false;
        }

        if (State.Interaction != SelectionInteractionKind.None)
        {
            DrawingPoint physicalPoint = DipToPhysicalScreenPoint(e.GetPosition(_rootCanvas));
            State.PointerUp(physicalPoint);
            RebuildToolbars();
            RefreshVisualState();
            e.Handled = true;
        }
    }

    private void OnCanvasMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject dep && IsInsideToolbarOrTextBox(dep))
        {
            return;
        }

        State.HandleRightClick();
        if (State.Outcome != OverlayOutcome.None)
        {
            Close();
            return;
        }

        RebuildToolbars();
        RefreshVisualState();
    }

    private void OnWindowPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (State.Mode != OverlayMode.Screenshot)
        {
            return;
        }

        State.HandleMouseWheel(e.Delta);
        RebuildToolbars();
        RefreshVisualState();
        e.Handled = true;
    }

    private void OnInlineTextBoxPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Return && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
        {
            CommitPendingInlineTextIfAny();
            RebuildToolbars();
            RefreshVisualState();
            _rootCanvas.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            State.CancelInlineText();
            _inlineTextBox.Text = string.Empty;
            RebuildToolbars();
            RefreshVisualState();
            _rootCanvas.Focus();
            e.Handled = true;
        }
    }

    private void OnWindowPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        Key effectiveKey = e.Key == Key.System ? e.SystemKey : e.Key;
        ModifierKeys modifiers = Keyboard.Modifiers;

        if (modifiers == ModifierKeys.Control
            && State.Mode == OverlayMode.Screenshot
            && State.HasSelection)
        {
            if (effectiveKey == Key.C
                && (!State.ActiveTextPosition.HasValue
                    || !_inlineTextBox.IsKeyboardFocusWithin
                    || _inlineTextBox.SelectionLength == 0))
            {
                e.Handled = true;
                ExecuteCopyScreenshot();
                return;
            }

            if (effectiveKey == Key.S)
            {
                e.Handled = true;
                ExecuteSaveScreenshot();
                return;
            }

            if (effectiveKey == Key.P)
            {
                e.Handled = true;
                ExecutePrintScreenshot();
                return;
            }
        }

        if (State.ActiveTextPosition.HasValue && _inlineTextBox.IsKeyboardFocusWithin)
        {
            return;
        }

        FormsKeys formsKey = (FormsKeys)KeyInterop.VirtualKeyFromKey(effectiveKey);

        bool handled = State.HandleKeyDown(
            formsKey,
            control: (modifiers & ModifierKeys.Control) != 0,
            shift: (modifiers & ModifierKeys.Shift) != 0,
            alt: (modifiers & ModifierKeys.Alt) != 0,
            _frozenDesktopBitmap,
            _actionService);

        if (!handled)
        {
            return;
        }

        if (!State.ActiveTextPosition.HasValue)
        {
            _inlineTextBox.Text = string.Empty;
        }

        e.Handled = true;
        if (State.Outcome != OverlayOutcome.None)
        {
            Close();
            return;
        }

        RebuildToolbars();
        RefreshVisualState();
    }

    private void RebuildToolbars()
    {
        RemoveElementIfPresent(_modePillElement);
        RemoveElementIfPresent(_annotationToolbarElement);
        RemoveElementIfPresent(_screenshotActionToolbarElement);
        RemoveElementIfPresent(_videoActionToolbarElement);

        _modePillElement = OverlayToolbarBuilder.BuildModePillElement(
            State.Mode,
            mode =>
            {
                CommitPendingInlineTextIfAny();
                State.SetMode(mode);
                RebuildToolbars();
                RefreshVisualState();
            });
        _rootCanvas.Children.Add(_modePillElement);

        if (State.ShowAnnotationToolbar)
        {
            _annotationToolbarElement = OverlayToolbarBuilder.BuildAnnotationToolbarElement(
                State.Annotations,
                tool =>
                {
                    CommitPendingInlineTextIfAny();
                    State.SelectTool(tool);
                    RebuildToolbars();
                    RefreshVisualState();
                },
                PickAnnotationColor,
                () =>
                {
                    State.Annotations.Undo();
                    RebuildToolbars();
                    RefreshVisualState();
                });
            _rootCanvas.Children.Add(_annotationToolbarElement);
        }
        else
        {
            _annotationToolbarElement = null;
        }

        if (State.ShowScreenshotActionToolbar)
        {
            _screenshotActionToolbarElement = OverlayToolbarBuilder.BuildScreenshotActionToolbarElement(
                State.HasSelection,
                () => ExecuteCopyScreenshot(),
                () => ExecuteSaveScreenshot(),
                () => ExecutePrintScreenshot(),
                () =>
                {
                    State.SelectFullscreen();
                    RebuildToolbars();
                    RefreshVisualState();
                },
                () =>
                {
                    State.Cancel();
                    Close();
                });
            _rootCanvas.Children.Add(_screenshotActionToolbarElement);
        }
        else
        {
            _screenshotActionToolbarElement = null;
        }

        if (State.ShowVideoActionToolbar)
        {
            _videoActionToolbarElement = OverlayToolbarBuilder.BuildVideoActionToolbarElement(
                State.HasSelection,
                () =>
                {
                    if (State.ConfirmVideoSelection())
                    {
                        Close();
                    }
                },
                () =>
                {
                    State.SelectFullscreen();
                    RebuildToolbars();
                    RefreshVisualState();
                },
                () =>
                {
                    State.Cancel();
                    Close();
                });
            _rootCanvas.Children.Add(_videoActionToolbarElement);
        }
        else
        {
            _videoActionToolbarElement = null;
        }
    }

    private void PickAnnotationColor()
    {
        using FormsColorDialog dialog = new()
        {
            Color = State.Annotations.ActiveColor,
            FullOpen = true,
        };

        if (dialog.ShowDialog() == FormsDialogResult.OK)
        {
            State.SetAnnotationColor(dialog.Color);
            RebuildToolbars();
            RefreshVisualState();
        }
    }

    private void RefreshVisualState()
    {
        _frozenDesktopImage.Visibility = State.ShowFrozenDesktop
            ? Visibility.Visible
            : Visibility.Collapsed;

        Rect fullVirtualDipRect = new(0, 0, _rootCanvas.Width, _rootCanvas.Height);
        RectangleGeometry outerGeometry = new(fullVirtualDipRect);

        if (!State.HasSelection)
        {
            _dimmingPath.Data = outerGeometry;
            _selectionBorder.Visibility = Visibility.Collapsed;
            _annotatedSelectionImage.Visibility = Visibility.Collapsed;
            _dimensionBadge.Visibility = Visibility.Collapsed;
            foreach (WpfRectangle handle in _handleVisuals)
            {
                handle.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            DrawingRectangle selectionPhys = State.Selection!.Value;
            Rect selectionDip = PhysicalToCanvasDipRect(selectionPhys);

            RectangleGeometry innerGeometry = new(selectionDip);
            _dimmingPath.Data = new CombinedGeometry(GeometryCombineMode.Exclude, outerGeometry, innerGeometry);

            SolidColorBrush borderStroke = State.Mode == OverlayMode.Video
                ? new SolidColorBrush(MediaColor.FromArgb(255, 239, 68, 68))
                : new SolidColorBrush(MediaColor.FromArgb(255, 56, 189, 248));
            borderStroke.Freeze();

            _selectionBorder.Stroke = borderStroke;
            _selectionBorder.Width = Math.Max(1, selectionDip.Width);
            _selectionBorder.Height = Math.Max(1, selectionDip.Height);
            Canvas.SetLeft(_selectionBorder, selectionDip.Left);
            Canvas.SetTop(_selectionBorder, selectionDip.Top);
            _selectionBorder.Visibility = Visibility.Visible;

            IReadOnlyList<(SelectionHandle Handle, DrawingRectangle Bounds)> handles =
                VirtualScreenGeometry.GetResizeHandles(selectionPhys, handleSize: 8);
            for (int i = 0; i < _handleVisuals.Length && i < handles.Count; i++)
            {
                Rect handleDip = PhysicalToCanvasDipRect(handles[i].Bounds);
                _handleVisuals[i].Width = Math.Max(4, handleDip.Width);
                _handleVisuals[i].Height = Math.Max(4, handleDip.Height);
                Canvas.SetLeft(_handleVisuals[i], handleDip.Left);
                Canvas.SetTop(_handleVisuals[i], handleDip.Top);
                _handleVisuals[i].Visibility = Visibility.Visible;
            }

            if (State.Mode == OverlayMode.Screenshot
                && (State.Annotations.Items.Count > 0 || State.Annotations.PreviewItem is not null))
            {
                using DrawingBitmap renderedSelection = AnnotationRenderer.RenderCroppedSelection(
                    _frozenDesktopBitmap,
                    State.VirtualBounds,
                    selectionPhys,
                    State.Annotations.Items,
                    State.Annotations.PreviewItem);

                _annotatedSelectionImage.Source = ConvertToBitmapSource(renderedSelection);
                _annotatedSelectionImage.Width = selectionDip.Width;
                _annotatedSelectionImage.Height = selectionDip.Height;
                Canvas.SetLeft(_annotatedSelectionImage, selectionDip.Left);
                Canvas.SetTop(_annotatedSelectionImage, selectionDip.Top);
                _annotatedSelectionImage.Visibility = Visibility.Visible;
            }
            else
            {
                _annotatedSelectionImage.Visibility = Visibility.Collapsed;
            }

            _dimensionBadgeText.Text = State.DimensionBadgeText;
            _dimensionBadge.Visibility = Visibility.Visible;
            _dimensionBadge.Measure(new WpfSize(double.PositiveInfinity, double.PositiveInfinity));
            DrawingSize badgePhysSize = DipSizeToPhysical(_dimensionBadge.DesiredSize);
            DrawingRectangle badgePhysBounds = VirtualScreenGeometry.ComputeDimensionBadgeBounds(
                selectionPhys,
                badgePhysSize,
                State.VirtualBounds);
            Rect badgeDip = PhysicalToCanvasDipRect(badgePhysBounds);
            Canvas.SetLeft(_dimensionBadge, badgeDip.Left);
            Canvas.SetTop(_dimensionBadge, badgeDip.Top);
        }

        if (State.ActiveTextPosition.HasValue && State.Mode == OverlayMode.Screenshot)
        {
            WpfPoint textDip = PhysicalPointToCanvasDip(State.ActiveTextPosition.Value);
            DrawingColor activeColor = State.Annotations.ActiveColor;
            SolidColorBrush textBrush = new(MediaColor.FromArgb(255, activeColor.R, activeColor.G, activeColor.B));
            textBrush.Freeze();

            double scaleY = _dpiScale.DpiScaleY > 0 ? _dpiScale.DpiScaleY : 1.0;
            _inlineTextBox.Foreground = textBrush;
            _inlineTextBox.FontSize = Math.Max(9.0, State.Annotations.FontSizePixels / scaleY);
            Canvas.SetLeft(_inlineTextBox, textDip.X);
            Canvas.SetTop(_inlineTextBox, textDip.Y);
            if (_inlineTextBox.Visibility != Visibility.Visible)
            {
                _inlineTextBox.Visibility = Visibility.Visible;
                _inlineTextBox.Focus();
            }
        }
        else
        {
            _inlineTextBox.Visibility = Visibility.Collapsed;
        }

        PositionToolbars();
        UpdateCursorForState();
    }

    private void PositionToolbars()
    {
        DrawingRectangle? pillPhysBounds = null;
        if (_modePillElement is not null)
        {
            _modePillElement.Measure(new WpfSize(double.PositiveInfinity, double.PositiveInfinity));
            DrawingSize pillPhysSize = DipSizeToPhysical(_modePillElement.DesiredSize);
            DrawingRectangle computedPillBounds = VirtualScreenGeometry.ComputeTopPillBounds(
                pillPhysSize,
                State.VirtualBounds,
                topMargin: 18);
            pillPhysBounds = computedPillBounds;
            Rect pillDip = PhysicalToCanvasDipRect(computedPillBounds);
            Canvas.SetLeft(_modePillElement, pillDip.Left);
            Canvas.SetTop(_modePillElement, pillDip.Top);
        }

        if (State.HasSelection
            && _annotationToolbarElement is not null
            && _screenshotActionToolbarElement is not null)
        {
            _annotationToolbarElement.Measure(new WpfSize(double.PositiveInfinity, double.PositiveInfinity));
            _screenshotActionToolbarElement.Measure(new WpfSize(double.PositiveInfinity, double.PositiveInfinity));

            DockedToolbarLayout layout = VirtualScreenGeometry.ComputeToolbarLayout(
                State.Selection!.Value,
                DipSizeToPhysical(_annotationToolbarElement.DesiredSize),
                DipSizeToPhysical(_screenshotActionToolbarElement.DesiredSize),
                State.VirtualBounds);

            Rect annotDip = PhysicalToCanvasDipRect(layout.AnnotationToolbarBounds);
            Canvas.SetLeft(_annotationToolbarElement, annotDip.Left);
            Canvas.SetTop(_annotationToolbarElement, annotDip.Top);

            Rect actionDip = PhysicalToCanvasDipRect(layout.ActionToolbarBounds);
            Canvas.SetLeft(_screenshotActionToolbarElement, actionDip.Left);
            Canvas.SetTop(_screenshotActionToolbarElement, actionDip.Top);
        }

        if (_videoActionToolbarElement is not null)
        {
            _videoActionToolbarElement.Measure(new WpfSize(double.PositiveInfinity, double.PositiveInfinity));
            DrawingSize videoBarPhysSize = DipSizeToPhysical(_videoActionToolbarElement.DesiredSize);
            DrawingRectangle videoBarPhysBounds = State.HasSelection
                ? VirtualScreenGeometry.ComputeFloatingBarBounds(
                    State.Selection!.Value,
                    videoBarPhysSize,
                    State.VirtualBounds)
                : VirtualScreenGeometry.ComputeTopPillBounds(
                    videoBarPhysSize,
                    State.VirtualBounds,
                    topMargin: 66);

            if (pillPhysBounds.HasValue && videoBarPhysBounds.IntersectsWith(pillPhysBounds.Value))
            {
                const int edgePadding = 6;
                int minY = State.VirtualBounds.Top + edgePadding;
                int maxY = Math.Max(minY, State.VirtualBounds.Bottom - edgePadding - videoBarPhysBounds.Height);
                int shiftedY = Math.Clamp(pillPhysBounds.Value.Bottom + 8, minY, maxY);
                videoBarPhysBounds = new DrawingRectangle(
                    videoBarPhysBounds.X,
                    shiftedY,
                    videoBarPhysBounds.Width,
                    videoBarPhysBounds.Height);
            }

            Rect videoDip = PhysicalToCanvasDipRect(videoBarPhysBounds);
            Canvas.SetLeft(_videoActionToolbarElement, videoDip.Left);
            Canvas.SetTop(_videoActionToolbarElement, videoDip.Top);
        }
    }

    private void ShowErrorDialog(string title, string message)
    {
        System.Windows.MessageBox.Show(
            this,
            message,
            title,
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
    }

    private void UpdateCursorForState()
    {
        if (State.Mode == OverlayMode.Screenshot && State.Annotations.ActiveTool != AnnotationTool.None)
        {
            _rootCanvas.Cursor = State.Annotations.ActiveTool == AnnotationTool.Text
                ? WpfCursors.IBeam
                : WpfCursors.Cross;
            return;
        }

        SelectionHandle activeOrHover = State.Interaction == SelectionInteractionKind.Resizing
            ? State.ActiveHandle
            : State.HoverHandle;

        WpfCursor resolved = activeOrHover switch
        {
            SelectionHandle.TopLeft or SelectionHandle.BottomRight => WpfCursors.SizeNWSE,
            SelectionHandle.TopRight or SelectionHandle.BottomLeft => WpfCursors.SizeNESW,
            SelectionHandle.Top or SelectionHandle.Bottom => WpfCursors.SizeNS,
            SelectionHandle.Left or SelectionHandle.Right => WpfCursors.SizeWE,
            SelectionHandle.Move => WpfCursors.SizeAll,
            _ => WpfCursors.Cross,
        };

        _rootCanvas.Cursor = resolved;
    }

    private void RemoveElementIfPresent(UIElement? element)
    {
        if (element is not null && _rootCanvas.Children.Contains(element))
        {
            _rootCanvas.Children.Remove(element);
        }
    }

    private bool IsInsideToolbarOrTextBox(DependencyObject? source)
    {
        DependencyObject? current = source;
        while (current is not null)
        {
            if (ReferenceEquals(current, _modePillElement)
                || ReferenceEquals(current, _annotationToolbarElement)
                || ReferenceEquals(current, _screenshotActionToolbarElement)
                || ReferenceEquals(current, _videoActionToolbarElement)
                || ReferenceEquals(current, _inlineTextBox))
            {
                return true;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return false;
    }

    private DrawingPoint DipToPhysicalScreenPoint(WpfPoint canvasDip)
    {
        double scaleX = _dpiScale.DpiScaleX > 0 ? _dpiScale.DpiScaleX : 1.0;
        double scaleY = _dpiScale.DpiScaleY > 0 ? _dpiScale.DpiScaleY : 1.0;

        int physX = State.VirtualBounds.Left + (int)Math.Round(canvasDip.X * scaleX);
        int physY = State.VirtualBounds.Top + (int)Math.Round(canvasDip.Y * scaleY);
        return new DrawingPoint(physX, physY);
    }

    private WpfPoint PhysicalPointToCanvasDip(DrawingPoint physicalPoint)
    {
        double scaleX = _dpiScale.DpiScaleX > 0 ? _dpiScale.DpiScaleX : 1.0;
        double scaleY = _dpiScale.DpiScaleY > 0 ? _dpiScale.DpiScaleY : 1.0;

        return new WpfPoint(
            (physicalPoint.X - State.VirtualBounds.Left) / scaleX,
            (physicalPoint.Y - State.VirtualBounds.Top) / scaleY);
    }

    private Rect PhysicalToCanvasDipRect(DrawingRectangle physicalRect)
    {
        double scaleX = _dpiScale.DpiScaleX > 0 ? _dpiScale.DpiScaleX : 1.0;
        double scaleY = _dpiScale.DpiScaleY > 0 ? _dpiScale.DpiScaleY : 1.0;

        return new Rect(
            (physicalRect.Left - State.VirtualBounds.Left) / scaleX,
            (physicalRect.Top - State.VirtualBounds.Top) / scaleY,
            physicalRect.Width / scaleX,
            physicalRect.Height / scaleY);
    }

    private DrawingSize DipSizeToPhysical(WpfSize dipSize)
    {
        double scaleX = _dpiScale.DpiScaleX > 0 ? _dpiScale.DpiScaleX : 1.0;
        double scaleY = _dpiScale.DpiScaleY > 0 ? _dpiScale.DpiScaleY : 1.0;

        return new DrawingSize(
            Math.Max(1, (int)Math.Ceiling(dipSize.Width * scaleX)),
            Math.Max(1, (int)Math.Ceiling(dipSize.Height * scaleY)));
    }

    private static BitmapSource ConvertToBitmapSource(DrawingBitmap bitmap)
    {
        IntPtr hBitmap = bitmap.GetHbitmap();
        try
        {
            BitmapSource source = Imaging.CreateBitmapSourceFromHBitmap(
                hBitmap,
                IntPtr.Zero,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        finally
        {
            DeleteObject(hBitmap);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags);

    [DllImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);
}
