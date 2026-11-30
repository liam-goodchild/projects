using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Reticle.Core.Capture;
using Reticle.Core.Video;
using DrawingRectangle = System.Drawing.Rectangle;
using DrawingSize = System.Drawing.Size;
using MediaColor = System.Windows.Media.Color;
using WpfButton = System.Windows.Controls.Button;
using WpfCursors = System.Windows.Input.Cursors;
using WpfSize = System.Windows.Size;

namespace Reticle.App.Recording;

public sealed class RecordingControlBarWindow : Window
{
    public const uint WdaExcludeFromCapture = RecordingBorderWindow.WdaExcludeFromCapture;

    private const int WmDpiChanged = 0x02E0;
    private const int GwlExStyle = -20;
    private const long WsExToolWindow = 0x00000080L;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoOwnerZOrder = 0x0200;
    private static readonly IntPtr HwndTopmost = new(-1);

    private static readonly SolidColorBrush PanelBackground = CreateFrozenBrush(24, 26, 32, 242);
    private static readonly SolidColorBrush PanelBorder = CreateFrozenBrush(72, 78, 92, 230);
    private static readonly SolidColorBrush ButtonNormal = CreateFrozenBrush(42, 46, 56, 255);
    private static readonly SolidColorBrush ButtonDisabled = CreateFrozenBrush(32, 35, 42, 165);
    private static readonly SolidColorBrush StartAccent = CreateFrozenBrush(220, 38, 38, 255);
    private static readonly SolidColorBrush StopAccent = CreateFrozenBrush(59, 130, 246, 255);
    private static readonly SolidColorBrush DotRecording = CreateFrozenBrush(239, 68, 68, 255);
    private static readonly SolidColorBrush DotPaused = CreateFrozenBrush(245, 158, 11, 255);
    private static readonly SolidColorBrush DotReady = CreateFrozenBrush(148, 163, 184, 255);
    private static readonly SolidColorBrush TextPrimary = CreateFrozenBrush(248, 250, 252, 255);
    private static readonly SolidColorBrush TextMuted = CreateFrozenBrush(138, 146, 160, 255);

    private readonly RecordingSessionController _controller;
    private readonly DrawingRectangle _virtualBounds;
    private readonly bool _manageBorderWindow;
    private readonly Func<IntPtr, uint, bool> _setDisplayAffinity;
    private readonly Action<string, string> _errorReporter;

    private readonly Border _barContainer;
    private readonly Border _statusDot;
    private readonly TextBlock _timerTextBlock;
    private readonly WpfButton _startButton;
    private readonly WpfButton _pauseResumeButton;
    private readonly WpfButton _stopButton;
    private readonly WpfButton _cancelButton;
    private readonly DispatcherTimer _uiTimer;

    private RecordingBorderWindow? _borderWindow;
    private HwndSource? _hwndSource;
    private DpiScale _dpiScale = new(1.0, 1.0);
    private bool _hasUserDragged;
    private bool _closingFromCommand;

    public RecordingControlBarWindow(
        RecordingSessionController controller,
        DrawingRectangle virtualBounds,
        bool manageBorderWindow = true,
        Func<IntPtr, uint, bool>? setDisplayAffinity = null,
        Action<string, string>? errorReporter = null)
    {
        ArgumentNullException.ThrowIfNull(controller);
        if (virtualBounds.Width <= 0 || virtualBounds.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(virtualBounds));
        }

        _controller = controller;
        _virtualBounds = virtualBounds;
        _manageBorderWindow = manageBorderWindow;
        _setDisplayAffinity = setDisplayAffinity ?? SetWindowDisplayAffinity;
        _errorReporter = errorReporter ?? ShowErrorDialog;

        Title = "Reticle Recorder";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = System.Windows.Media.Brushes.Transparent;
        SizeToContent = SizeToContent.WidthAndHeight;
        Topmost = true;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;

        _statusDot = new Border
        {
            Width = 10,
            Height = 10,
            CornerRadius = new CornerRadius(5),
            Background = DotReady,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 6, 0),
        };

        _timerTextBlock = new TextBlock
        {
            Text = "00:00",
            Foreground = TextPrimary,
            FontFamily = new System.Windows.Media.FontFamily("Consolas, Segoe UI"),
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 10, 0),
        };

        _startButton = CreateBarButton("\u25CF Start", "Start recording", StartAccent, minWidth: 68);
        _startButton.Click += (_, e) =>
        {
            e.Handled = true;
            TriggerStart();
        };

        _pauseResumeButton = CreateBarButton("\u23F8 Pause", "Pause or resume recording", ButtonNormal, minWidth: 78);
        _pauseResumeButton.Click += (_, e) =>
        {
            e.Handled = true;
            TriggerPauseResume();
        };

        _stopButton = CreateBarButton("\u25A0 Stop", "Stop and preview recording", StopAccent, minWidth: 66);
        _stopButton.Click += (_, e) =>
        {
            e.Handled = true;
            TriggerStop();
        };

        _cancelButton = CreateBarButton("\u2715 Cancel", "Cancel and discard recording", ButtonNormal, minWidth: 70);
        _cancelButton.Click += (_, e) =>
        {
            e.Handled = true;
            TriggerCancel();
        };

        StackPanel row = new()
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };
        row.Children.Add(_statusDot);
        row.Children.Add(_timerTextBlock);
        row.Children.Add(_startButton);
        row.Children.Add(_pauseResumeButton);
        row.Children.Add(_stopButton);
        row.Children.Add(_cancelButton);

        _barContainer = new Border
        {
            Background = PanelBackground,
            BorderBrush = PanelBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 5, 8, 5),
            Child = row,
            SnapsToDevicePixels = true,
        };
        _barContainer.MouseLeftButtonDown += OnBarMouseLeftButtonDown;

        Content = _barContainer;

        _uiTimer = new DispatcherTimer(DispatcherPriority.Render, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(125),
        };
        _uiTimer.Tick += (_, _) => RefreshControls();

        _controller.StateChanged += OnControllerStateChanged;
        SourceInitialized += OnWindowSourceInitialized;
        Loaded += OnWindowLoaded;
        PreviewKeyDown += OnWindowPreviewKeyDown;
        Closed += OnWindowClosed;

        RefreshControls();
    }

    public RecordingCompletionResult? CompletionResult { get; private set; }

    public string? LastErrorMessage { get; private set; }

    public string TimerText => _timerTextBlock.Text;

    public bool IsStartEnabled => _startButton.IsEnabled;

    public bool IsPauseResumeEnabled => _pauseResumeButton.IsEnabled;

    public bool IsStopEnabled => _stopButton.IsEnabled;

    public string PauseResumeLabel => _pauseResumeButton.Content as string ?? string.Empty;

    public DrawingRectangle ComputeTargetPhysicalBounds()
    {
        _dpiScale = VisualTreeHelper.GetDpi(this);
        double scaleX = _dpiScale.DpiScaleX > 0 ? _dpiScale.DpiScaleX : 1.0;
        double scaleY = _dpiScale.DpiScaleY > 0 ? _dpiScale.DpiScaleY : 1.0;

        _barContainer.Measure(new WpfSize(double.PositiveInfinity, double.PositiveInfinity));
        WpfSize desiredDip = _barContainer.DesiredSize;
        double dipWidth = desiredDip.Width > 1 ? desiredDip.Width : 360;
        double dipHeight = desiredDip.Height > 1 ? desiredDip.Height : 42;

        DrawingSize physicalBarSize = new(
            Math.Max(1, (int)Math.Ceiling(dipWidth * scaleX)),
            Math.Max(1, (int)Math.Ceiling(dipHeight * scaleY)));

        DrawingRectangle outerBorderBounds = VirtualScreenGeometry.ComputeOuterBorderBounds(
            _controller.CaptureBounds,
            RecordingBorderWindow.DefaultTotalOuterOffsetPixels);

        DrawingRectangle candidate = VirtualScreenGeometry.ComputeFloatingBarBounds(
            outerBorderBounds,
            physicalBarSize,
            _virtualBounds,
            margin: 10,
            edgePadding: 6);

        if (candidate.IntersectsWith(_controller.CaptureBounds))
        {
            const int margin = 10;
            const int edgePadding = 6;
            int minY = _virtualBounds.Top + edgePadding;
            int maxY = Math.Max(minY, _virtualBounds.Bottom - edgePadding - physicalBarSize.Height);
            int centeredY = Math.Clamp(
                outerBorderBounds.Top + ((outerBorderBounds.Height - physicalBarSize.Height) / 2),
                minY,
                maxY);

            if (outerBorderBounds.Right + margin + physicalBarSize.Width <= _virtualBounds.Right - edgePadding)
            {
                return new DrawingRectangle(
                    outerBorderBounds.Right + margin,
                    centeredY,
                    physicalBarSize.Width,
                    physicalBarSize.Height);
            }

            if (outerBorderBounds.Left - margin - physicalBarSize.Width >= _virtualBounds.Left + edgePadding)
            {
                return new DrawingRectangle(
                    outerBorderBounds.Left - margin - physicalBarSize.Width,
                    centeredY,
                    physicalBarSize.Width,
                    physicalBarSize.Height);
            }
        }

        return candidate;
    }

    public void TriggerStart()
    {
        if (_controller.State != RecordingSessionState.Ready)
        {
            return;
        }

        try
        {
            _controller.Start();
            LastErrorMessage = null;
            _uiTimer.Start();
            RefreshControls();
        }
        catch (Exception ex)
        {
            _uiTimer.Stop();
            LastErrorMessage = ex.Message;
            CancelControllerSafe();
            RefreshControls();
            _errorReporter("Reticle Recorder", $"Unable to start screen recording: {ex.Message}");
            _closingFromCommand = true;
            CloseIfLoaded();
        }
    }

    public void TriggerPauseResume()
    {
        try
        {
            if (_controller.State == RecordingSessionState.Recording)
            {
                _controller.Pause();
            }
            else if (_controller.State == RecordingSessionState.Paused)
            {
                _controller.Resume();
            }
        }
        catch (Exception ex)
        {
            LastErrorMessage = ex.Message;
            _errorReporter("Reticle Recorder", $"Unable to update recording state: {ex.Message}");
        }

        RefreshControls();
    }

    public void TriggerStop()
    {
        if (_controller.State is not RecordingSessionState.Recording and not RecordingSessionState.Paused)
        {
            return;
        }

        _uiTimer.Stop();
        try
        {
            CompletionResult = _controller.Stop();
            LastErrorMessage = null;
        }
        catch (Exception ex)
        {
            CompletionResult = null;
            LastErrorMessage = ex.Message;
            CancelControllerSafe();
            _errorReporter("Reticle Recorder", $"Unable to finalize screen recording: {ex.Message}");
        }

        RefreshControls();

        _closingFromCommand = true;
        CloseIfLoaded();
    }

    public void TriggerCancel()
    {
        _uiTimer.Stop();
        CancelControllerSafe();
        CompletionResult = null;
        RefreshControls();

        _closingFromCommand = true;
        CloseIfLoaded();
    }

    private void OnWindowSourceInitialized(object? sender, EventArgs e)
    {
        IntPtr handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero)
        {
            _hwndSource = HwndSource.FromHwnd(handle);
            _hwndSource?.AddHook(WndProc);
            ApplyToolWindowStyle(handle);
            _ = _setDisplayAffinity(handle, WdaExcludeFromCapture);
        }

        PositionOutsideCaptureArea();
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        PositionOutsideCaptureArea();

        if (_manageBorderWindow && _borderWindow is null)
        {
            _borderWindow = new RecordingBorderWindow(_controller.CaptureBounds, _setDisplayAffinity);
            _borderWindow.UpdateSessionState(_controller.State);
            _borderWindow.Show();
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _uiTimer.Stop();
        _controller.StateChanged -= OnControllerStateChanged;

        if (!_closingFromCommand
            && _controller.State is RecordingSessionState.Ready or RecordingSessionState.Recording or RecordingSessionState.Paused)
        {
            CancelControllerSafe();
        }

        if (_borderWindow is not null)
        {
            _borderWindow.Close();
            _borderWindow = null;
        }

        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmDpiChanged && !_hasUserDragged)
        {
            handled = true;
            PositionOutsideCaptureArea();
        }

        return IntPtr.Zero;
    }

    private void PositionOutsideCaptureArea()
    {
        DrawingRectangle target = ComputeTargetPhysicalBounds();
        double scaleX = _dpiScale.DpiScaleX > 0 ? _dpiScale.DpiScaleX : 1.0;
        double scaleY = _dpiScale.DpiScaleY > 0 ? _dpiScale.DpiScaleY : 1.0;

        Left = target.Left / scaleX;
        Top = target.Top / scaleY;

        if (_hwndSource is { Handle: var handle } && handle != IntPtr.Zero)
        {
            SetWindowPos(
                handle,
                HwndTopmost,
                target.Left,
                target.Top,
                target.Width,
                target.Height,
                SwpNoActivate | SwpNoOwnerZOrder);
        }
    }

    private void OnControllerStateChanged(object? sender, RecordingSessionState state)
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(new Action(RefreshControls));
            return;
        }

        RefreshControls();
    }

    private void RefreshControls()
    {
        RecordingSessionState state = _controller.State;
        _timerTextBlock.Text = _controller.FormattedElapsed;

        _statusDot.Background = state switch
        {
            RecordingSessionState.Recording => DotRecording,
            RecordingSessionState.Paused => DotPaused,
            _ => DotReady,
        };

        bool isReady = state == RecordingSessionState.Ready;
        bool isActive = state is RecordingSessionState.Recording or RecordingSessionState.Paused;

        ApplyButtonState(_startButton, isReady, StartAccent);
        _pauseResumeButton.Content = state == RecordingSessionState.Paused ? "\u25B6 Resume" : "\u23F8 Pause";
        ApplyButtonState(_pauseResumeButton, isActive, ButtonNormal);
        ApplyButtonState(_stopButton, isActive, StopAccent);
        ApplyButtonState(
            _cancelButton,
            state is RecordingSessionState.Ready or RecordingSessionState.Recording or RecordingSessionState.Paused,
            ButtonNormal);

        _borderWindow?.UpdateSessionState(state);
    }

    private void OnBarMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && !IsDescendantOfButton(e.OriginalSource as DependencyObject))
        {
            _hasUserDragged = true;
            DragMove();
        }
    }

    private void OnWindowPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _controller.State == RecordingSessionState.Ready)
        {
            e.Handled = true;
            TriggerCancel();
        }
    }

    private void CloseIfLoaded()
    {
        if (IsVisible)
        {
            Close();
        }
    }

    private void CancelControllerSafe()
    {
        try
        {
            _controller.Cancel();
        }
        catch
        {
        }
    }

    private void ShowErrorDialog(string title, string message)
    {
        System.Windows.MessageBox.Show(
            this,
            message,
            title,
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }

    private static bool IsDescendantOfButton(DependencyObject? element)
    {
        DependencyObject? current = element;
        while (current is not null)
        {
            if (current is WpfButton)
            {
                return true;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return false;
    }

    private static WpfButton CreateBarButton(
        string label,
        string tooltip,
        SolidColorBrush activeBackground,
        double minWidth)
    {
        return new WpfButton
        {
            Content = label,
            ToolTip = tooltip,
            MinWidth = minWidth,
            Height = 28,
            Margin = new Thickness(3, 0, 3, 0),
            Padding = new Thickness(8, 2, 8, 2),
            Background = activeBackground,
            Foreground = TextPrimary,
            BorderBrush = PanelBorder,
            BorderThickness = new Thickness(1),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Focusable = false,
            Cursor = WpfCursors.Hand,
        };
    }

    private static void ApplyButtonState(WpfButton button, bool enabled, SolidColorBrush enabledBrush)
    {
        button.IsEnabled = enabled;
        button.Background = enabled ? enabledBrush : ButtonDisabled;
        button.Foreground = enabled ? TextPrimary : TextMuted;
        button.Cursor = enabled ? WpfCursors.Hand : WpfCursors.Arrow;
    }

    private static void ApplyToolWindowStyle(IntPtr hwnd)
    {
        long current = GetWindowLongPtrCompat(hwnd, GwlExStyle).ToInt64();
        SetWindowLongPtrCompat(hwnd, GwlExStyle, new IntPtr(current | WsExToolWindow));
    }

    private static IntPtr GetWindowLongPtrCompat(IntPtr hWnd, int nIndex)
    {
        return IntPtr.Size == 8
            ? GetWindowLongPtr64(hWnd, nIndex)
            : new IntPtr(GetWindowLong32(hWnd, nIndex));
    }

    private static IntPtr SetWindowLongPtrCompat(IntPtr hWnd, int nIndex, IntPtr dwNewLong)
    {
        return IntPtr.Size == 8
            ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong)
            : new IntPtr(SetWindowLong32(hWnd, nIndex, dwNewLong.ToInt32()));
    }

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b, byte a)
    {
        SolidColorBrush brush = new(MediaColor.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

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
}
