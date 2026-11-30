using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Reticle.Core.Config;
using Reticle.Core.Hotkeys;

namespace Reticle.App.Windows;

public enum OptionsTab
{
    General = 0,
    Hotkeys = 1,
    Formats = 2,
}

public sealed class OptionsWindow : Form
{
    private const int VkLWin = 0x5B;
    private const int VkRWin = 0x5C;

    private readonly ReticleSettings _targetSettings;
    private readonly SettingsStore _settingsStore;
    private readonly Font _dialogFont;

    private readonly TabControl _tabControl;
    private readonly Label _conflictBannerLabel;
    private readonly Label _validationLabel;

    private readonly CheckBox _runAtStartupCheck;
    private readonly CheckBox _keepSelectionCheck;
    private readonly CheckBox _captureCursorCheck;
    private readonly CheckBox _showCopyNotificationCheck;
    private readonly CheckBox _showSaveNotificationCheck;

    private readonly CheckBox _screenshotHotkeyEnabledCheck;
    private readonly TextBox _screenshotHotkeyBox;
    private readonly CheckBox _instantSaveHotkeyEnabledCheck;
    private readonly TextBox _instantSaveHotkeyBox;
    private readonly CheckBox _recordHotkeyEnabledCheck;
    private readonly TextBox _recordHotkeyBox;

    private readonly ComboBox _defaultFormatCombo;
    private readonly NumericUpDown _jpegQualityUpDown;
    private readonly NumericUpDown _videoFpsUpDown;

    public OptionsWindow(
        ReticleSettings currentSettings,
        SettingsStore settingsStore,
        OptionsTab initialTab = OptionsTab.General,
        string? conflictBanner = null)
    {
        ArgumentNullException.ThrowIfNull(currentSettings);
        ArgumentNullException.ThrowIfNull(settingsStore);

        _targetSettings = currentSettings;
        _settingsStore = settingsStore;
        UpdatedSettings = currentSettings.Clone();

        Text = "Reticle Options";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(490, 390);
        _dialogFont = new Font("Segoe UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);
        Font = _dialogFont;

        _conflictBannerLabel = new Label
        {
            AutoSize = false,
            Dock = DockStyle.Top,
            Height = 36,
            Padding = new Padding(10, 8, 10, 4),
            BackColor = Color.FromArgb(255, 254, 243, 199),
            ForeColor = Color.FromArgb(255, 146, 64, 14),
            Text = conflictBanner?.Trim() ?? string.Empty,
            Visible = !string.IsNullOrWhiteSpace(conflictBanner),
        };

        _tabControl = new TabControl
        {
            Dock = DockStyle.Fill,
        };

        TabPage generalPage = new("General")
        {
            Padding = new Padding(14),
        };
        _runAtStartupCheck = CreateCheckBox("Run Reticle when Windows starts", 14);
        _keepSelectionCheck = CreateCheckBox("Remember previous selection region", 48);
        _captureCursorCheck = CreateCheckBox("Include mouse cursor in captures and recordings", 82);
        _showCopyNotificationCheck = CreateCheckBox("Show notification when copied to clipboard", 116);
        _showSaveNotificationCheck = CreateCheckBox("Show notification when saved to disk", 150);
        generalPage.Controls.AddRange(
        [
            _runAtStartupCheck,
            _keepSelectionCheck,
            _captureCursorCheck,
            _showCopyNotificationCheck,
            _showSaveNotificationCheck,
        ]);

        TabPage hotkeysPage = new("Hotkeys")
        {
            Padding = new Padding(14),
        };
        Label hotkeyHint = new()
        {
            Text = "Click a shortcut box and press your desired key combination:",
            Location = new Point(14, 12),
            AutoSize = true,
        };
        (_screenshotHotkeyEnabledCheck, _screenshotHotkeyBox) = CreateHotkeyRow(
            hotkeysPage,
            "Take Screenshot",
            HotkeyAction.TakeScreenshot,
            top: 46);
        (_instantSaveHotkeyEnabledCheck, _instantSaveHotkeyBox) = CreateHotkeyRow(
            hotkeysPage,
            "Instant Fullscreen Save",
            HotkeyAction.InstantFullscreenSave,
            top: 90);
        (_recordHotkeyEnabledCheck, _recordHotkeyBox) = CreateHotkeyRow(
            hotkeysPage,
            "Record Screen",
            HotkeyAction.RecordScreen,
            top: 134);

        Button resetHotkeysButton = new()
        {
            Text = "Restore Defaults",
            Location = new Point(14, 184),
            Size = new Size(130, 30),
        };
        resetHotkeysButton.Click += (_, _) =>
        {
            _screenshotHotkeyEnabledCheck.Checked = true;
            _screenshotHotkeyBox.Text = ReticleSettings.DefaultScreenshotHotkey;
            _instantSaveHotkeyEnabledCheck.Checked = false;
            _instantSaveHotkeyBox.Text = ReticleSettings.DefaultInstantFullscreenSaveHotkey;
            _recordHotkeyEnabledCheck.Checked = true;
            _recordHotkeyBox.Text = ReticleSettings.DefaultRecordScreenHotkey;
            ValidateCurrentInputs();
        };
        hotkeysPage.Controls.Add(hotkeyHint);
        hotkeysPage.Controls.Add(resetHotkeysButton);

        TabPage formatsPage = new("Formats")
        {
            Padding = new Padding(14),
        };

        Label formatLabel = new()
        {
            Text = "Default screenshot format:",
            Location = new Point(14, 22),
            AutoSize = true,
        };
        _defaultFormatCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Location = new Point(230, 18),
            Width = 140,
        };
        _defaultFormatCombo.Items.AddRange(["PNG (.png)", "JPEG (.jpg)", "Bitmap (.bmp)"]);

        Label jpegLabel = new()
        {
            Text = "JPEG quality (1 - 100):",
            Location = new Point(14, 66),
            AutoSize = true,
        };
        _jpegQualityUpDown = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 100,
            Location = new Point(230, 62),
            Width = 100,
        };

        Label fpsLabel = new()
        {
            Text = "Screen recording frame rate (FPS):",
            Location = new Point(14, 110),
            AutoSize = true,
        };
        _videoFpsUpDown = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 120,
            Location = new Point(230, 106),
            Width = 100,
        };

        formatsPage.Controls.AddRange(
        [
            formatLabel,
            _defaultFormatCombo,
            jpegLabel,
            _jpegQualityUpDown,
            fpsLabel,
            _videoFpsUpDown,
        ]);

        _tabControl.TabPages.Add(generalPage);
        _tabControl.TabPages.Add(hotkeysPage);
        _tabControl.TabPages.Add(formatsPage);

        Panel bottomPanel = new()
        {
            Dock = DockStyle.Bottom,
            Height = 76,
            Padding = new Padding(12, 6, 12, 10),
        };

        _validationLabel = new Label
        {
            AutoSize = false,
            Location = new Point(12, 4),
            Size = new Size(464, 26),
            ForeColor = Color.FromArgb(255, 185, 28, 28),
            Text = string.Empty,
        };

        Button saveButton = new()
        {
            Text = "Save",
            Location = new Point(296, 36),
            Size = new Size(86, 30),
        };
        saveButton.Click += (_, _) =>
        {
            if (TryApplyAndSave())
            {
                DialogResult = DialogResult.OK;
                Close();
            }
        };

        Button cancelButton = new()
        {
            Text = "Cancel",
            DialogResult = DialogResult.Cancel,
            Location = new Point(390, 36),
            Size = new Size(86, 30),
        };

        bottomPanel.Controls.Add(_validationLabel);
        bottomPanel.Controls.Add(saveButton);
        bottomPanel.Controls.Add(cancelButton);

        AcceptButton = saveButton;
        CancelButton = cancelButton;

        Controls.Add(_tabControl);
        Controls.Add(_conflictBannerLabel);
        Controls.Add(bottomPanel);

        LoadFromSettings(currentSettings);
        SelectedTab = initialTab;
    }

    public OptionsTab SelectedTab
    {
        get => (OptionsTab)_tabControl.SelectedIndex;
        set => _tabControl.SelectedIndex = Math.Clamp((int)value, 0, _tabControl.TabPages.Count - 1);
    }

    public string ConflictBannerText => _conflictBannerLabel.Text;

    public string ValidationMessage => _validationLabel.Text;

    public ReticleSettings UpdatedSettings { get; private set; }

    public void SetGeneralOptions(
        bool runAtStartup,
        bool keepSelection,
        bool captureCursor,
        bool showCopyNotification,
        bool showSaveNotification)
    {
        _runAtStartupCheck.Checked = runAtStartup;
        _keepSelectionCheck.Checked = keepSelection;
        _captureCursorCheck.Checked = captureCursor;
        _showCopyNotificationCheck.Checked = showCopyNotification;
        _showSaveNotificationCheck.Checked = showSaveNotification;
    }

    public void SetHotkeyInput(HotkeyAction action, bool enabled, string gesture)
    {
        switch (action)
        {
            case HotkeyAction.TakeScreenshot:
                _screenshotHotkeyEnabledCheck.Checked = enabled;
                _screenshotHotkeyBox.Text = gesture;
                break;

            case HotkeyAction.InstantFullscreenSave:
                _instantSaveHotkeyEnabledCheck.Checked = enabled;
                _instantSaveHotkeyBox.Text = gesture;
                break;

            case HotkeyAction.RecordScreen:
                _recordHotkeyEnabledCheck.Checked = enabled;
                _recordHotkeyBox.Text = gesture;
                break;
        }

        ValidateCurrentInputs();
    }

    public bool CaptureHotkeyKeystroke(HotkeyAction action, Keys keyData, bool winPressed)
    {
        if (!HotkeyBinding.TryFromKeyData(keyData, winPressed, out HotkeyBinding binding))
        {
            return false;
        }

        string formatted = binding.Format();
        switch (action)
        {
            case HotkeyAction.TakeScreenshot:
                _screenshotHotkeyBox.Text = formatted;
                break;

            case HotkeyAction.InstantFullscreenSave:
                _instantSaveHotkeyBox.Text = formatted;
                break;

            case HotkeyAction.RecordScreen:
                _recordHotkeyBox.Text = formatted;
                break;

            default:
                return false;
        }

        ValidateCurrentInputs();
        return true;
    }

    public void SetFormatOptions(string defaultFormat, int jpegQuality, int videoFps)
    {
        string normalized = (defaultFormat ?? string.Empty).Trim().TrimStart('.').ToLowerInvariant();
        _defaultFormatCombo.SelectedIndex = normalized switch
        {
            "jpg" or "jpeg" => 1,
            "bmp" => 2,
            _ => 0,
        };
        _jpegQualityUpDown.Value = Math.Clamp(jpegQuality, 1, 100);
        _videoFpsUpDown.Value = Math.Clamp(videoFps, 1, 120);
    }

    public bool TryApplyAndSave()
    {
        ReticleSettings draft = BuildDraftSettings();
        HotkeyValidationResult validation = HotkeyBinding.ValidateSettings(draft);
        if (!validation.IsValid)
        {
            _validationLabel.Text = validation.Errors[0];
            SelectedTab = OptionsTab.Hotkeys;
            return false;
        }

        _validationLabel.Text = string.Empty;
        draft.Normalize();
        ApplyToTarget(draft, _targetSettings);
        _settingsStore.Save(_targetSettings);
        UpdatedSettings = _targetSettings.Clone();
        return true;
    }

    private void LoadFromSettings(ReticleSettings settings)
    {
        ReticleSettings normalized = settings.Clone().Normalize();

        _runAtStartupCheck.Checked = normalized.RunAtStartup;
        _keepSelectionCheck.Checked = normalized.KeepSelection;
        _captureCursorCheck.Checked = normalized.CaptureCursor;
        _showCopyNotificationCheck.Checked = normalized.ShowCopyNotification;
        _showSaveNotificationCheck.Checked = normalized.ShowSaveNotification;

        _screenshotHotkeyEnabledCheck.Checked = normalized.ScreenshotHotkeyEnabled;
        _screenshotHotkeyBox.Text = normalized.ScreenshotHotkey;

        _instantSaveHotkeyEnabledCheck.Checked = normalized.InstantFullscreenSaveHotkeyEnabled;
        _instantSaveHotkeyBox.Text = normalized.InstantFullscreenSaveHotkey;

        _recordHotkeyEnabledCheck.Checked = normalized.RecordScreenHotkeyEnabled;
        _recordHotkeyBox.Text = normalized.RecordScreenHotkey;

        SetFormatOptions(normalized.DefaultImageFormat, normalized.JpegQuality, normalized.VideoFps);
        _validationLabel.Text = string.Empty;
    }

    private ReticleSettings BuildDraftSettings()
    {
        ReticleSettings draft = _targetSettings.Clone();
        draft.RunAtStartup = _runAtStartupCheck.Checked;
        draft.KeepSelection = _keepSelectionCheck.Checked;
        draft.CaptureCursor = _captureCursorCheck.Checked;
        draft.ShowCopyNotification = _showCopyNotificationCheck.Checked;
        draft.ShowSaveNotification = _showSaveNotificationCheck.Checked;

        draft.ScreenshotHotkeyEnabled = _screenshotHotkeyEnabledCheck.Checked;
        draft.ScreenshotHotkey = _screenshotHotkeyBox.Text.Trim();

        draft.InstantFullscreenSaveHotkeyEnabled = _instantSaveHotkeyEnabledCheck.Checked;
        draft.InstantFullscreenSaveHotkey = _instantSaveHotkeyBox.Text.Trim();

        draft.RecordScreenHotkeyEnabled = _recordHotkeyEnabledCheck.Checked;
        draft.RecordScreenHotkey = _recordHotkeyBox.Text.Trim();

        draft.DefaultImageFormat = _defaultFormatCombo.SelectedIndex switch
        {
            1 => "jpg",
            2 => "bmp",
            _ => "png",
        };
        draft.JpegQuality = (int)_jpegQualityUpDown.Value;
        draft.VideoFps = (int)_videoFpsUpDown.Value;
        return draft;
    }

    private static void ApplyToTarget(ReticleSettings source, ReticleSettings destination)
    {
        destination.ScreenshotHotkey = source.ScreenshotHotkey;
        destination.ScreenshotHotkeyEnabled = source.ScreenshotHotkeyEnabled;
        destination.InstantFullscreenSaveHotkey = source.InstantFullscreenSaveHotkey;
        destination.InstantFullscreenSaveHotkeyEnabled = source.InstantFullscreenSaveHotkeyEnabled;
        destination.RecordScreenHotkey = source.RecordScreenHotkey;
        destination.RecordScreenHotkeyEnabled = source.RecordScreenHotkeyEnabled;
        destination.DefaultImageFormat = source.DefaultImageFormat;
        destination.JpegQuality = source.JpegQuality;
        destination.VideoFps = source.VideoFps;
        destination.RunAtStartup = source.RunAtStartup;
        destination.KeepSelection = source.KeepSelection;
        destination.CaptureCursor = source.CaptureCursor;
        destination.ShowCopyNotification = source.ShowCopyNotification;
        destination.ShowSaveNotification = source.ShowSaveNotification;
    }

    private void ValidateCurrentInputs()
    {
        HotkeyValidationResult validation = HotkeyBinding.ValidateSettings(BuildDraftSettings());
        _validationLabel.Text = validation.IsValid ? string.Empty : validation.Errors[0];
    }

    private static CheckBox CreateCheckBox(string text, int top)
    {
        return new CheckBox
        {
            Text = text,
            Location = new Point(14, top),
            AutoSize = true,
        };
    }

    private (CheckBox EnabledCheck, TextBox GestureBox) CreateHotkeyRow(
        Control parent,
        string label,
        HotkeyAction action,
        int top)
    {
        CheckBox checkBox = new()
        {
            Text = label,
            Location = new Point(14, top + 3),
            Size = new Size(215, 24),
        };

        TextBox textBox = new()
        {
            Location = new Point(236, top),
            Size = new Size(205, 26),
        };

        checkBox.CheckedChanged += (_, _) =>
        {
            textBox.Enabled = checkBox.Checked;
            ValidateCurrentInputs();
        };

        textBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Tab)
            {
                return;
            }

            e.SuppressKeyPress = true;
            bool winDown = (GetAsyncKeyState(VkLWin) & 0x8000) != 0
                || (GetAsyncKeyState(VkRWin) & 0x8000) != 0;
            CaptureHotkeyKeystroke(action, e.KeyData, winDown);
        };

        textBox.KeyUp += (_, e) =>
        {
            if (e.KeyCode != Keys.PrintScreen)
            {
                return;
            }

            e.Handled = true;
            bool winDown = (GetAsyncKeyState(VkLWin) & 0x8000) != 0
                || (GetAsyncKeyState(VkRWin) & 0x8000) != 0;
            CaptureHotkeyKeystroke(action, e.KeyData, winDown);
        };

        textBox.TextChanged += (_, _) => ValidateCurrentInputs();

        parent.Controls.Add(checkBox);
        parent.Controls.Add(textBox);
        return (checkBox, textBox);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _dialogFont.Dispose();
        }

        base.Dispose(disposing);
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);
}
