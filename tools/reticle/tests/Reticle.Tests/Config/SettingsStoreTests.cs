using Microsoft.Win32;
using Reticle.Core.Config;
using Xunit;

namespace Reticle.Tests.Config;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _registryTestRoot;

    public SettingsStoreTests()
    {
        string id = Guid.NewGuid().ToString("N");
        _tempDir = Path.Combine(Path.GetTempPath(), $"Reticle.SettingsTests.{id}");
        Directory.CreateDirectory(_tempDir);
        _registryTestRoot = $@"Software\ReticleTests\{id}";
    }

    [Fact]
    public void ReticleSettings_HasExpectedDefaultsAndZeroCloudProperties()
    {
        ReticleSettings defaults = new();

        Assert.Equal("Shift+P", defaults.ScreenshotHotkey);
        Assert.True(defaults.ScreenshotHotkeyEnabled);
        Assert.Equal("PrintScreen", defaults.InstantFullscreenSaveHotkey);
        Assert.False(defaults.InstantFullscreenSaveHotkeyEnabled);
        Assert.Equal("Ctrl+Shift+R", defaults.RecordScreenHotkey);
        Assert.True(defaults.RecordScreenHotkeyEnabled);
        Assert.Equal(90, defaults.JpegQuality);
        Assert.Equal(30, defaults.VideoFps);
        Assert.Equal("png", defaults.DefaultImageFormat);
        Assert.False(defaults.RunAtStartup);
        Assert.False(defaults.KeepSelection);
        Assert.False(defaults.CaptureCursor);
        Assert.True(defaults.ShowCopyNotification);
        Assert.True(defaults.ShowSaveNotification);

        string[] propertyNames = typeof(ReticleSettings)
            .GetProperties()
            .Select(p => p.Name)
            .ToArray();

        Assert.DoesNotContain(propertyNames, name =>
            name.Contains("Proxy", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Upload", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Cloud", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Account", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Telemetry", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void GetDefaultSettingsPath_TargetsAppDataReticleSettingsJson()
    {
        string defaultPath = SettingsStore.GetDefaultSettingsPath();
        string expectedSuffix = Path.Combine("Reticle", "settings.json");

        Assert.EndsWith(expectedSuffix, defaultPath, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            defaultPath,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Load_WhenFileDoesNotExist_ReturnsDefaultSettings()
    {
        string settingsPath = Path.Combine(_tempDir, "missing", "settings.json");
        SettingsStore store = new(settingsPath);

        ReticleSettings loaded = store.Load();

        Assert.Equal("Shift+P", loaded.ScreenshotHotkey);
        Assert.Equal(90, loaded.JpegQuality);
        Assert.Equal(30, loaded.VideoFps);
        Assert.False(File.Exists(settingsPath));
    }

    [Fact]
    public void SaveAndLoad_RoundTripsAllUserSettingsAndClampsOutOfRangeValues()
    {
        string settingsPath = Path.Combine(_tempDir, "Config", "settings.json");
        FakeStartupRegistrar registrar = new();
        SettingsStore store = new(settingsPath, registrar, () => @"C:\Tools\Reticle\Reticle.exe");

        ReticleSettings custom = new()
        {
            ScreenshotHotkey = "Ctrl+Alt+S",
            ScreenshotHotkeyEnabled = true,
            InstantFullscreenSaveHotkey = "F12",
            InstantFullscreenSaveHotkeyEnabled = true,
            RecordScreenHotkey = "Ctrl+Shift+V",
            RecordScreenHotkeyEnabled = false,
            DefaultImageFormat = "JPG",
            JpegQuality = 150,
            VideoFps = 60,
            RunAtStartup = true,
            KeepSelection = true,
            LastSelection = new SavedSelectionBounds(100, 200, 640, 480),
            CaptureCursor = true,
            ShowCopyNotification = false,
            ShowSaveNotification = true,
            LastSavedDir = @"C:\Users\Test\Pictures",
        };

        store.Save(custom);

        Assert.True(File.Exists(settingsPath));
        Assert.True(registrar.IsRegistered());
        Assert.Equal(@"C:\Tools\Reticle\Reticle.exe", registrar.LastExecutablePath);

        ReticleSettings reloaded = store.Load();

        Assert.Equal("Ctrl+Alt+S", reloaded.ScreenshotHotkey);
        Assert.True(reloaded.ScreenshotHotkeyEnabled);
        Assert.Equal("F12", reloaded.InstantFullscreenSaveHotkey);
        Assert.True(reloaded.InstantFullscreenSaveHotkeyEnabled);
        Assert.Equal("Ctrl+Shift+V", reloaded.RecordScreenHotkey);
        Assert.False(reloaded.RecordScreenHotkeyEnabled);
        Assert.Equal("jpg", reloaded.DefaultImageFormat);
        Assert.Equal(100, reloaded.JpegQuality);
        Assert.Equal(60, reloaded.VideoFps);
        Assert.True(reloaded.RunAtStartup);
        Assert.True(reloaded.KeepSelection);
        Assert.Equal(new SavedSelectionBounds(100, 200, 640, 480), reloaded.LastSelection);
        Assert.True(reloaded.CaptureCursor);
        Assert.False(reloaded.ShowCopyNotification);
        Assert.True(reloaded.ShowSaveNotification);
        Assert.Equal(@"C:\Users\Test\Pictures", reloaded.LastSavedDir);
    }

    [Fact]
    public void Load_WhenJsonIsCorrupted_ReturnsDefaultsWithoutThrowing()
    {
        string settingsPath = Path.Combine(_tempDir, "corrupt.json");
        File.WriteAllText(settingsPath, "{ invalid json :::");
        SettingsStore store = new(settingsPath);

        ReticleSettings loaded = store.Load();

        Assert.Equal("Shift+P", loaded.ScreenshotHotkey);
        Assert.Equal(90, loaded.JpegQuality);
        Assert.Equal(30, loaded.VideoFps);
    }

    [Fact]
    public void HkcuStartupRegistrar_SetsQuotesAndRemovesValueUnderCurrentUserSubKey()
    {
        Assert.Equal(@"Software\Microsoft\Windows\CurrentVersion\Run", HkcuStartupRegistrar.DefaultRunSubKeyPath);
        Assert.Equal("Reticle", HkcuStartupRegistrar.DefaultValueName);

        string isolatedSubKey = $@"{_registryTestRoot}\Run";
        HkcuStartupRegistrar registrar = new(isolatedSubKey, "Reticle");
        string exePath = @"C:\Local Files\Reticle\Reticle.exe";

        Assert.False(registrar.IsRegistered());

        registrar.SetStartup(true, exePath);
        Assert.True(registrar.IsRegistered());

        using (RegistryKey? key = Registry.CurrentUser.OpenSubKey(isolatedSubKey, writable: false))
        {
            Assert.NotNull(key);
            Assert.Equal($"\"{exePath}\"", key!.GetValue("Reticle"));
        }

        registrar.SetStartup(false, exePath);
        Assert.False(registrar.IsRegistered());

        using (RegistryKey? key = Registry.CurrentUser.OpenSubKey(isolatedSubKey, writable: false))
        {
            Assert.NotNull(key);
            Assert.Null(key!.GetValue("Reticle"));
        }
    }

    public void Dispose()
    {
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(_registryTestRoot, throwOnMissingSubKey: false);
        }
        catch
        {
        }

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

    private sealed class FakeStartupRegistrar : IStartupRegistrar
    {
        private bool _registered;

        public string? LastExecutablePath { get; private set; }

        public bool IsRegistered() => _registered;

        public void SetStartup(bool enabled, string executablePath)
        {
            _registered = enabled;
            LastExecutablePath = executablePath;
        }
    }
}
