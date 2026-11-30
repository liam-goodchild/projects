namespace Reticle.Core.Config;

public sealed record SavedSelectionBounds(int X, int Y, int Width, int Height);

public sealed class ReticleSettings
{
    public const string DefaultScreenshotHotkey = "Shift+P";
    public const string DefaultInstantFullscreenSaveHotkey = "PrintScreen";
    public const string DefaultRecordScreenHotkey = "Ctrl+Shift+R";
    public const string DefaultFormat = "png";
    public const int DefaultJpegQuality = 90;
    public const int DefaultVideoFps = 30;
    public const int DefaultAnnotationColorArgb = unchecked((int)0xFFE53935);

    public string ScreenshotHotkey { get; set; } = DefaultScreenshotHotkey;

    public bool ScreenshotHotkeyEnabled { get; set; } = true;

    public string InstantFullscreenSaveHotkey { get; set; } = DefaultInstantFullscreenSaveHotkey;

    public bool InstantFullscreenSaveHotkeyEnabled { get; set; }

    public string RecordScreenHotkey { get; set; } = DefaultRecordScreenHotkey;

    public bool RecordScreenHotkeyEnabled { get; set; } = true;

    public string DefaultImageFormat { get; set; } = DefaultFormat;

    public int JpegQuality { get; set; } = DefaultJpegQuality;

    public int VideoFps { get; set; } = DefaultVideoFps;

    public bool RunAtStartup { get; set; }

    public bool KeepSelection { get; set; }

    public SavedSelectionBounds? LastSelection { get; set; }

    public bool CaptureCursor { get; set; }

    public bool ShowCopyNotification { get; set; } = true;

    public bool ShowSaveNotification { get; set; } = true;

    public string LastSavedDir { get; set; } = string.Empty;

    public int LastAnnotationColorArgb { get; set; } = DefaultAnnotationColorArgb;

    public ReticleSettings Clone()
    {
        return new ReticleSettings
        {
            ScreenshotHotkey = ScreenshotHotkey,
            ScreenshotHotkeyEnabled = ScreenshotHotkeyEnabled,
            InstantFullscreenSaveHotkey = InstantFullscreenSaveHotkey,
            InstantFullscreenSaveHotkeyEnabled = InstantFullscreenSaveHotkeyEnabled,
            RecordScreenHotkey = RecordScreenHotkey,
            RecordScreenHotkeyEnabled = RecordScreenHotkeyEnabled,
            DefaultImageFormat = DefaultImageFormat,
            JpegQuality = JpegQuality,
            VideoFps = VideoFps,
            RunAtStartup = RunAtStartup,
            KeepSelection = KeepSelection,
            LastSelection = LastSelection,
            CaptureCursor = CaptureCursor,
            ShowCopyNotification = ShowCopyNotification,
            ShowSaveNotification = ShowSaveNotification,
            LastSavedDir = LastSavedDir,
            LastAnnotationColorArgb = LastAnnotationColorArgb,
        };
    }

    public ReticleSettings Normalize()
    {
        ScreenshotHotkey = string.IsNullOrWhiteSpace(ScreenshotHotkey)
            ? DefaultScreenshotHotkey
            : ScreenshotHotkey.Trim();

        InstantFullscreenSaveHotkey = string.IsNullOrWhiteSpace(InstantFullscreenSaveHotkey)
            ? DefaultInstantFullscreenSaveHotkey
            : InstantFullscreenSaveHotkey.Trim();

        RecordScreenHotkey = string.IsNullOrWhiteSpace(RecordScreenHotkey)
            ? DefaultRecordScreenHotkey
            : RecordScreenHotkey.Trim();

        DefaultImageFormat = NormalizeImageFormat(DefaultImageFormat);
        JpegQuality = Math.Clamp(JpegQuality, 1, 100);
        VideoFps = VideoFps <= 0 ? DefaultVideoFps : Math.Clamp(VideoFps, 1, 120);
        LastSavedDir = LastSavedDir?.Trim() ?? string.Empty;

        if (LastSelection is { Width: <= 0 } or { Height: <= 0 })
        {
            LastSelection = null;
        }

        return this;
    }

    private static string NormalizeImageFormat(string? format)
    {
        if (string.IsNullOrWhiteSpace(format))
        {
            return DefaultFormat;
        }

        string trimmed = format.Trim().TrimStart('.').ToLowerInvariant();
        return trimmed switch
        {
            "png" => "png",
            "jpg" or "jpeg" => "jpg",
            "bmp" => "bmp",
            _ => DefaultFormat,
        };
    }
}
