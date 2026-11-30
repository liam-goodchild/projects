using System.Collections.Specialized;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows.Forms;
using Reticle.App.Overlay;
using Reticle.App.Recording;
using Reticle.App.Services;
using Reticle.App.Tray;
using Reticle.Core.Capture;
using Reticle.Core.Config;
using Reticle.Core.Hotkeys;
using Reticle.Core.Video;
using Xunit;
using WpfDataFormats = System.Windows.DataFormats;
using WpfDataObject = System.Windows.DataObject;
using WpfIDataObject = System.Windows.IDataObject;

namespace Reticle.Tests.Video;

public sealed class VideoClipboardServiceTests : IDisposable
{
    private const short CfHdropFormatId = 15;

    private readonly string _tempDir;

    public VideoClipboardServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"Reticle.VideoPreviewTests.{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void CopyVideoFileToClipboard_BuildsCfHdropDataObjectAndRejectsMissingFiles()
    {
        RunOnStaThread(() =>
        {
            string missingPath = Path.Combine(_tempDir, "missing.mp4");
            SettingsStore settingsStore = new(
                Path.Combine(_tempDir, "settings.json"),
                new FakeStartupRegistrar(),
                () => @"C:\Portable\Reticle.exe");
            FakeVideoClipboardPlatform platform = new();
            VideoClipboardService service = new(settingsStore, platform);

            Assert.Throws<FileNotFoundException>(() => service.CopyVideoFileToClipboard(missingPath));
            Assert.Empty(platform.CopiedDropPaths);

            string realMp4 = EncodeSampleMp4(Path.Combine(_tempDir, "clip_clipboard.mp4"));
            WpfDataObject oleData = VideoClipboardService.CreateFileDropDataObject(realMp4);
            Assert.True(oleData.ContainsFileDropList());
            Assert.True(oleData.GetDataPresent(WpfDataFormats.FileDrop));

            System.Runtime.InteropServices.ComTypes.IDataObject comData = oleData;
            FORMATETC formatEtc = new()
            {
                cfFormat = CfHdropFormatId,
                dwAspect = DVASPECT.DVASPECT_CONTENT,
                lindex = -1,
                ptd = IntPtr.Zero,
                tymed = TYMED.TYMED_HGLOBAL,
            };
            Assert.Equal(0, comData.QueryGetData(ref formatEtc));

            comData.GetData(ref formatEtc, out STGMEDIUM medium);
            try
            {
                Assert.Equal(TYMED.TYMED_HGLOBAL, medium.tymed);
                Assert.NotEqual(IntPtr.Zero, medium.unionmember);
            }
            finally
            {
                ReleaseStgMedium(ref medium);
            }

            service.CopyVideoFileToClipboard(realMp4);
            Assert.Equal([Path.GetFullPath(realMp4)], platform.CopiedDropPaths);
        });
    }

    [Fact]
    public void VideoPreviewWindow_SupportsScrubbingClipboardCopyAndSaveAsPersistingLastSavedDir()
    {
        RunOnStaThread(() =>
        {
            string settingsPath = Path.Combine(_tempDir, "preview_settings.json");
            SettingsStore settingsStore = new(settingsPath, new FakeStartupRegistrar(), () => @"C:\Portable\Reticle.exe");
            ReticleSettings settings = new();
            settingsStore.Save(settings);

            string capturesDir = Path.Combine(_tempDir, "Captures");
            TempCaptureStore tempStore = new(capturesDir);
            string recordedPath = EncodeSampleMp4(tempStore.AllocateCapturePath());
            RecordingCompletionResult completion = new(
                recordedPath,
                FramesWritten: 12,
                Duration: TimeSpan.FromSeconds(4),
                CaptureBounds: new Rectangle(0, 0, 160, 120));

            string exportDir = Path.Combine(_tempDir, "ExportedVideos");
            string exportTarget = Path.Combine(exportDir, "demo_walkthrough");
            FakeVideoClipboardPlatform platform = new()
            {
                NextSaveDestination = exportTarget,
            };
            VideoClipboardService clipboardService = new(settingsStore, platform);

            VideoPreviewWindow preview = new(
                completion,
                settings,
                settingsStore,
                tempStore,
                clipboardService,
                enableMediaElementLoad: false);
            try
            {
                Assert.Equal(Path.GetFullPath(recordedPath), preview.VideoFilePath);
                Assert.Contains("160", preview.MetadataSummary, StringComparison.Ordinal);
                Assert.Contains("00:04", preview.PositionSummary, StringComparison.Ordinal);

                preview.SeekToSeconds(2.5);
                Assert.InRange(preview.CurrentScrubSeconds, 2.4, 2.6);
                Assert.Contains("00:02", preview.PositionSummary, StringComparison.Ordinal);

                preview.TriggerCopyToClipboard();
                Assert.True(preview.WasCopiedToClipboard);
                Assert.Equal([Path.GetFullPath(recordedPath)], platform.CopiedDropPaths);

                string? savedPath = preview.TriggerSaveAs();
                Assert.NotNull(savedPath);
                Assert.EndsWith(".mp4", savedPath, StringComparison.OrdinalIgnoreCase);
                Assert.True(File.Exists(savedPath));
                Assert.Equal(Path.GetFullPath(savedPath), preview.LastSavedFilePath);

                ReticleSettings reloaded = settingsStore.Load();
                Assert.Equal(Path.GetFullPath(exportDir), reloaded.LastSavedDir);
            }
            finally
            {
                preview.Close();
            }
        });
    }

    [Fact]
    public void TrayApplicationContext_EndToEndVideoModeHandoff_RecordsOpensPreviewAndRevealsSavedMp4()
    {
        RunOnStaThread(() =>
        {
            string settingsPath = Path.Combine(_tempDir, "e2e_settings.json");
            string capturesDir = Path.Combine(_tempDir, "E2ECaptures");
            string exportsDir = Path.Combine(_tempDir, "E2EExports");
            Directory.CreateDirectory(exportsDir);

            SettingsStore settingsStore = new(settingsPath, new FakeStartupRegistrar(), () => @"C:\Portable\Reticle.exe");
            ReticleSettings seed = new()
            {
                VideoFps = 20,
                ShowCopyNotification = true,
                ShowSaveNotification = true,
            };
            settingsStore.Save(seed);

            TempCaptureStore tempStore = new(capturesDir);
            FakeScreenCapturer screenCapturer = new(new Rectangle(0, 0, 640, 480));
            FakeScreenshotPlatform screenshotPlatform = new();
            ScreenshotActionService screenshotService = new(settingsStore, screenshotPlatform);
            FakeVideoClipboardPlatform videoPlatform = new()
            {
                NextSaveDestination = Path.Combine(exportsDir, "team_demo.mp4"),
            };
            VideoClipboardService videoClipboardService = new(settingsStore, videoPlatform);
            FakeTrayIconHost trayHost = new();
            FakeWin32HotkeyApi hotkeyApi = new();

            RecordingCompletionResult? previewedCompletion = null;

            using TrayApplicationContext context = new(
                settingsStore,
                tempStore,
                screenCapturer,
                screenshotService,
                trayHost,
                hotkeyApi,
                overlayRunner: (mode, _) => new CaptureOverlayResult(
                    OverlayOutcome.StartVideoRecording,
                    mode,
                    new Rectangle(20, 30, 160, 120),
                    false),
                videoClipboardService: videoClipboardService,
                recordingSessionRunner: controller =>
                {
                    controller.Start();
                    SpinWait.SpinUntil(() => controller.FramesWritten >= 3, TimeSpan.FromSeconds(2));
                    return controller.Stop();
                },
                videoPreviewRunner: (completion, currentSettings) =>
                {
                    previewedCompletion = completion;
                    VideoPreviewWindow preview = new(
                        completion,
                        currentSettings,
                        settingsStore,
                        tempStore,
                        videoClipboardService,
                        enableMediaElementLoad: false);
                    try
                    {
                        preview.TriggerCopyToClipboard();
                        string? saved = preview.TriggerSaveAs();
                        return new VideoPreviewOutcome(preview.WasCopiedToClipboard, saved);
                    }
                    finally
                    {
                        preview.Close();
                    }
                });

            context.ExecuteHotkeyAction(HotkeyAction.RecordScreen);

            Assert.NotNull(previewedCompletion);
            Assert.True(File.Exists(previewedCompletion.OutputPath));
            Assert.Equal([previewedCompletion.OutputPath], videoPlatform.CopiedDropPaths);

            string expectedExportPath = Path.Combine(exportsDir, "team_demo.mp4");
            Assert.True(File.Exists(expectedExportPath));
            Assert.Contains("team_demo.mp4", trayHost.LastBalloonText ?? string.Empty, StringComparison.OrdinalIgnoreCase);

            trayHost.SimulateBalloonClick();
            Assert.Equal(Path.GetFullPath(expectedExportPath), screenshotPlatform.LastExplorerPath);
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

    private static string EncodeSampleMp4(string outputPath)
    {
        using Mp4FrameWriter writer = new(outputPath, width: 160, height: 120, fps: 15);
        using Bitmap bmp = new(160, 120, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(255, 30, 120, 200));
        }

        for (int i = 0; i < 6; i++)
        {
            writer.WriteFrame(bmp, TimeSpan.FromMilliseconds(i * 66.667));
        }

        writer.Complete();
        return writer.OutputPath;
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
            throw new InvalidOperationException("STA video preview/clipboard test failed.", captured);
        }
    }

    [DllImport("ole32.dll")]
    private static extern void ReleaseStgMedium(ref STGMEDIUM pmedium);

    private sealed class FakeVideoClipboardPlatform : IVideoClipboardPlatform
    {
        public List<string> CopiedDropPaths { get; } = [];

        public string? NextSaveDestination { get; set; }

        public void SetClipboardDataObject(WpfIDataObject dataObject)
        {
            CopiedDropPaths.Clear();
            if (dataObject is WpfDataObject typed && typed.ContainsFileDropList())
            {
                StringCollection list = typed.GetFileDropList();
                foreach (string? item in list)
                {
                    if (!string.IsNullOrWhiteSpace(item))
                    {
                        CopiedDropPaths.Add(item);
                    }
                }
            }
            else if (dataObject.GetData(WpfDataFormats.FileDrop) is string[] paths)
            {
                CopiedDropPaths.AddRange(paths);
            }
        }

        public string? PromptSaveMp4File(string initialDirectory, string defaultFileName)
        {
            return NextSaveDestination;
        }
    }

    private sealed class FakeStartupRegistrar : IStartupRegistrar
    {
        public bool IsRegistered() => false;

        public void SetStartup(bool enabled, string executablePath)
        {
        }
    }

    private sealed class FakeScreenCapturer : IScreenBitmapCapturer
    {
        private readonly Rectangle _bounds;

        public FakeScreenCapturer(Rectangle bounds)
        {
            _bounds = bounds;
        }

        public Rectangle GetVirtualScreenBounds() => _bounds;

        public Bitmap CaptureVirtualScreen(bool captureCursor = false) => CaptureRegion(_bounds, captureCursor);

        public Bitmap CaptureRegion(Rectangle physicalRegion, bool captureCursor = false)
        {
            Bitmap bmp = new(physicalRegion.Width, physicalRegion.Height, PixelFormat.Format32bppRgb);
            CaptureRegionInto(bmp, physicalRegion, captureCursor);
            return bmp;
        }

        public void CaptureRegionInto(Bitmap targetBitmap, Rectangle physicalRegion, bool captureCursor = false)
        {
            using Graphics g = Graphics.FromImage(targetBitmap);
            g.Clear(Color.FromArgb(255, 48, 96, 160));
        }

        public Bitmap CropFromVirtualScreen(Bitmap virtualScreenBitmap, Rectangle virtualBounds, Rectangle physicalSelection)
        {
            return new Bitmap(physicalSelection.Width, physicalSelection.Height, PixelFormat.Format32bppRgb);
        }
    }

    private sealed class FakeScreenshotPlatform : IScreenshotPlatformAdapter
    {
        public string? LastExplorerPath { get; private set; }

        public void SetClipboardBitmap(Bitmap bitmap)
        {
        }

        public SaveDialogSelection? PromptSaveFile(SaveDialogRequest request) => null;

        public bool PrintBitmap(Bitmap bitmap, string documentTitle) => true;

        public void LaunchExplorerSelect(string fullFilePath)
        {
            LastExplorerPath = fullFilePath;
        }
    }

    private sealed class FakeTrayIconHost : ITrayIconHost
    {
        public event EventHandler<MouseButtons>? MouseClicked
        {
            add { }
            remove { }
        }

        public event EventHandler? BalloonTipClicked;

        public bool Visible { get; set; }

        public string? LastBalloonText { get; private set; }

        public void Configure(Icon icon, string tooltip, IReadOnlyList<(string Label, Action? OnClick)> menuItems)
        {
            Visible = true;
        }

        public void ShowBalloon(string title, string message, ToolTipIcon icon, int timeoutMs = 4000)
        {
            LastBalloonText = message;
        }

        public void SimulateBalloonClick()
        {
            BalloonTipClicked?.Invoke(this, EventArgs.Empty);
        }

        public void Dispose()
        {
            Visible = false;
        }
    }

    private sealed class FakeWin32HotkeyApi : IWin32HotkeyApi
    {
        public bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk) => true;

        public bool UnregisterHotKey(IntPtr hWnd, int id) => true;
    }
}
