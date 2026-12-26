using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Reticle.Core.Capture;

public readonly record struct CursorCaptureInfo(
    IntPtr IconHandle,
    Point ScreenPosition,
    Point Hotspot,
    bool DestroyHandleOnComplete);

public interface IWin32CaptureApi
{
    Rectangle GetVirtualScreenBounds();

    void CopyFromScreen(IntPtr destinationHdc, int width, int height, int sourceX, int sourceY);

    bool TryGetVisibleCursor(out CursorCaptureInfo cursorInfo);

    bool DrawIcon(IntPtr destinationHdc, int x, int y, IntPtr iconHandle);

    void ReleaseCursor(CursorCaptureInfo cursorInfo);
}

public interface IScreenBitmapCapturer
{
    Rectangle GetVirtualScreenBounds();

    Bitmap CaptureVirtualScreen(bool captureCursor = false);

    Bitmap CaptureRegion(Rectangle physicalRegion, bool captureCursor = false);

    void CaptureRegionInto(Bitmap targetBitmap, Rectangle physicalRegion, bool captureCursor = false);

    Bitmap CropFromVirtualScreen(Bitmap virtualScreenBitmap, Rectangle virtualBounds, Rectangle physicalSelection);
}

public sealed class ScreenBitmapCapturer : IScreenBitmapCapturer
{
    private readonly IWin32CaptureApi _nativeApi;

    public ScreenBitmapCapturer(IWin32CaptureApi? nativeApi = null)
    {
        _nativeApi = nativeApi ?? Win32CaptureApi.Instance;
    }

    public Rectangle GetVirtualScreenBounds() => _nativeApi.GetVirtualScreenBounds();

    public Bitmap CaptureVirtualScreen(bool captureCursor = false)
    {
        Rectangle virtualBounds = _nativeApi.GetVirtualScreenBounds();
        return CaptureRegion(virtualBounds, captureCursor);
    }

    public Bitmap CaptureRegion(Rectangle physicalRegion, bool captureCursor = false)
    {
        if (physicalRegion.Width <= 0 || physicalRegion.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(physicalRegion));
        }

        Bitmap bitmap = new(physicalRegion.Width, physicalRegion.Height, PixelFormat.Format32bppRgb);
        try
        {
            CaptureRegionInto(bitmap, physicalRegion, captureCursor);
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    public void CaptureRegionInto(Bitmap targetBitmap, Rectangle physicalRegion, bool captureCursor = false)
    {
        ArgumentNullException.ThrowIfNull(targetBitmap);
        if (physicalRegion.Width <= 0 || physicalRegion.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(physicalRegion));
        }

        int copyWidth = Math.Min(targetBitmap.Width, physicalRegion.Width);
        int copyHeight = Math.Min(targetBitmap.Height, physicalRegion.Height);

        using Graphics graphics = Graphics.FromImage(targetBitmap);
        IntPtr destinationHdc = graphics.GetHdc();
        try
        {
            _nativeApi.CopyFromScreen(destinationHdc, copyWidth, copyHeight, physicalRegion.Left, physicalRegion.Top);

            if (captureCursor && _nativeApi.TryGetVisibleCursor(out CursorCaptureInfo cursorInfo))
            {
                try
                {
                    Point drawLocation = VirtualScreenGeometry.ComputeCursorDrawLocation(
                        cursorInfo.ScreenPosition,
                        cursorInfo.Hotspot,
                        physicalRegion);

                    _nativeApi.DrawIcon(destinationHdc, drawLocation.X, drawLocation.Y, cursorInfo.IconHandle);
                }
                finally
                {
                    _nativeApi.ReleaseCursor(cursorInfo);
                }
            }
        }
        finally
        {
            graphics.ReleaseHdc(destinationHdc);
        }
    }

    public Bitmap CropFromVirtualScreen(
        Bitmap virtualScreenBitmap,
        Rectangle virtualBounds,
        Rectangle physicalSelection)
    {
        ArgumentNullException.ThrowIfNull(virtualScreenBitmap);

        Rectangle cropBounds = VirtualScreenGeometry.ToVirtualBitmapCropRectangle(physicalSelection, virtualBounds);
        int safeLeft = Math.Clamp(cropBounds.Left, 0, Math.Max(0, virtualScreenBitmap.Width - 1));
        int safeTop = Math.Clamp(cropBounds.Top, 0, Math.Max(0, virtualScreenBitmap.Height - 1));
        int safeWidth = Math.Clamp(cropBounds.Width, 1, virtualScreenBitmap.Width - safeLeft);
        int safeHeight = Math.Clamp(cropBounds.Height, 1, virtualScreenBitmap.Height - safeTop);

        return virtualScreenBitmap.Clone(
            new Rectangle(safeLeft, safeTop, safeWidth, safeHeight),
            PixelFormat.Format32bppRgb);
    }

    private sealed class Win32CaptureApi : IWin32CaptureApi
    {
        private const int Srccopy = 0x00CC0020;
        private const int CursorShowing = 0x00000001;
        private const uint DiNormal = 0x0003;

        public static readonly Win32CaptureApi Instance = new();

        public Rectangle GetVirtualScreenBounds() => VirtualScreenGeometry.GetVirtualScreenBounds();

        public void CopyFromScreen(IntPtr destinationHdc, int width, int height, int sourceX, int sourceY)
        {
            IntPtr desktopHdc = GetDC(IntPtr.Zero);
            if (desktopHdc == IntPtr.Zero)
            {
                throw new InvalidOperationException("Failed to acquire desktop device context.");
            }

            try
            {
                if (!BitBlt(destinationHdc, 0, 0, width, height, desktopHdc, sourceX, sourceY, Srccopy))
                {
                    int error = Marshal.GetLastWin32Error();
                    throw new InvalidOperationException($"BitBlt failed with Win32 error {error}.");
                }
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, desktopHdc);
            }
        }

        public bool TryGetVisibleCursor(out CursorCaptureInfo cursorInfo)
        {
            NativeCursorInfo pci = new()
            {
                cbSize = Marshal.SizeOf<NativeCursorInfo>(),
            };

            if (!GetCursorInfo(ref pci) || (pci.flags & CursorShowing) == 0 || pci.hCursor == IntPtr.Zero)
            {
                cursorInfo = default;
                return false;
            }

            IntPtr copiedIcon = CopyIcon(pci.hCursor);
            IntPtr effectiveHandle = copiedIcon != IntPtr.Zero ? copiedIcon : pci.hCursor;
            bool ownsHandle = copiedIcon != IntPtr.Zero;

            Point hotspot = Point.Empty;
            if (GetIconInfo(effectiveHandle, out NativeIconInfo iconInfo))
            {
                hotspot = new Point(iconInfo.xHotspot, iconInfo.yHotspot);
                if (iconInfo.hbmMask != IntPtr.Zero)
                {
                    DeleteObject(iconInfo.hbmMask);
                }

                if (iconInfo.hbmColor != IntPtr.Zero)
                {
                    DeleteObject(iconInfo.hbmColor);
                }
            }

            cursorInfo = new CursorCaptureInfo(
                effectiveHandle,
                new Point(pci.ptScreenPos.x, pci.ptScreenPos.y),
                hotspot,
                ownsHandle);
            return true;
        }

        public bool DrawIcon(IntPtr destinationHdc, int x, int y, IntPtr iconHandle)
        {
            return DrawIconEx(destinationHdc, x, y, iconHandle, 0, 0, 0, IntPtr.Zero, DiNormal);
        }

        public void ReleaseCursor(CursorCaptureInfo cursorInfo)
        {
            if (cursorInfo.DestroyHandleOnComplete && cursorInfo.IconHandle != IntPtr.Zero)
            {
                DestroyIcon(cursorInfo.IconHandle);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint
        {
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeCursorInfo
        {
            public int cbSize;
            public int flags;
            public IntPtr hCursor;
            public NativePoint ptScreenPos;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeIconInfo
        {
            [MarshalAs(UnmanagedType.Bool)]
            public bool fIcon;
            public int xHotspot;
            public int yHotspot;
            public IntPtr hbmMask;
            public IntPtr hbmColor;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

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
        private static extern bool GetCursorInfo(ref NativeCursorInfo pci);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr CopyIcon(IntPtr hIcon);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetIconInfo(IntPtr hIcon, out NativeIconInfo piconinfo);

        [DllImport("gdi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteObject(IntPtr hObject);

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

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DestroyIcon(IntPtr hIcon);
    }
}
