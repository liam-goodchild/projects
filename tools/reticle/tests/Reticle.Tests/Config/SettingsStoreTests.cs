using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Reticle.App.Services;
using Reticle.Core.Annotations;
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
        _registryTestRoot = $@"Software\ReticleTests_{id}";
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

    [Fact]
    public void ExplorerSelect_UsesQualifiedWindowsExplorerWithoutShellExecuteAndRejectsEmbeddedQuotes()
    {
        Assert.Throws<ArgumentException>(() =>
            ScreenshotActionService.BuildExplorerSelectArguments("C:\\Captures\\bad\"quote.png"));
        Assert.Throws<ArgumentException>(() =>
            ScreenshotActionService.CreateExplorerSelectStartInfo("C:\\Captures\\bad\"quote.png"));

        string validPath = Path.Combine(_tempDir, "sample shot.png");
        var startInfo = ScreenshotActionService.CreateExplorerSelectStartInfo(validPath);
        string expectedExplorer = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "explorer.exe");

        Assert.Equal(expectedExplorer, startInfo.FileName);
        Assert.False(startInfo.UseShellExecute);
        Assert.Equal($"/select,\"{Path.GetFullPath(validPath)}\"", startInfo.Arguments);
    }

    [Fact]
    public void ApplyPixelate_NegativeStrideBottomUpBitmap_PreservesGuardCanariesAndMatchesTopDown()
    {
        const int width = 4;
        const int height = 5;
        const int stride = width * 4;
        const int imageByteCount = stride * height;
        const int guardBytes = 64;
        int totalAlloc = guardBytes + imageByteCount + guardBytes;

        IntPtr block = Marshal.AllocHGlobal(totalAlloc);
        try
        {
            byte[] rawMemory = new byte[totalAlloc];
            Array.Fill(rawMemory, (byte)0xCC);

            using Bitmap topDown = new(width, height, PixelFormat.Format32bppArgb);
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    Color c = Color.FromArgb(255, (x * 60) & 0xFF, (y * 50) & 0xFF, ((x + y) * 35) & 0xFF);
                    topDown.SetPixel(x, y, c);

                    int memoryRow = height - 1 - y;
                    int offset = guardBytes + (memoryRow * stride) + (x * 4);
                    rawMemory[offset] = c.B;
                    rawMemory[offset + 1] = c.G;
                    rawMemory[offset + 2] = c.R;
                    rawMemory[offset + 3] = c.A;
                }
            }

            Marshal.Copy(rawMemory, 0, block, totalAlloc);
            IntPtr topScan0 = IntPtr.Add(block, guardBytes + ((height - 1) * stride));

            BlurPixelateAnnotation blur = new(new Rectangle(0, 0, width, height), BlockSize: 2);
            AnnotationRenderer.RenderOnto(topDown, [blur]);

            using (Bitmap bottomUp = new(width, height, -stride, PixelFormat.Format32bppArgb, topScan0))
            {
                AnnotationRenderer.RenderOnto(bottomUp, [blur]);

                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        Assert.Equal(topDown.GetPixel(x, y), bottomUp.GetPixel(x, y));
                    }
                }
            }

            byte[] afterMemory = new byte[totalAlloc];
            Marshal.Copy(block, afterMemory, 0, totalAlloc);
            for (int i = 0; i < guardBytes; i++)
            {
                Assert.Equal(0xCC, afterMemory[i]);
                Assert.Equal(0xCC, afterMemory[guardBytes + imageByteCount + i]);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(block);
        }
    }

    [Fact]
    public void GlobalHotkeyService_IgnoresOverflowing64BitHotkeyWParamWithoutThrowing()
    {
        Exception? captured = null;
        Thread sta = new(() =>
        {
            try
            {
                using GlobalHotkeyService service = new(new NoopWin32HotkeyApi());
                int triggered = 0;
                service.HotkeyPressed += (_, _) => triggered++;
                service.ApplySettings(new ReticleSettings());

                SendMessageW(
                    service.WindowHandle,
                    GlobalHotkeyService.WmHotkey,
                    new IntPtr(0x1_0000_5100L),
                    IntPtr.Zero);

                Assert.Equal(0, triggered);
            }
            catch (Exception ex)
            {
                captured = ex;
            }
        });
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        sta.Join();

        Assert.Null(captured);
    }

    public void Dispose()
    {
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(_registryTestRoot, throwOnMissingSubKey: false);
            CleanupLegacyEmptyTestParentKey();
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

    private static void CleanupLegacyEmptyTestParentKey()
    {
        const string legacyParent = @"Software\ReticleTests";
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(legacyParent, writable: false);
        if (key is not null && key.SubKeyCount == 0 && key.ValueCount == 0)
        {
            key.Close();
            Registry.CurrentUser.DeleteSubKey(legacyParent, throwOnMissingSubKey: false);
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageW(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    private sealed class NoopWin32HotkeyApi : IWin32HotkeyApi
    {
        public bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk) => true;

        public bool UnregisterHotKey(IntPtr hWnd, int id) => true;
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
