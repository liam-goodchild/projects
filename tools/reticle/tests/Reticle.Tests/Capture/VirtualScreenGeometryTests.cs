using System.Drawing;
using System.Runtime.InteropServices;
using Reticle.Core.Capture;
using Reticle.Core.Config;
using Xunit;

namespace Reticle.Tests.Capture;

public sealed class VirtualScreenGeometryTests
{
    private static readonly Rectangle MultiMonitorBounds = new(-1920, -200, 3840, 1280);

    [Fact]
    public void GetVirtualScreenBounds_ReturnsNonEmptyPhysicalDesktopRectangle()
    {
        Rectangle bounds = VirtualScreenGeometry.GetVirtualScreenBounds();

        Assert.True(bounds.Width > 0);
        Assert.True(bounds.Height > 0);
    }

    [Fact]
    public void CreateDragSelection_NormalizesReverseDragsAndClampsToVirtualBounds()
    {
        Rectangle reversed = VirtualScreenGeometry.CreateDragSelection(
            new Point(400, 500),
            new Point(-300, -50),
            MultiMonitorBounds);

        Assert.Equal(new Rectangle(-300, -50, 700, 550), reversed);

        Rectangle clampedOutOfBounds = VirtualScreenGeometry.CreateDragSelection(
            new Point(-2500, -500),
            new Point(2500, 1500),
            MultiMonitorBounds);

        Assert.Equal(MultiMonitorBounds, clampedOutOfBounds);
    }

    [Fact]
    public void ClampSelection_AndSavedSelectionRoundTrip_PreserveDimensionsInsideVirtualBounds()
    {
        SavedSelectionBounds offscreenSaved = new(1700, 900, 500, 300);
        Rectangle? restored = VirtualScreenGeometry.RestoreSavedSelection(offscreenSaved, MultiMonitorBounds);

        Assert.NotNull(restored);
        Assert.Equal(new Rectangle(1420, 780, 500, 300), restored.Value);

        SavedSelectionBounds oversized = new(-5000, -5000, 9000, 4000);
        Rectangle? shrunk = VirtualScreenGeometry.RestoreSavedSelection(oversized, MultiMonitorBounds);
        Assert.Equal(MultiMonitorBounds, shrunk);

        Assert.Null(VirtualScreenGeometry.RestoreSavedSelection(null, MultiMonitorBounds));
        Assert.Null(VirtualScreenGeometry.RestoreSavedSelection(new SavedSelectionBounds(0, 0, 0, 50), MultiMonitorBounds));

        SavedSelectionBounds serialized = VirtualScreenGeometry.ToSavedSelection(restored.Value);
        Assert.Equal(new SavedSelectionBounds(1420, 780, 500, 300), serialized);
    }

    [Fact]
    public void MoveSelection_TranslatesAndSlidesAlongNegativeAndPositiveVirtualEdges()
    {
        Rectangle initial = new(-200, 100, 400, 250);

        Rectangle moved = VirtualScreenGeometry.MoveSelection(initial, new Point(150, -50), MultiMonitorBounds);
        Assert.Equal(new Rectangle(-50, 50, 400, 250), moved);

        Rectangle clampedTopLeft = VirtualScreenGeometry.MoveSelection(initial, new Point(-5000, -5000), MultiMonitorBounds);
        Assert.Equal(new Rectangle(MultiMonitorBounds.Left, MultiMonitorBounds.Top, 400, 250), clampedTopLeft);

        Rectangle clampedBottomRight = VirtualScreenGeometry.MoveSelection(initial, new Point(5000, 5000), MultiMonitorBounds);
        Assert.Equal(
            new Rectangle(MultiMonitorBounds.Right - 400, MultiMonitorBounds.Bottom - 250, 400, 250),
            clampedBottomRight);
    }

    [Theory]
    [InlineData(SelectionHandle.TopLeft, -20, -30, 80, 70, 220, 180)]
    [InlineData(SelectionHandle.Top, 15, -25, 100, 75, 200, 175)]
    [InlineData(SelectionHandle.TopRight, 40, -10, 100, 90, 240, 160)]
    [InlineData(SelectionHandle.Right, 35, 20, 100, 100, 235, 150)]
    [InlineData(SelectionHandle.BottomRight, 50, 45, 100, 100, 250, 195)]
    [InlineData(SelectionHandle.Bottom, -15, 30, 100, 100, 200, 180)]
    [InlineData(SelectionHandle.BottomLeft, -40, 25, 60, 100, 240, 175)]
    [InlineData(SelectionHandle.Left, -25, 10, 75, 100, 225, 150)]
    public void ResizeSelection_AdjustsExpectedEdgesForAllEightHandles(
        SelectionHandle handle,
        int dx,
        int dy,
        int expectedX,
        int expectedY,
        int expectedWidth,
        int expectedHeight)
    {
        Rectangle initial = new(100, 100, 200, 150);

        Rectangle resized = VirtualScreenGeometry.ResizeSelection(
            initial,
            handle,
            new Point(dx, dy),
            MultiMonitorBounds,
            minSize: 10);

        Assert.Equal(new Rectangle(expectedX, expectedY, expectedWidth, expectedHeight), resized);
    }

    [Fact]
    public void ResizeSelection_AndHitTest_EnforceMinSizeVirtualBoundsAndHandleHitZones()
    {
        Rectangle initial = new(100, 100, 80, 60);

        Assert.Equal(SelectionHandle.TopLeft, VirtualScreenGeometry.HitTest(initial, new Point(100, 100)));
        Assert.Equal(SelectionHandle.Top, VirtualScreenGeometry.HitTest(initial, new Point(140, 100)));
        Assert.Equal(SelectionHandle.TopRight, VirtualScreenGeometry.HitTest(initial, new Point(180, 100)));
        Assert.Equal(SelectionHandle.Right, VirtualScreenGeometry.HitTest(initial, new Point(180, 130)));
        Assert.Equal(SelectionHandle.BottomRight, VirtualScreenGeometry.HitTest(initial, new Point(180, 160)));
        Assert.Equal(SelectionHandle.Bottom, VirtualScreenGeometry.HitTest(initial, new Point(140, 160)));
        Assert.Equal(SelectionHandle.BottomLeft, VirtualScreenGeometry.HitTest(initial, new Point(100, 160)));
        Assert.Equal(SelectionHandle.Left, VirtualScreenGeometry.HitTest(initial, new Point(100, 130)));
        Assert.Equal(SelectionHandle.Move, VirtualScreenGeometry.HitTest(initial, new Point(140, 130)));
        Assert.Equal(SelectionHandle.None, VirtualScreenGeometry.HitTest(initial, new Point(50, 50)));

        Rectangle minClamped = VirtualScreenGeometry.ResizeSelection(
            initial,
            SelectionHandle.TopLeft,
            new Point(500, 500),
            MultiMonitorBounds,
            minSize: 12);

        Assert.Equal(new Rectangle(168, 148, 12, 12), minClamped);

        Rectangle edgeClamped = VirtualScreenGeometry.ResizeSelection(
            initial,
            SelectionHandle.BottomRight,
            new Point(9000, 9000),
            MultiMonitorBounds,
            minSize: 12);

        Assert.Equal(
            new Rectangle(100, 100, MultiMonitorBounds.Right - 100, MultiMonitorBounds.Bottom - 100),
            edgeClamped);
    }

    [Fact]
    public void ComputeToolbarLayout_AutoFlipsAroundEdgesAndAvoidsFullscreenOverlap()
    {
        Size annotationSize = new(38, 280);
        Size actionSize = new(220, 38);
        Size badgeSize = new(92, 24);

        Rectangle centered = new(100, 100, 500, 350);
        DockedToolbarLayout normalLayout = VirtualScreenGeometry.ComputeToolbarLayout(
            centered,
            annotationSize,
            actionSize,
            MultiMonitorBounds);

        Assert.True(normalLayout.AnnotationToolbarBounds.Left > centered.Right);
        Assert.True(normalLayout.ActionToolbarBounds.Top > centered.Bottom);
        Assert.False(normalLayout.AnnotationToolbarBounds.IntersectsWith(normalLayout.ActionToolbarBounds));

        Rectangle badgeNormal = VirtualScreenGeometry.ComputeDimensionBadgeBounds(centered, badgeSize, MultiMonitorBounds);
        Assert.True(badgeNormal.Bottom <= centered.Top);

        Rectangle nearBottomRight = new(MultiMonitorBounds.Right - 420, MultiMonitorBounds.Bottom - 320, 405, 305);
        DockedToolbarLayout flippedLayout = VirtualScreenGeometry.ComputeToolbarLayout(
            nearBottomRight,
            annotationSize,
            actionSize,
            MultiMonitorBounds);

        Assert.True(flippedLayout.AnnotationToolbarBounds.Right <= nearBottomRight.Left);
        Assert.True(flippedLayout.ActionToolbarBounds.Bottom <= nearBottomRight.Top);
        Assert.True(MultiMonitorBounds.Contains(flippedLayout.AnnotationToolbarBounds));
        Assert.True(MultiMonitorBounds.Contains(flippedLayout.ActionToolbarBounds));

        DockedToolbarLayout fullscreenLayout = VirtualScreenGeometry.ComputeToolbarLayout(
            MultiMonitorBounds,
            annotationSize,
            actionSize,
            MultiMonitorBounds);

        Assert.True(MultiMonitorBounds.Contains(fullscreenLayout.AnnotationToolbarBounds));
        Assert.True(MultiMonitorBounds.Contains(fullscreenLayout.ActionToolbarBounds));
        Assert.False(fullscreenLayout.AnnotationToolbarBounds.IntersectsWith(fullscreenLayout.ActionToolbarBounds));

        Rectangle badgeFullscreen = VirtualScreenGeometry.ComputeDimensionBadgeBounds(
            MultiMonitorBounds,
            badgeSize,
            MultiMonitorBounds);
        Assert.True(MultiMonitorBounds.Contains(badgeFullscreen));
        Assert.True(badgeFullscreen.Top >= MultiMonitorBounds.Top);

        Rectangle outerBorder = VirtualScreenGeometry.ComputeOuterBorderBounds(centered, borderThickness: 3);
        Assert.Equal(new Rectangle(97, 97, 506, 356), outerBorder);
    }

    [Fact]
    public void ScreenBitmapCapturer_CapturesSubRegionAndCompositesCursorWithHotspotOffset()
    {
        using Bitmap fakeDesktop = new(400, 300);
        using (Graphics g = Graphics.FromImage(fakeDesktop))
        {
            g.Clear(Color.FromArgb(255, 20, 40, 80));
            using SolidBrush highlight = new(Color.FromArgb(255, 10, 200, 90));
            g.FillRectangle(highlight, 150, 120, 80, 60);
        }

        using Bitmap cursorBitmap = new(16, 16);
        using (Graphics cg = Graphics.FromImage(cursorBitmap))
        {
            cg.Clear(Color.Transparent);
            using SolidBrush cursorBrush = new(Color.FromArgb(255, 255, 20, 20));
            cg.FillRectangle(cursorBrush, 0, 0, 12, 12);
        }

        IntPtr rawCursorIcon = cursorBitmap.GetHicon();
        try
        {
            Rectangle virtualBounds = new(-100, -50, 400, 300);
            FakeWin32CaptureApi fakeNative = new(
                virtualBounds,
                fakeDesktop,
                cursorVisible: true,
                cursorScreenPos: new Point(70, 90),
                cursorHotspot: new Point(4, 6),
                cursorIconHandle: rawCursorIcon);

            ScreenBitmapCapturer capturer = new(fakeNative);
            Rectangle subRegion = new(50, 70, 80, 60);

            using Bitmap withoutCursor = capturer.CaptureRegion(subRegion, captureCursor: false);
            Assert.Equal(80, withoutCursor.Width);
            Assert.Equal(60, withoutCursor.Height);
            Assert.Equal(Color.FromArgb(255, 10, 200, 90), withoutCursor.GetPixel(10, 10));
            Assert.Equal(Color.FromArgb(255, 10, 200, 90), withoutCursor.GetPixel(20, 18));

            using Bitmap withCursor = capturer.CaptureRegion(subRegion, captureCursor: true);
            Assert.Equal(Color.FromArgb(255, 255, 20, 20), withCursor.GetPixel(20, 18));
            Assert.Equal(Color.FromArgb(255, 10, 200, 90), withCursor.GetPixel(60, 50));
            Assert.Equal(1, fakeNative.ReleasedCursors);

            using Bitmap fullDesktop = capturer.CaptureVirtualScreen(captureCursor: false);
            Assert.Equal(400, fullDesktop.Width);
            Assert.Equal(300, fullDesktop.Height);
            Assert.Equal(Color.FromArgb(255, 20, 40, 80), fullDesktop.GetPixel(5, 5));

            using Bitmap cropped = capturer.CropFromVirtualScreen(fullDesktop, virtualBounds, subRegion);
            Assert.Equal(80, cropped.Width);
            Assert.Equal(60, cropped.Height);
            Assert.Equal(Color.FromArgb(255, 10, 200, 90), cropped.GetPixel(10, 10));
        }
        finally
        {
            DestroyIcon(rawCursorIcon);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private sealed class FakeWin32CaptureApi : IWin32CaptureApi
    {
        private const int Srccopy = 0x00CC0020;
        private const uint DiNormal = 0x0003;

        private readonly Rectangle _virtualBounds;
        private readonly Bitmap _desktopBitmap;
        private readonly bool _cursorVisible;
        private readonly Point _cursorScreenPos;
        private readonly Point _cursorHotspot;
        private readonly IntPtr _cursorIconHandle;

        public FakeWin32CaptureApi(
            Rectangle virtualBounds,
            Bitmap desktopBitmap,
            bool cursorVisible,
            Point cursorScreenPos,
            Point cursorHotspot,
            IntPtr cursorIconHandle)
        {
            _virtualBounds = virtualBounds;
            _desktopBitmap = desktopBitmap;
            _cursorVisible = cursorVisible;
            _cursorScreenPos = cursorScreenPos;
            _cursorHotspot = cursorHotspot;
            _cursorIconHandle = cursorIconHandle;
        }

        public int ReleasedCursors { get; private set; }

        public Rectangle GetVirtualScreenBounds() => _virtualBounds;

        public void CopyFromScreen(IntPtr destinationHdc, int width, int height, int sourceX, int sourceY)
        {
            int localX = sourceX - _virtualBounds.Left;
            int localY = sourceY - _virtualBounds.Top;

            IntPtr sourceDc = CreateCompatibleDC(destinationHdc);
            IntPtr hBitmap = _desktopBitmap.GetHbitmap();
            IntPtr previousObj = SelectObject(sourceDc, hBitmap);
            try
            {
                BitBlt(destinationHdc, 0, 0, width, height, sourceDc, localX, localY, Srccopy);
            }
            finally
            {
                SelectObject(sourceDc, previousObj);
                DeleteObject(hBitmap);
                DeleteDC(sourceDc);
            }
        }

        public bool TryGetVisibleCursor(out CursorCaptureInfo cursorInfo)
        {
            if (!_cursorVisible || _cursorIconHandle == IntPtr.Zero)
            {
                cursorInfo = default;
                return false;
            }

            cursorInfo = new CursorCaptureInfo(_cursorIconHandle, _cursorScreenPos, _cursorHotspot, false);
            return true;
        }

        public bool DrawIcon(IntPtr destinationHdc, int x, int y, IntPtr iconHandle)
        {
            return DrawIconEx(destinationHdc, x, y, iconHandle, 0, 0, 0, IntPtr.Zero, DiNormal);
        }

        public void ReleaseCursor(CursorCaptureInfo cursorInfo)
        {
            ReleasedCursors++;
        }

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);

        [DllImport("gdi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteObject(IntPtr ho);

        [DllImport("gdi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool BitBlt(
            IntPtr hdcDest,
            int xDest,
            int yDest,
            int width,
            int height,
            IntPtr hdcSrc,
            int xSrc,
            int ySrc,
            int rop);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DrawIconEx(
            IntPtr hdc,
            int xLeft,
            int yTop,
            IntPtr hIcon,
            int cxWidth,
            int cyWidth,
            uint istepIfAniCur,
            IntPtr hbrFlickerFreeDraw,
            uint diFlags);
    }
}
