using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Reticle.App.Overlay;
using Reticle.App.Recording;
using Reticle.App.Services;
using Reticle.App.Tray;
using Reticle.App.Windows;
using Reticle.Core.Capture;
using Reticle.Core.Config;
using Reticle.Core.Export;
using Reticle.Core.Hotkeys;
using Reticle.Core.Video;
using Xunit;

namespace Reticle.Tests.Tray;

public sealed class OptionsValidationTests : IDisposable
{
    private readonly string _tempDir;

    public OptionsValidationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"Reticle.TrayTests.{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void TrayIconFactory_RendersSymmetricCrosshairBitmapAndOwnedIcon()
    {
        using Bitmap bitmap = TrayIconFactory.CreateTrayBitmap(32);
        Assert.Equal(32, bitmap.Width);
        Assert.Equal(32, bitmap.Height);
        Assert.True(bitmap.GetPixel(16, 16).A > 0);
        Assert.True(bitmap.GetPixel(16, 3).A > 0);
        Assert.True(bitmap.GetPixel(3, 16).A > 0);
        Assert.Equal(0, bitmap.GetPixel(0, 0).A);

        using Icon icon = TrayIconFactory.CreateTrayIcon(32);
        Assert.NotEqual(IntPtr.Zero, icon.Handle);
        Assert.Equal(new Size(32, 32), icon.Size);
    }

    [Fact]
    public void OptionsWindow_ValidatesHotkeysPersistsSettingsAndUpdatesStartupRegistrar()
    {
        RunOnStaThread(() =>
        {
            string settingsPath = Path.Combine(_tempDir, "settings.json");
            FakeStartupRegistrar startup = new();
            SettingsStore store = new(settingsPath, startup, () => @"C:\Portable\Reticle.exe");
            ReticleSettings initial = new();
            store.Save(initial);

            using OptionsWindow dialog = new(initial, store, initialTab: OptionsTab.Hotkeys, conflictBanner: "Shift+P is already in use.");
            Assert.Equal(OptionsTab.Hotkeys, dialog.SelectedTab);
            Assert.Equal("Shift+P is already in use.", dialog.ConflictBannerText);

            dialog.SetHotkeyInput(HotkeyAction.TakeScreenshot, enabled: true, gesture: "Ctrl+Shift+R");
            dialog.SetHotkeyInput(HotkeyAction.RecordScreen, enabled: true, gesture: "ctrl + shift + r");

            Assert.False(dialog.TryApplyAndSave());
            Assert.Contains("Duplicate hotkey", dialog.ValidationMessage, StringComparison.OrdinalIgnoreCase);
            Assert.False(startup.IsRegistered());

            Assert.True(dialog.CaptureHotkeyKeystroke(HotkeyAction.TakeScreenshot, Keys.Control | Keys.Alt | Keys.S, winPressed: false));
            dialog.SetGeneralOptions(
                runAtStartup: true,
                keepSelection: true,
                captureCursor: true,
                showCopyNotification: false,
                showSaveNotification: true);
            dialog.SetFormatOptions(defaultFormat: "jpg", jpegQuality: 82, videoFps: 60);

            Assert.True(dialog.TryApplyAndSave());
            Assert.Equal(string.Empty, dialog.ValidationMessage);
            Assert.True(startup.IsRegistered());
            Assert.Equal("\"C:\\Portable\\Reticle.exe\"", startup.RegisteredCommand);

            ReticleSettings persisted = store.Load();
            Assert.Equal("Ctrl+Alt+S", persisted.ScreenshotHotkey);
            Assert.True(persisted.RunAtStartup);
            Assert.True(persisted.KeepSelection);
            Assert.True(persisted.CaptureCursor);
            Assert.False(persisted.ShowCopyNotification);
            Assert.True(persisted.ShowSaveNotification);
            Assert.Equal("jpg", persisted.DefaultImageFormat);
            Assert.Equal(82, persisted.JpegQuality);
            Assert.Equal(60, persisted.VideoFps);
        });
    }

    [Fact]
    public void TrayApplicationContext_HandlesMenuLeftClickHotkeyConflictsNotificationsInstantSaveAndVideoHandoff()
    {
        RunOnStaThread(() =>
        {
            string settingsPath = Path.Combine(_tempDir, "tray_settings.json");
            string capturesDir = Path.Combine(_tempDir, "Captures");
            Directory.CreateDirectory(capturesDir);

            string staleVideoPath = Path.Combine(capturesDir, "Reticle_2026-11-28_10-00-00-000.mp4");
            File.WriteAllBytes(staleVideoPath, [1, 2, 3]);
            File.SetLastWriteTimeUtc(staleVideoPath, DateTime.UtcNow.AddHours(-30));

            FakeStartupRegistrar startup = new();
            SettingsStore settingsStore = new(settingsPath, startup, () => @"C:\Portable\Reticle.exe");
            ReticleSettings seedSettings = new()
            {
                ScreenshotHotkey = "Shift+P",
                ScreenshotHotkeyEnabled = true,
                InstantFullscreenSaveHotkey = "PrintScreen",
                InstantFullscreenSaveHotkeyEnabled = true,
                RecordScreenHotkey = "Ctrl+Shift+R",
                RecordScreenHotkeyEnabled = true,
                ShowCopyNotification = true,
                ShowSaveNotification = true,
                LastSavedDir = Path.Combine(_tempDir, "Saves"),
            };
            Directory.CreateDirectory(seedSettings.LastSavedDir);
            settingsStore.Save(seedSettings);

            TempCaptureStore tempCaptureStore = new(capturesDir);
            FakeScreenCapturer screenCapturer = new(new Rectangle(0, 0, 640, 480));
            FakeScreenshotPlatform screenshotPlatform = new();
            ScreenshotActionService actionService = new(settingsStore, screenshotPlatform);
            FakeTrayIconHost trayHost = new();
            FakeWin32HotkeyApi hotkeyApi = new();
            hotkeyApi.BlockedVirtualKeys.Add((uint)Keys.P);

            List<OverlayMode> launchedOverlayModes = [];
            Func<OverlayMode, ReticleSettings, CaptureOverlayResult> nextOverlayResultFactory =
                (mode, _) => new CaptureOverlayResult(OverlayOutcome.CopiedScreenshot, mode, new Rectangle(10, 10, 200, 150), false);

            string? optionsConflictSeen = null;
            int optionsOpenedCount = 0;
            int aboutOpenedCount = 0;
            List<Rectangle> videoRegionsRequested = [];

            using TrayApplicationContext context = new(
                settingsStore,
                tempCaptureStore,
                screenCapturer,
                actionService,
                trayHost,
                hotkeyApi,
                overlayRunner: (mode, currentSettings) =>
                {
                    launchedOverlayModes.Add(mode);
                    return nextOverlayResultFactory(mode, currentSettings);
                },
                optionsLauncher: (currentSettings, conflictWarning) =>
                {
                    optionsOpenedCount++;
                    optionsConflictSeen = conflictWarning;
                    currentSettings.ScreenshotHotkey = "Ctrl+Alt+P";
                    settingsStore.Save(currentSettings);
                    return true;
                },
                aboutLauncher: () => aboutOpenedCount++,
                videoRecordingStarter: (region, _) => videoRegionsRequested.Add(region));

            Assert.False(File.Exists(staleVideoPath));
            Assert.Equal(
                ["Take Screenshot", "Record Screen", "Options", "About", "Exit"],
                trayHost.MenuItemLabels);

            Assert.Equal(1, trayHost.BalloonCount);
            Assert.Contains("Shift+P", trayHost.LastBalloonText ?? string.Empty, StringComparison.Ordinal);

            hotkeyApi.BlockedVirtualKeys.Clear();
            trayHost.SimulateBalloonClick();
            Assert.Equal(1, optionsOpenedCount);
            Assert.Contains("Shift+P", optionsConflictSeen ?? string.Empty, StringComparison.Ordinal);
            Assert.Equal(3, hotkeyApi.ActiveRegistrations.Count);

            trayHost.SimulateMouseClick(MouseButtons.Right);
            Assert.Empty(launchedOverlayModes);

            trayHost.SimulateMouseClick(MouseButtons.Left);
            Assert.Equal([OverlayMode.Screenshot], launchedOverlayModes);
            Assert.Contains("copied", trayHost.LastBalloonText ?? string.Empty, StringComparison.OrdinalIgnoreCase);

            string savedShotPath = Path.Combine(seedSettings.LastSavedDir, "manual_save.png");
            File.WriteAllBytes(savedShotPath, [137, 80, 78, 71]);
            nextOverlayResultFactory = (mode, _) =>
                new CaptureOverlayResult(OverlayOutcome.SavedScreenshot, mode, new Rectangle(0, 0, 100, 100), false, savedShotPath);

            trayHost.InvokeMenuItem("Take Screenshot");
            Assert.Equal(2, launchedOverlayModes.Count);
            trayHost.SimulateBalloonClick();
            Assert.Equal(Path.GetFullPath(savedShotPath), screenshotPlatform.LastExplorerPath);

            context.ExecuteHotkeyAction(HotkeyAction.InstantFullscreenSave);
            Assert.NotNull(trayHost.LastBalloonText);
            trayHost.SimulateBalloonClick();
            Assert.NotNull(screenshotPlatform.LastExplorerPath);
            Assert.NotEqual(Path.GetFullPath(savedShotPath), screenshotPlatform.LastExplorerPath);
            Assert.True(File.Exists(screenshotPlatform.LastExplorerPath));

            Rectangle expectedVideoRect = new(40, 50, 320, 240);
            nextOverlayResultFactory = (mode, _) =>
                new CaptureOverlayResult(OverlayOutcome.StartVideoRecording, mode, expectedVideoRect, false);
            trayHost.InvokeMenuItem("Record Screen");
            Assert.Equal(OverlayMode.Video, launchedOverlayModes[^1]);
            Assert.Equal([expectedVideoRect], videoRegionsRequested);

            trayHost.InvokeMenuItem("About");
            Assert.Equal(1, aboutOpenedCount);

            trayHost.InvokeMenuItem("Exit");
            Assert.Empty(hotkeyApi.ActiveRegistrations);
            Assert.False(trayHost.Visible);
        });
    }

    [Fact]
    public void OpenOptions_SuspendsGlobalHotkeysPreventsReentrancyAndRestoresBindingsOnCancel()
    {
        RunOnStaThread(() =>
        {
            string settingsPath = Path.Combine(_tempDir, "suspend_settings.json");
            string capturesDir = Path.Combine(_tempDir, "SuspendCaptures");
            SettingsStore settingsStore = new(settingsPath, new FakeStartupRegistrar(), () => @"C:\Portable\Reticle.exe");
            settingsStore.Save(new ReticleSettings());

            FakeTrayIconHost trayHost = new();
            FakeWin32HotkeyApi hotkeyApi = new();
            int launcherInvocations = 0;
            int activeHotkeysWhileOpen = -1;

            TrayApplicationContext? contextRef = null;
            using TrayApplicationContext context = new(
                settingsStore,
                new TempCaptureStore(capturesDir),
                new FakeScreenCapturer(new Rectangle(0, 0, 640, 480)),
                new ScreenshotActionService(settingsStore, new FakeScreenshotPlatform()),
                trayHost,
                hotkeyApi,
                optionsLauncher: (_, _) =>
                {
                    launcherInvocations++;
                    activeHotkeysWhileOpen = hotkeyApi.ActiveRegistrations.Count;
                    contextRef!.OpenOptions("Re-entrant call");
                    return false;
                });
            contextRef = context;

            Assert.Equal(2, hotkeyApi.ActiveRegistrations.Count);

            context.OpenOptions();

            Assert.Equal(1, launcherInvocations);
            Assert.Equal(0, activeHotkeysWhileOpen);
            Assert.Equal(2, hotkeyApi.ActiveRegistrations.Count);
        });
    }

    [Fact]
    public void OptionsWindow_CapturesPrintScreenOnKeyUpMessage()
    {
        RunOnStaThread(() =>
        {
            const int wmKeyUp = 0x0101;
            string settingsPath = Path.Combine(_tempDir, "prtsc_settings.json");
            SettingsStore store = new(settingsPath, new FakeStartupRegistrar(), () => @"C:\Portable\Reticle.exe");
            ReticleSettings initial = new();

            using OptionsWindow dialog = new(initial, store, initialTab: OptionsTab.Hotkeys);
            _ = dialog.Handle;

            TabControl tabs = dialog.Controls.OfType<TabControl>().Single();
            TabPage hotkeysPage = tabs.TabPages[1];
            _ = hotkeysPage.Handle;
            TextBox screenshotBox = hotkeysPage.Controls.OfType<TextBox>().First();
            _ = screenshotBox.Handle;

            screenshotBox.Text = "F12";
            SendMessageW(screenshotBox.Handle, wmKeyUp, (IntPtr)Keys.PrintScreen, IntPtr.Zero);

            Assert.Equal("PrintScreen", screenshotBox.Text);
        });
    }

    [Fact]
    public void TrayApplicationContext_GuardsRuntimeCaptureFailuresAndClosesOpenWpfWindowsOnExit()
    {
        RunOnStaThread(() =>
        {
            string settingsPath = Path.Combine(_tempDir, "guard_settings.json");
            string capturesDir = Path.Combine(_tempDir, "GuardCaptures");
            Directory.CreateDirectory(capturesDir);
            SettingsStore settingsStore = new(settingsPath, new FakeStartupRegistrar(), () => @"C:\Portable\Reticle.exe");
            settingsStore.Save(new ReticleSettings());

            FakeScreenCapturer capturer = new(new Rectangle(0, 0, 640, 480))
            {
                ThrowOnCapture = true,
            };
            FakeTrayIconHost trayHost = new();
            FakeWin32HotkeyApi hotkeyApi = new();

            using TrayApplicationContext context = new(
                settingsStore,
                new TempCaptureStore(capturesDir),
                capturer,
                new ScreenshotActionService(settingsStore, new FakeScreenshotPlatform()),
                trayHost,
                hotkeyApi,
                overlayRunner: (mode, _) => new CaptureOverlayResult(
                    OverlayOutcome.StartVideoRecording,
                    mode,
                    new Rectangle(0, 0, 160, 120),
                    false),
                recordingSessionRunner: _ => throw new ExternalException("MF_E_INVALIDMEDIATYPE"));

            Exception? instantSaveEx = Record.Exception(() => context.ExecuteInstantFullscreenSave());
            Assert.Null(instantSaveEx);
            Assert.Equal(ToolTipIcon.Error, trayHost.LastBalloonIcon);

            capturer.ThrowOnCapture = false;
            Exception? recordEx = Record.Exception(() => context.StartVideoCapture());
            Assert.Null(recordEx);
            Assert.Equal(ToolTipIcon.Error, trayHost.LastBalloonIcon);

            string dummyMp4 = Path.Combine(capturesDir, "dummy.mp4");
            File.WriteAllBytes(dummyMp4, [0, 0, 0, 24]);

            List<string> previewErrors = [];
            VideoPreviewWindow openPreview = new(
                new RecordingCompletionResult(dummyMp4, 5, TimeSpan.FromSeconds(1), new Rectangle(0, 0, 160, 120)),
                new ReticleSettings(),
                settingsStore,
                new TempCaptureStore(capturesDir),
                new VideoClipboardService(settingsStore, new ThrowingVideoClipboardPlatform()),
                enableMediaElementLoad: false,
                errorReporter: (_, msg) => previewErrors.Add(msg))
            {
                Opacity = 0,
                ShowActivated = false,
            };
            openPreview.Show();
            Assert.True(openPreview.IsVisible);

            Assert.Null(Record.Exception(() => openPreview.TriggerCopyToClipboard()));
            Assert.False(openPreview.WasCopiedToClipboard);
            Assert.NotNull(openPreview.LastErrorMessage);
            Assert.Null(openPreview.TriggerSaveAs());
            Assert.Equal(2, previewErrors.Count);

            List<string> recorderErrors = [];
            using RecordingSessionController oversizedController = new(
                new Rectangle(0, 0, 16384, 16384),
                fps: 30,
                captureCursor: false,
                new FakeScreenCapturer(new Rectangle(0, 0, 16384, 16384)),
                new TempCaptureStore(capturesDir));
            RecordingControlBarWindow controlBar = new(
                oversizedController,
                new Rectangle(0, 0, 16384, 16384),
                manageBorderWindow: false,
                setDisplayAffinity: (_, _) => true,
                errorReporter: (_, msg) => recorderErrors.Add(msg));
            try
            {
                Assert.Null(Record.Exception(() => controlBar.TriggerStart()));
                Assert.Single(recorderErrors);
                Assert.NotNull(controlBar.LastErrorMessage);
            }
            finally
            {
                controlBar.Close();
            }

            context.ExitApplication();
            Assert.False(openPreview.IsVisible);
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

    private static void RunOnStaThread(Action action)
    {
        StaTestRunner.Run(action);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageW(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    private sealed class FakeStartupRegistrar : IStartupRegistrar
    {
        public string? RegisteredCommand { get; private set; }

        public bool IsRegistered() => !string.IsNullOrWhiteSpace(RegisteredCommand);

        public void SetStartup(bool enabled, string executablePath)
        {
            RegisteredCommand = enabled ? $"\"{Path.GetFullPath(executablePath)}\"" : null;
        }
    }

    private sealed class FakeScreenCapturer : IScreenBitmapCapturer
    {
        private readonly Rectangle _bounds;

        public FakeScreenCapturer(Rectangle bounds)
        {
            _bounds = bounds;
        }

        public bool ThrowOnCapture { get; set; }

        public Rectangle GetVirtualScreenBounds() => _bounds;

        public Bitmap CaptureVirtualScreen(bool captureCursor = false)
        {
            if (ThrowOnCapture)
            {
                throw new InvalidOperationException("Simulated desktop DC failure.");
            }

            return CaptureRegion(_bounds, captureCursor);
        }

        public Bitmap CaptureRegion(Rectangle physicalRegion, bool captureCursor = false)
        {
            Bitmap bmp = new(physicalRegion.Width, physicalRegion.Height);
            using Graphics g = Graphics.FromImage(bmp);
            g.Clear(Color.FromArgb(255, 40, 80, 120));
            return bmp;
        }

        public void CaptureRegionInto(Bitmap targetBitmap, Rectangle physicalRegion, bool captureCursor = false)
        {
            using Graphics g = Graphics.FromImage(targetBitmap);
            g.Clear(Color.FromArgb(255, 40, 80, 120));
        }

        public Bitmap CropFromVirtualScreen(Bitmap virtualScreenBitmap, Rectangle virtualBounds, Rectangle physicalSelection)
        {
            return new Bitmap(physicalSelection.Width, physicalSelection.Height);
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
        private readonly Dictionary<string, Action> _menuHandlers = new(StringComparer.Ordinal);
        private readonly List<string> _labels = [];

        public event EventHandler<MouseButtons>? MouseClicked;

        public event EventHandler? BalloonTipClicked;

        public bool Visible { get; set; }

        public int BalloonCount { get; private set; }

        public string? LastBalloonTitle { get; private set; }

        public string? LastBalloonText { get; private set; }

        public ToolTipIcon LastBalloonIcon { get; private set; }

        public IReadOnlyList<string> MenuItemLabels => _labels;

        public void Configure(Icon icon, string tooltip, IReadOnlyList<(string Label, Action? OnClick)> menuItems)
        {
            _labels.Clear();
            _menuHandlers.Clear();
            foreach ((string label, Action? handler) in menuItems)
            {
                if (handler is null)
                {
                    continue;
                }

                _labels.Add(label);
                _menuHandlers[label] = handler;
            }

            Visible = true;
        }

        public void ShowBalloon(string title, string message, ToolTipIcon icon, int timeoutMs = 4000)
        {
            BalloonCount++;
            LastBalloonTitle = title;
            LastBalloonText = message;
            LastBalloonIcon = icon;
        }

        public void SimulateMouseClick(MouseButtons button)
        {
            MouseClicked?.Invoke(this, button);
        }

        public void SimulateBalloonClick()
        {
            BalloonTipClicked?.Invoke(this, EventArgs.Empty);
        }

        public void InvokeMenuItem(string label)
        {
            _menuHandlers[label]();
        }

        public void Dispose()
        {
            Visible = false;
        }
    }

    private sealed class FakeWin32HotkeyApi : IWin32HotkeyApi
    {
        public HashSet<uint> BlockedVirtualKeys { get; } = [];

        public Dictionary<int, uint> ActiveRegistrations { get; } = [];

        public bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk)
        {
            if (BlockedVirtualKeys.Contains(vk))
            {
                return false;
            }

            ActiveRegistrations[id] = vk;
            return true;
        }

        public bool UnregisterHotKey(IntPtr hWnd, int id)
        {
            return ActiveRegistrations.Remove(id);
        }
    }

    private sealed class ThrowingVideoClipboardPlatform : IVideoClipboardPlatform
    {
        public void SetClipboardDataObject(System.Windows.IDataObject dataObject)
        {
            throw new COMException("Simulated CLIPBRD_E_CANT_OPEN.", unchecked((int)0x800401D0));
        }

        public string? PromptSaveMp4File(string initialDirectory, string defaultFileName)
        {
            throw new IOException("Simulated save dialog I/O error.");
        }
    }
}
