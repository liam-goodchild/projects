using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Reticle.Core.Capture;
using Reticle.Core.Video;
using DrawingRectangle = System.Drawing.Rectangle;
using MediaColor = System.Windows.Media.Color;

namespace Reticle.App.Recording;

public sealed class RecordingBorderWindow : Window
{
    public const uint WdaExcludeFromCapture = 0x00000011;
    public const int DefaultStrokeThicknessPixels = 3;
    public const int DefaultInnerGapPixels = 1;
    public const int DefaultTotalOuterOffsetPixels = DefaultStrokeThicknessPixels + DefaultInnerGapPixels;

    private const int WmDpiChanged = 0x02E0;
    private const int GwlExStyle = -20;
    private const long WsExTransparent = 0x00000020L;
    private const long WsExToolWindow = 0x00000080L;
    private const long WsExNoActivate = 0x08000000L;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoOwnerZOrder = 0x0200;
    private static readonly IntPtr HwndTopmost = new(-1);

    private static readonly SolidColorBrush RecordingBrush = CreateFrozenBrush(239, 68, 68, 245);
    private static readonly SolidColorBrush PausedBrush = CreateFrozenBrush(245, 158, 11, 245);
    private static readonly SolidColorBrush ReadyBrush = CreateFrozenBrush(59, 130, 246, 235);

    private readonly Func<IntPtr, uint, bool> _setDisplayAffinity;
    private readonly Border _outerFrame;
    private HwndSource? _hwndSource;
    private DpiScale _dpiScale = new(1.0, 1.0);

    public RecordingBorderWindow(
        DrawingRectangle captureRegion,
        Func<IntPtr, uint, bool>? setDisplayAffinity = null)
    {
        if (captureRegion.Width <= 0 || captureRegion.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(captureRegion));
        }

        CaptureRegion = captureRegion;
        OuterPhysicalBounds = VirtualScreenGeometry.ComputeOuterBorderBounds(
            captureRegion,
            DefaultTotalOuterOffsetPixels);
        InnerTransparentBounds = new DrawingRectangle(
            OuterPhysicalBounds.Left + DefaultStrokeThicknessPixels,
            OuterPhysicalBounds.Top + DefaultStrokeThicknessPixels,
            OuterPhysicalBounds.Width - (DefaultStrokeThicknessPixels * 2),
            OuterPhysicalBounds.Height - (DefaultStrokeThicknessPixels * 2));

        _setDisplayAffinity = setDisplayAffinity ?? SetWindowDisplayAffinity;

        Title = "Reticle Recording Frame";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = System.Windows.Media.Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        IsHitTestVisible = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SnapsToDevicePixels = true;

        Left = OuterPhysicalBounds.Left;
        Top = OuterPhysicalBounds.Top;
        Width = OuterPhysicalBounds.Width;
        Height = OuterPhysicalBounds.Height;

        _outerFrame = new Border
        {
            Background = System.Windows.Media.Brushes.Transparent,
            BorderBrush = ReadyBrush,
            BorderThickness = new Thickness(DefaultStrokeThicknessPixels),
            IsHitTestVisible = false,
            SnapsToDevicePixels = true,
            UseLayoutRounding = false,
        };

        Content = _outerFrame;

        SourceInitialized += OnWindowSourceInitialized;
        Loaded += OnWindowLoaded;
        Closed += OnWindowClosed;
    }

    public DrawingRectangle CaptureRegion { get; }

    public DrawingRectangle OuterPhysicalBounds { get; }

    public DrawingRectangle InnerTransparentBounds { get; }

    public void UpdateSessionState(RecordingSessionState state)
    {
        _outerFrame.BorderBrush = state switch
        {
            RecordingSessionState.Recording => RecordingBrush,
            RecordingSessionState.Paused => PausedBrush,
            _ => ReadyBrush,
        };
    }

    private void OnWindowSourceInitialized(object? sender, EventArgs e)
    {
        IntPtr handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero)
        {
            _hwndSource = HwndSource.FromHwnd(handle);
            _hwndSource?.AddHook(WndProc);
            ApplyExtendedWindowStyle(handle);
            _ = _setDisplayAffinity(handle, WdaExcludeFromCapture);
        }

        SyncPhysicalWindowBounds();
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        SyncPhysicalWindowBounds();
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmDpiChanged)
        {
            handled = true;
            SyncPhysicalWindowBounds();
        }

        return IntPtr.Zero;
    }

    private void SyncPhysicalWindowBounds()
    {
        _dpiScale = VisualTreeHelper.GetDpi(this);
        double scaleX = _dpiScale.DpiScaleX > 0 ? _dpiScale.DpiScaleX : 1.0;
        double scaleY = _dpiScale.DpiScaleY > 0 ? _dpiScale.DpiScaleY : 1.0;

        Width = OuterPhysicalBounds.Width / scaleX;
        Height = OuterPhysicalBounds.Height / scaleY;

        double strokeDipX = DefaultStrokeThicknessPixels / scaleX;
        double strokeDipY = DefaultStrokeThicknessPixels / scaleY;
        _outerFrame.BorderThickness = new Thickness(strokeDipX, strokeDipY, strokeDipX, strokeDipY);

        if (_hwndSource is { Handle: var handle } && handle != IntPtr.Zero)
        {
            SetWindowPos(
                handle,
                HwndTopmost,
                OuterPhysicalBounds.Left,
                OuterPhysicalBounds.Top,
                OuterPhysicalBounds.Width,
                OuterPhysicalBounds.Height,
                SwpNoActivate | SwpNoOwnerZOrder);
        }
    }

    private static void ApplyExtendedWindowStyle(IntPtr hwnd)
    {
        long current = GetWindowLongPtrCompat(hwnd, GwlExStyle).ToInt64();
        long updated = current | WsExTransparent | WsExToolWindow | WsExNoActivate;
        SetWindowLongPtrCompat(hwnd, GwlExStyle, new IntPtr(updated));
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
