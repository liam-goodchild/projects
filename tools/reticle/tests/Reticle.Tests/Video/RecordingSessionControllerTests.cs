using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using Reticle.App.Recording;
using Reticle.Core.Capture;
using Reticle.Core.Video;
using Xunit;

namespace Reticle.Tests.Video;

public sealed class RecordingSessionControllerTests : IDisposable
{
    private readonly string _tempDir;

    public RecordingSessionControllerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"Reticle.RecSessionTests.{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Theory]
    [InlineData(-5, "00:00")]
    [InlineData(0, "00:00")]
    [InlineData(9, "00:09")]
    [InlineData(65, "01:05")]
    [InlineData(3661, "61:01")]
    public void FormatElapsed_FormatsMmSsWithoutWrappingHours(int totalSeconds, string expected)
    {
        string formatted = RecordingSessionController.FormatElapsed(TimeSpan.FromSeconds(totalSeconds));

        Assert.Equal(expected, formatted);
    }

    [Fact]
    public void Lifecycle_StartPauseResumeAndStop_EncodesPlayableMp4AndPurgesExpiredCache()
    {
        string capturesDir = Path.Combine(_tempDir, "Captures");
        Directory.CreateDirectory(capturesDir);

        string expiredFile = Path.Combine(capturesDir, "Reticle_2026-11-28_08-00-00-000.mp4");
        File.WriteAllBytes(expiredFile, [1, 2, 3, 4]);
        File.SetLastWriteTimeUtc(expiredFile, DateTime.UtcNow.AddHours(-30));

        TempCaptureStore tempStore = new(capturesDir);
        FakeAnimatedCapturer capturer = new(new Rectangle(0, 0, 1920, 1080));
        Rectangle oddSelection = new(100, 120, 321, 241);

        using RecordingSessionController controller = new(
            oddSelection,
            fps: 30,
            captureCursor: true,
            capturer,
            tempStore);

        Assert.Equal(RecordingSessionState.Ready, controller.State);
        Assert.Equal(new Rectangle(100, 120, 320, 240), controller.CaptureBounds);
        Assert.Equal("00:00", controller.FormattedElapsed);

        controller.Start();
        Assert.Equal(RecordingSessionState.Recording, controller.State);
        Assert.NotNull(controller.OutputPath);

        SpinWait.SpinUntil(() => controller.FramesWritten >= 4, TimeSpan.FromSeconds(3));
        Assert.True(controller.FramesWritten >= 4);

        controller.Pause();
        Assert.Equal(RecordingSessionState.Paused, controller.State);
        TimeSpan pausedElapsed = controller.Elapsed;
        int framesAtPause = controller.FramesWritten;

        Thread.Sleep(180);
        Assert.Equal(framesAtPause, controller.FramesWritten);
        Assert.InRange((controller.Elapsed - pausedElapsed).Duration(), TimeSpan.Zero, TimeSpan.FromMilliseconds(5));

        controller.Resume();
        Assert.Equal(RecordingSessionState.Recording, controller.State);

        SpinWait.SpinUntil(() => controller.FramesWritten >= framesAtPause + 3, TimeSpan.FromSeconds(3));

        RecordingCompletionResult result = controller.Stop();
        Assert.Equal(RecordingSessionState.Completed, controller.State);
        Assert.Equal(controller.OutputPath, result.OutputPath);
        Assert.True(result.FramesWritten >= framesAtPause + 3);
        Assert.True(File.Exists(result.OutputPath));
        Assert.False(File.Exists(expiredFile));
        Assert.True(capturer.SawCaptureCursorTrue);

        (Guid subtype, uint width, uint height, int decodedFrames) = ProbeMp4Summary(result.OutputPath);
        Assert.Equal(MfInterop.MfVideoFormatH264, subtype);
        Assert.Equal(320u, width);
        Assert.Equal(240u, height);
        Assert.True(decodedFrames >= 5);
    }

    [Fact]
    public void Cancel_BeforeStartAndDuringRecording_CleansUpIncompleteFile()
    {
        string capturesDir = Path.Combine(_tempDir, "CancelCaptures");
        TempCaptureStore tempStore = new(capturesDir);
        FakeAnimatedCapturer capturer = new(new Rectangle(0, 0, 1280, 720));

        using (RecordingSessionController unstarted = new(
            new Rectangle(20, 20, 200, 150),
            fps: 30,
            captureCursor: false,
            capturer,
            tempStore))
        {
            unstarted.Cancel();
            Assert.Equal(RecordingSessionState.Cancelled, unstarted.State);
            Assert.Null(unstarted.OutputPath);
        }

        string? activePath;
        using (RecordingSessionController active = new(
            new Rectangle(20, 20, 200, 150),
            fps: 30,
            captureCursor: false,
            capturer,
            tempStore))
        {
            active.Start();
            activePath = active.OutputPath;
            Assert.NotNull(activePath);
            SpinWait.SpinUntil(() => active.FramesWritten >= 2, TimeSpan.FromSeconds(2));

            active.Cancel();
            Assert.Equal(RecordingSessionState.Cancelled, active.State);
        }

        Assert.NotNull(activePath);
        Assert.False(File.Exists(activePath));
    }

    [Fact]
    public void RecordingWindows_StayStrictlyOutsideCaptureRegionAndApplyExcludeFromCaptureAffinity()
    {
        RunOnStaThread(() =>
        {
            Rectangle virtualBounds = new(0, 0, 1920, 1080);
            Rectangle captureRegion = new(300, 250, 640, 360);

            List<(IntPtr Hwnd, uint Affinity)> affinityCalls = [];
            bool SimulateLegacyAffinityFailure(IntPtr hwnd, uint affinity)
            {
                affinityCalls.Add((hwnd, affinity));
                return false;
            }

            RecordingBorderWindow borderWindow = new(captureRegion, SimulateLegacyAffinityFailure);
            try
            {
                HwndSource borderHwnd = EnsureHwndCreated(borderWindow);
                Assert.NotEqual(IntPtr.Zero, borderHwnd.Handle);
                Assert.Contains(affinityCalls, c => c.Hwnd == borderHwnd.Handle && c.Affinity == RecordingBorderWindow.WdaExcludeFromCapture);

                Assert.True(borderWindow.OuterPhysicalBounds.Left < captureRegion.Left);
                Assert.True(borderWindow.OuterPhysicalBounds.Top < captureRegion.Top);
                Assert.True(borderWindow.OuterPhysicalBounds.Right > captureRegion.Right);
                Assert.True(borderWindow.OuterPhysicalBounds.Bottom > captureRegion.Bottom);
                Assert.True(borderWindow.InnerTransparentBounds.Left <= captureRegion.Left);
                Assert.True(borderWindow.InnerTransparentBounds.Top <= captureRegion.Top);
                Assert.True(borderWindow.InnerTransparentBounds.Right >= captureRegion.Right);
                Assert.True(borderWindow.InnerTransparentBounds.Bottom >= captureRegion.Bottom);
            }
            finally
            {
                borderWindow.Close();
            }

            string capturesDir = Path.Combine(_tempDir, "BarCaptures");
            TempCaptureStore tempStore = new(capturesDir);
            FakeAnimatedCapturer capturer = new(virtualBounds);
            using RecordingSessionController controller = new(
                captureRegion,
                fps: 24,
                captureCursor: false,
                capturer,
                tempStore);

            RecordingControlBarWindow barWindow = new(
                controller,
                virtualBounds,
                manageBorderWindow: false,
                setDisplayAffinity: SimulateLegacyAffinityFailure);
            try
            {
                HwndSource barHwnd = EnsureHwndCreated(barWindow);
                Assert.NotEqual(IntPtr.Zero, barHwnd.Handle);
                Assert.Contains(affinityCalls, c => c.Hwnd == barHwnd.Handle && c.Affinity == RecordingControlBarWindow.WdaExcludeFromCapture);

                Rectangle barBounds = barWindow.ComputeTargetPhysicalBounds();
                Assert.False(barBounds.IntersectsWith(controller.CaptureBounds));
                Assert.True(virtualBounds.Contains(barBounds));

                Assert.True(barWindow.IsStartEnabled);
                Assert.False(barWindow.IsPauseResumeEnabled);
                Assert.False(barWindow.IsStopEnabled);
                Assert.Equal("00:00", barWindow.TimerText);

                barWindow.TriggerStart();
                Assert.False(barWindow.IsStartEnabled);
                Assert.True(barWindow.IsPauseResumeEnabled);
                Assert.True(barWindow.IsStopEnabled);
                Assert.Contains("Pause", barWindow.PauseResumeLabel, StringComparison.Ordinal);

                SpinWait.SpinUntil(() => controller.FramesWritten >= 2, TimeSpan.FromSeconds(2));

                barWindow.TriggerPauseResume();
                Assert.Equal(RecordingSessionState.Paused, controller.State);
                Assert.Contains("Resume", barWindow.PauseResumeLabel, StringComparison.Ordinal);

                barWindow.TriggerStop();
                Assert.NotNull(barWindow.CompletionResult);
                Assert.True(File.Exists(barWindow.CompletionResult.OutputPath));
            }
            finally
            {
                barWindow.Close();
            }
        });
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
        }
    }

    private static HwndSource EnsureHwndCreated(System.Windows.Window window)
    {
        WindowInteropHelper helper = new(window);
        IntPtr handle = helper.EnsureHandle();
        return HwndSource.FromHwnd(handle)
            ?? throw new InvalidOperationException("Failed to create HwndSource for test window.");
    }

    private static void RunOnStaThread(Action action)
    {
        Exception? captured = null;
        Thread thread = new(() =>
        {
            try
            {
                if (System.Windows.Application.Current is null)
                {
                    _ = new System.Windows.Application
                    {
                        ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown,
                    };
                }

                action();
            }
            catch (Exception ex)
            {
                captured = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (captured is not null)
        {
            throw new InvalidOperationException("STA recording window test failed.", captured);
        }
    }

    private static (Guid Subtype, uint Width, uint Height, int SampleCount) ProbeMp4Summary(string filePath)
    {
        MfInterop.CheckHr(MfInterop.MFStartup(MfInterop.MfVersion, MfInterop.MfStartupNoSocket), "MFStartup");
        IMFSourceReader? reader = null;
        IMFMediaType? nativeType = null;

        try
        {
            MfInterop.CheckHr(MfInterop.MFCreateSourceReaderFromURL(filePath, null, out reader), "MFCreateSourceReaderFromURL");
            MfInterop.CheckHr(reader.GetNativeMediaType(MfInterop.MfSourceReaderFirstVideoStream, 0, out nativeType), "GetNativeMediaType");

            Guid subtypeKey = MfInterop.MfMtSubtype;
            MfInterop.CheckHr(nativeType.GetGUID(ref subtypeKey, out Guid subtype), "GetNativeSubtype");

            Guid frameSizeKey = MfInterop.MfMtFrameSize;
            MfInterop.CheckHr(nativeType.GetUINT64(ref frameSizeKey, out ulong packedSize), "GetFrameSize");
            MfInterop.Unpack2UInt32FromUInt64(packedSize, out uint width, out uint height);

            int sampleCount = 0;
            while (true)
            {
                MfInterop.CheckHr(
                    reader.ReadSample(
                        MfInterop.MfSourceReaderFirstVideoStream,
                        0,
                        out _,
                        out uint flags,
                        out _,
                        out IMFSample? sample),
                    "ReadSample");

                if (sample is not null)
                {
                    Marshal.ReleaseComObject(sample);
                    sampleCount++;
                }

                if ((flags & MfInterop.MfSourceReaderEndOfStream) != 0)
                {
                    break;
                }
            }

            return (subtype, width, height, sampleCount);
        }
        finally
        {
            if (nativeType is not null) Marshal.ReleaseComObject(nativeType);
            if (reader is not null) Marshal.ReleaseComObject(reader);
            MfInterop.MFShutdown();
        }
    }

    private sealed class FakeAnimatedCapturer : IScreenBitmapCapturer
    {
        private readonly Rectangle _virtualBounds;
        private int _frameTick;

        public FakeAnimatedCapturer(Rectangle virtualBounds)
        {
            _virtualBounds = virtualBounds;
        }

        public bool SawCaptureCursorTrue { get; private set; }

        public Rectangle GetVirtualScreenBounds() => _virtualBounds;

        public Bitmap CaptureVirtualScreen(bool captureCursor = false)
        {
            return CaptureRegion(_virtualBounds, captureCursor);
        }

        public Bitmap CaptureRegion(Rectangle physicalRegion, bool captureCursor = false)
        {
            Bitmap bmp = new(physicalRegion.Width, physicalRegion.Height, PixelFormat.Format32bppRgb);
            CaptureRegionInto(bmp, physicalRegion, captureCursor);
            return bmp;
        }

        public void CaptureRegionInto(Bitmap targetBitmap, Rectangle physicalRegion, bool captureCursor = false)
        {
            if (captureCursor)
            {
                SawCaptureCursorTrue = true;
            }

            int tick = Interlocked.Increment(ref _frameTick);
            using Graphics g = Graphics.FromImage(targetBitmap);
            g.Clear(Color.FromArgb(255, 24, 36, 58));
            int barX = (tick * 12) % Math.Max(1, targetBitmap.Width - 20);
            using SolidBrush barBrush = new(Color.FromArgb(255, 230, 80, 40));
            g.FillRectangle(barBrush, barX, 10, Math.Min(20, targetBitmap.Width), Math.Max(10, targetBitmap.Height / 2));
        }

        public Bitmap CropFromVirtualScreen(Bitmap virtualScreenBitmap, Rectangle virtualBounds, Rectangle physicalSelection)
        {
            return new Bitmap(physicalSelection.Width, physicalSelection.Height, PixelFormat.Format32bppRgb);
        }
    }
}
