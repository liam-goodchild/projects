using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Reticle.App.Overlay;
using Reticle.App.Recording;
using Reticle.App.Services;
using Reticle.App.Windows;
using Reticle.Core.Capture;
using Reticle.Core.Config;
using Reticle.Core.Hotkeys;
using Reticle.Core.Video;

namespace Reticle.App.Tray;

public interface ITrayIconHost : IDisposable
{
    event EventHandler<MouseButtons>? MouseClicked;

    event EventHandler? BalloonTipClicked;

    bool Visible { get; set; }

    void Configure(Icon icon, string tooltip, IReadOnlyList<(string Label, Action? OnClick)> menuItems);

    void ShowBalloon(string title, string message, ToolTipIcon icon, int timeoutMs = 4000);
}

public sealed class VideoRecordingRequestedEventArgs : EventArgs
{
    public VideoRecordingRequestedEventArgs(Rectangle selectedRegion, ReticleSettings settings)
    {
        SelectedRegion = selectedRegion;
        Settings = settings;
    }

    public Rectangle SelectedRegion { get; }

    public ReticleSettings Settings { get; }
}

public sealed class TrayApplicationContext : ApplicationContext
{
    private enum PendingBalloonKind
    {
        None = 0,
        OpenHotkeyOptions = 1,
        RevealSavedFile = 2,
    }

    private readonly SettingsStore _settingsStore;
    private readonly TempCaptureStore _tempCaptureStore;
    private readonly IScreenBitmapCapturer _screenCapturer;
    private readonly ScreenshotActionService _actionService;
    private readonly VideoClipboardService _videoClipboardService;
    private readonly ITrayIconHost _trayHost;
    private readonly GlobalHotkeyService _hotkeyService;
    private readonly Icon _trayIcon;
    private readonly Func<OverlayMode, ReticleSettings, CaptureOverlayResult> _overlayRunner;
    private readonly Func<ReticleSettings, string?, bool> _optionsLauncher;
    private readonly Action _aboutLauncher;
    private readonly Action<Rectangle, ReticleSettings> _videoRecordingStarter;
    private readonly Func<RecordingSessionController, RecordingCompletionResult?> _recordingSessionRunner;
    private readonly Func<RecordingCompletionResult, ReticleSettings, VideoPreviewOutcome> _videoPreviewRunner;

    private ReticleSettings _settings;
    private OptionsWindow? _openOptionsWindow;
    private CaptureOverlayWindow? _activeOverlayWindow;
    private RecordingControlBarWindow? _activeRecordingBarWindow;
    private VideoPreviewWindow? _activeVideoPreviewWindow;
    private bool _isOptionsOpen;
    private bool _isOverlayActive;
    private PendingBalloonKind _pendingBalloonKind;
    private string? _pendingBalloonPayload;
    private bool _disposed;

    public TrayApplicationContext()
        : this(
            new SettingsStore(),
            new TempCaptureStore(),
            new ScreenBitmapCapturer(),
            null,
            null,
            null)
    {
    }

    public TrayApplicationContext(
        SettingsStore settingsStore,
        TempCaptureStore tempCaptureStore,
        IScreenBitmapCapturer screenCapturer,
        ScreenshotActionService? actionService = null,
        ITrayIconHost? trayHost = null,
        IWin32HotkeyApi? hotkeyApi = null,
        Func<OverlayMode, ReticleSettings, CaptureOverlayResult>? overlayRunner = null,
        Func<ReticleSettings, string?, bool>? optionsLauncher = null,
        Action? aboutLauncher = null,
        Action<Rectangle, ReticleSettings>? videoRecordingStarter = null,
        VideoClipboardService? videoClipboardService = null,
        Func<RecordingSessionController, RecordingCompletionResult?>? recordingSessionRunner = null,
        Func<RecordingCompletionResult, ReticleSettings, VideoPreviewOutcome>? videoPreviewRunner = null)
    {
        ArgumentNullException.ThrowIfNull(settingsStore);
        ArgumentNullException.ThrowIfNull(tempCaptureStore);
        ArgumentNullException.ThrowIfNull(screenCapturer);

        _settingsStore = settingsStore;
        _tempCaptureStore = tempCaptureStore;
        _screenCapturer = screenCapturer;
        _actionService = actionService ?? new ScreenshotActionService(settingsStore);
        _videoClipboardService = videoClipboardService ?? new VideoClipboardService(settingsStore);
        _trayHost = trayHost ?? new NotifyIconTrayHost();
        _hotkeyService = new GlobalHotkeyService(hotkeyApi);
        _overlayRunner = overlayRunner ?? RunDefaultCaptureOverlay;
        _optionsLauncher = optionsLauncher ?? RunDefaultOptionsDialog;
        _aboutLauncher = aboutLauncher ?? ShowDefaultAboutDialog;
        _recordingSessionRunner = recordingSessionRunner ?? RunDefaultRecordingSession;
        _videoPreviewRunner = videoPreviewRunner ?? RunDefaultVideoPreview;
        _videoRecordingStarter = videoRecordingStarter ?? RunVideoRecordingWorkflow;

        _settings = _settingsStore.Load();
        _tempCaptureStore.PurgeExpiredCaptures();

        _trayIcon = TrayIconFactory.CreateTrayIcon(32);
        _trayHost.Configure(
            _trayIcon,
            "Reticle - Screenshot & Screen Recorder",
            [
                ("Take Screenshot", StartScreenshotCapture),
                ("Record Screen", StartVideoCapture),
                ("-", null),
                ("Options", () => OpenOptions()),
                ("About", ShowAbout),
                ("-", null),
                ("Exit", ExitApplication),
            ]);

        _trayHost.MouseClicked += OnTrayMouseClicked;
        _trayHost.BalloonTipClicked += OnBalloonTipClicked;
        _hotkeyService.HotkeyPressed += (_, action) => ExecuteHotkeyAction(action);

        ApplyHotkeysAndWarnOnConflict();
    }

    public event EventHandler<VideoRecordingRequestedEventArgs>? VideoRecordingRequested;

    public ReticleSettings CurrentSettings => _settings;

    public HotkeyRegistrationReport? LastHotkeyReport { get; private set; }

    public void StartScreenshotCapture()
    {
        LaunchOverlay(OverlayMode.Screenshot);
    }

    public void StartVideoCapture()
    {
        LaunchOverlay(OverlayMode.Video);
    }

    public void ExecuteInstantFullscreenSave()
    {
        try
        {
            using Bitmap fullscreenBitmap = _screenCapturer.CaptureVirtualScreen(_settings.CaptureCursor);
            string savedPath = _actionService.SaveInstant(fullscreenBitmap, _settings);
            NotifyScreenshotSavedIfEnabled(savedPath);
        }
        catch (Exception ex)
        {
            ShowErrorBalloon($"Unable to save fullscreen screenshot: {ex.Message}");
        }
    }

    public void ExecuteHotkeyAction(HotkeyAction action)
    {
        switch (action)
        {
            case HotkeyAction.TakeScreenshot:
                StartScreenshotCapture();
                break;

            case HotkeyAction.InstantFullscreenSave:
                ExecuteInstantFullscreenSave();
                break;

            case HotkeyAction.RecordScreen:
                StartVideoCapture();
                break;
        }
    }

    public void OpenOptions(string? conflictWarning = null)
    {
        if (_isOptionsOpen)
        {
            if (_openOptionsWindow is { IsDisposed: false })
            {
                if (!string.IsNullOrWhiteSpace(conflictWarning))
                {
                    _openOptionsWindow.SelectedTab = OptionsTab.Hotkeys;
                }

                _openOptionsWindow.Activate();
            }

            return;
        }

        _isOptionsOpen = true;
        _hotkeyService.UnregisterAll();
        bool saved = false;
        try
        {
            saved = _optionsLauncher(_settings, conflictWarning);
        }
        finally
        {
            _isOptionsOpen = false;
            if (saved)
            {
                _settings = _settingsStore.Load();
            }

            ApplyHotkeysAndWarnOnConflict();
        }
    }

    public void ShowAbout()
    {
        _aboutLauncher();
    }

    public void ExitApplication()
    {
        _hotkeyService.UnregisterAll();
        CloseOpenWindows();
        _trayHost.Visible = false;
        ExitThread();
    }

    protected override void ExitThreadCore()
    {
        CleanupResources();
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            CleanupResources();
        }

        base.Dispose(disposing);
    }

    private void LaunchOverlay(OverlayMode initialMode)
    {
        if (_isOverlayActive)
        {
            return;
        }

        _isOverlayActive = true;
        try
        {
            CaptureOverlayResult result = _overlayRunner(initialMode, _settings);
            switch (result.Outcome)
            {
                case OverlayOutcome.CopiedScreenshot:
                    if (_settings.ShowCopyNotification)
                    {
                        _pendingBalloonKind = PendingBalloonKind.None;
                        _pendingBalloonPayload = null;
                        _trayHost.ShowBalloon(
                            "Reticle",
                            "Screenshot copied to clipboard.",
                            ToolTipIcon.Info);
                    }

                    break;

                case OverlayOutcome.SavedScreenshot:
                    NotifyScreenshotSavedIfEnabled(result.SavedFilePath);
                    break;

                case OverlayOutcome.StartVideoRecording:
                    if (result.SelectedRegion.HasValue)
                    {
                        Rectangle region = result.SelectedRegion.Value;
                        _videoRecordingStarter(region, _settings);
                        VideoRecordingRequested?.Invoke(
                            this,
                            new VideoRecordingRequestedEventArgs(region, _settings));
                    }

                    break;
            }
        }
        catch (Exception ex)
        {
            ShowErrorBalloon($"Capture failed: {ex.Message}");
        }
        finally
        {
            _isOverlayActive = false;
        }
    }

    private void RunVideoRecordingWorkflow(Rectangle selectedRegion, ReticleSettings settings)
    {
        try
        {
            RecordingCompletionResult? completion;
            using (RecordingSessionController controller = new(
                selectedRegion,
                settings.VideoFps,
                settings.CaptureCursor,
                _screenCapturer,
                _tempCaptureStore))
            {
                completion = _recordingSessionRunner(controller);
            }

            if (completion is null || !File.Exists(completion.OutputPath))
            {
                return;
            }

            VideoPreviewOutcome previewOutcome = _videoPreviewRunner(completion, settings);
            if (!string.IsNullOrWhiteSpace(previewOutcome.SavedFilePath))
            {
                NotifyScreenshotSavedIfEnabled(previewOutcome.SavedFilePath);
            }
            else if (previewOutcome.CopiedToClipboard && settings.ShowCopyNotification)
            {
                _pendingBalloonKind = PendingBalloonKind.None;
                _pendingBalloonPayload = null;
                _trayHost.ShowBalloon(
                    "Reticle",
                    "Video copied to clipboard.",
                    ToolTipIcon.Info);
            }
        }
        catch (Exception ex)
        {
            ShowErrorBalloon($"Screen recording failed: {ex.Message}");
        }
    }

    private RecordingCompletionResult? RunDefaultRecordingSession(RecordingSessionController controller)
    {
        Rectangle virtualBounds = _screenCapturer.GetVirtualScreenBounds();
        RecordingControlBarWindow controlBar = new(controller, virtualBounds, manageBorderWindow: true);
        _activeRecordingBarWindow = controlBar;
        try
        {
            controlBar.ShowDialog();
            return controlBar.CompletionResult;
        }
        finally
        {
            _activeRecordingBarWindow = null;
        }
    }

    private VideoPreviewOutcome RunDefaultVideoPreview(RecordingCompletionResult completion, ReticleSettings settings)
    {
        VideoPreviewWindow preview = new(
            completion,
            settings,
            _settingsStore,
            _tempCaptureStore,
            _videoClipboardService);
        _activeVideoPreviewWindow = preview;
        try
        {
            preview.ShowDialog();
            return preview.BuildOutcome();
        }
        finally
        {
            _activeVideoPreviewWindow = null;
        }
    }

    private CaptureOverlayResult RunDefaultCaptureOverlay(OverlayMode initialMode, ReticleSettings settings)
    {
        Rectangle virtualBounds = _screenCapturer.GetVirtualScreenBounds();
        using Bitmap frozenDesktop = _screenCapturer.CaptureVirtualScreen(settings.CaptureCursor);
        CaptureOverlayWindow overlay = new(
            frozenDesktop,
            virtualBounds,
            settings,
            _settingsStore,
            _actionService,
            initialMode);
        _activeOverlayWindow = overlay;
        try
        {
            overlay.ShowDialog();
            return overlay.Result;
        }
        finally
        {
            _activeOverlayWindow = null;
        }
    }

    private bool RunDefaultOptionsDialog(ReticleSettings settings, string? conflictWarning)
    {
        if (_openOptionsWindow is { IsDisposed: false })
        {
            if (!string.IsNullOrWhiteSpace(conflictWarning))
            {
                _openOptionsWindow.SelectedTab = OptionsTab.Hotkeys;
            }

            _openOptionsWindow.Activate();
            return false;
        }

        OptionsTab initialTab = string.IsNullOrWhiteSpace(conflictWarning)
            ? OptionsTab.General
            : OptionsTab.Hotkeys;

        using OptionsWindow dialog = new(settings, _settingsStore, initialTab, conflictWarning);
        _openOptionsWindow = dialog;
        try
        {
            return dialog.ShowDialog() == DialogResult.OK;
        }
        finally
        {
            _openOptionsWindow = null;
        }
    }

    private static void ShowDefaultAboutDialog()
    {
        MessageBox.Show(
            "Reticle\n\nPortable screenshot, inline annotation, and silent MP4 screen recording utility.\nLocal-only execution with zero network activity.",
            "About Reticle",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
    }

    private void NotifyScreenshotSavedIfEnabled(string? savedFilePath)
    {
        if (!_settings.ShowSaveNotification || string.IsNullOrWhiteSpace(savedFilePath))
        {
            return;
        }

        _pendingBalloonKind = PendingBalloonKind.RevealSavedFile;
        _pendingBalloonPayload = savedFilePath;
        _trayHost.ShowBalloon(
            "Reticle",
            $"Saved to {Path.GetFileName(savedFilePath)}. Click to show in Explorer.",
            ToolTipIcon.Info);
    }

    private void ApplyHotkeysAndWarnOnConflict()
    {
        HotkeyRegistrationReport report = _hotkeyService.ApplySettings(_settings);
        LastHotkeyReport = report;
        if (!report.HasFailures)
        {
            return;
        }

        string details = string.Join(" ", report.Failures.Select(f => f.Reason));
        _pendingBalloonKind = PendingBalloonKind.OpenHotkeyOptions;
        _pendingBalloonPayload = details;
        _trayHost.ShowBalloon(
            "Reticle Hotkey Conflict",
            $"{details} Click to open Options.",
            ToolTipIcon.Warning);
    }

    private void OnTrayMouseClicked(object? sender, MouseButtons button)
    {
        if (button == MouseButtons.Left)
        {
            StartScreenshotCapture();
        }
    }

    private void OnBalloonTipClicked(object? sender, EventArgs e)
    {
        PendingBalloonKind kind = _pendingBalloonKind;
        string? payload = _pendingBalloonPayload;
        _pendingBalloonKind = PendingBalloonKind.None;
        _pendingBalloonPayload = null;

        switch (kind)
        {
            case PendingBalloonKind.OpenHotkeyOptions:
                OpenOptions(payload);
                break;

            case PendingBalloonKind.RevealSavedFile:
                try
                {
                    _actionService.RevealInExplorer(payload);
                }
                catch (Exception ex)
                {
                    ShowErrorBalloon($"Unable to open Explorer: {ex.Message}");
                }

                break;
        }
    }

    private void ShowErrorBalloon(string message)
    {
        _pendingBalloonKind = PendingBalloonKind.None;
        _pendingBalloonPayload = null;
        _trayHost.ShowBalloon("Reticle Error", message, ToolTipIcon.Error);
    }

    private void CloseOpenWindows()
    {
        CloseFormQuietly(_openOptionsWindow);
        CloseWpfWindowQuietly(_activeOverlayWindow);
        CloseWpfWindowQuietly(_activeRecordingBarWindow);
        CloseWpfWindowQuietly(_activeVideoPreviewWindow);

        if (System.Windows.Application.Current is { } app && app.Dispatcher.CheckAccess())
        {
            System.Windows.Window[] windows = app.Windows.Cast<System.Windows.Window>().ToArray();
            foreach (System.Windows.Window window in windows)
            {
                if (window is CaptureOverlayWindow
                    or RecordingControlBarWindow
                    or RecordingBorderWindow
                    or VideoPreviewWindow)
                {
                    CloseWpfWindowQuietly(window);
                }
            }
        }
    }

    private static void CloseFormQuietly(Form? form)
    {
        if (form is null || form.IsDisposed)
        {
            return;
        }

        try
        {
            form.Close();
        }
        catch
        {
        }
    }

    private static void CloseWpfWindowQuietly(System.Windows.Window? window)
    {
        if (window is null)
        {
            return;
        }

        try
        {
            window.Close();
        }
        catch
        {
        }
    }

    private void CleanupResources()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _trayHost.MouseClicked -= OnTrayMouseClicked;
        _trayHost.BalloonTipClicked -= OnBalloonTipClicked;
        _hotkeyService.Dispose();
        _trayHost.Dispose();
        _trayIcon.Dispose();
    }

    private sealed class NotifyIconTrayHost : ITrayIconHost
    {
        private readonly NotifyIcon _notifyIcon;
        private readonly ContextMenuStrip _menu;

        public NotifyIconTrayHost()
        {
            _menu = new ContextMenuStrip();
            _notifyIcon = new NotifyIcon
            {
                ContextMenuStrip = _menu,
            };

            _notifyIcon.MouseClick += (_, e) => MouseClicked?.Invoke(this, e.Button);
            _notifyIcon.BalloonTipClicked += (_, _) => BalloonTipClicked?.Invoke(this, EventArgs.Empty);
        }

        public event EventHandler<MouseButtons>? MouseClicked;

        public event EventHandler? BalloonTipClicked;

        public bool Visible
        {
            get => _notifyIcon.Visible;
            set => _notifyIcon.Visible = value;
        }

        public void Configure(Icon icon, string tooltip, IReadOnlyList<(string Label, Action? OnClick)> menuItems)
        {
            _menu.Items.Clear();
            foreach ((string label, Action? onClick) in menuItems)
            {
                if (onClick is null)
                {
                    _menu.Items.Add(new ToolStripSeparator());
                    continue;
                }

                ToolStripMenuItem item = new(label);
                item.Click += (_, _) => onClick();
                _menu.Items.Add(item);
            }

            _notifyIcon.Icon = icon;
            _notifyIcon.Text = tooltip.Length <= 63 ? tooltip : tooltip[..63];
            _notifyIcon.Visible = true;
        }

        public void ShowBalloon(string title, string message, ToolTipIcon icon, int timeoutMs = 4000)
        {
            _notifyIcon.ShowBalloonTip(timeoutMs, title, message, icon);
        }

        public void Dispose()
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _menu.Dispose();
        }
    }
}
