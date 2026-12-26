using System.Drawing;
using Reticle.App.Services;
using Reticle.Core.Config;
using Reticle.Core.Export;
using Xunit;

namespace Reticle.Tests.Export;

public sealed class ImageExporterTests : IDisposable
{
    private readonly string _tempDir;

    public ImageExporterTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"Reticle.ExportTests.{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void Save_WritesValidPngJpegAndBmpFilesWithExpectedMagicHeaders()
    {
        using Bitmap sample = CreateDetailedBitmap(160, 120);

        string pngPath = Path.Combine(_tempDir, "capture.png");
        string jpgPath = Path.Combine(_tempDir, "capture.jpg");
        string bmpPath = Path.Combine(_tempDir, "capture.bmp");

        ImageExporter.Save(sample, pngPath);
        ImageExporter.Save(sample, jpgPath, jpegQuality: 85);
        ImageExporter.Save(sample, bmpPath);

        byte[] pngBytes = File.ReadAllBytes(pngPath);
        Assert.Equal(0x89, pngBytes[0]);
        Assert.Equal((byte)'P', pngBytes[1]);
        Assert.Equal((byte)'N', pngBytes[2]);
        Assert.Equal((byte)'G', pngBytes[3]);

        byte[] jpgBytes = File.ReadAllBytes(jpgPath);
        Assert.Equal(0xFF, jpgBytes[0]);
        Assert.Equal(0xD8, jpgBytes[1]);
        Assert.Equal(0xFF, jpgBytes[2]);

        byte[] bmpBytes = File.ReadAllBytes(bmpPath);
        Assert.Equal((byte)'B', bmpBytes[0]);
        Assert.Equal((byte)'M', bmpBytes[1]);

        using Image loadedPng = Image.FromFile(pngPath);
        Assert.Equal(160, loadedPng.Width);
        Assert.Equal(120, loadedPng.Height);
    }

    [Fact]
    public void SaveToStream_JpegQualityControlsEncodedSizeAndClampsOutOfRangeQuality()
    {
        using Bitmap detailed = CreateDetailedBitmap(320, 240);

        using MemoryStream lowQualityStream = new();
        using MemoryStream highQualityStream = new();

        ImageExporter.SaveToStream(detailed, lowQualityStream, ScreenshotImageFormat.Jpeg, jpegQuality: 5);
        ImageExporter.SaveToStream(detailed, highQualityStream, ScreenshotImageFormat.Jpeg, jpegQuality: 98);

        Assert.True(lowQualityStream.Length > 0);
        Assert.True(highQualityStream.Length > lowQualityStream.Length);

        using MemoryStream clampedLow = new();
        using MemoryStream clampedHigh = new();
        ImageExporter.SaveToStream(detailed, clampedLow, ScreenshotImageFormat.Jpeg, jpegQuality: -20);
        ImageExporter.SaveToStream(detailed, clampedHigh, ScreenshotImageFormat.Jpeg, jpegQuality: 250);
        Assert.True(clampedHigh.Length > clampedLow.Length);
    }

    [Fact]
    public void ComputeAspectFitBounds_PreservesAspectRatioCenteredWithinPrintableBounds()
    {
        RectangleF printableArea = new(50f, 50f, 800f, 1000f);

        RectangleF wideFit = ImageExporter.ComputeAspectFitBounds(
            new SizeF(1600f, 800f),
            printableArea,
            allowUpscale: false);

        Assert.Equal(800f, wideFit.Width, precision: 2);
        Assert.Equal(400f, wideFit.Height, precision: 2);
        Assert.Equal(50f, wideFit.X, precision: 2);
        Assert.Equal(350f, wideFit.Y, precision: 2);

        RectangleF smallNoUpscale = ImageExporter.ComputeAspectFitBounds(
            new SizeF(200f, 100f),
            printableArea,
            allowUpscale: false);

        Assert.Equal(200f, smallNoUpscale.Width, precision: 2);
        Assert.Equal(100f, smallNoUpscale.Height, precision: 2);
        Assert.Equal(350f, smallNoUpscale.X, precision: 2);
        Assert.Equal(500f, smallNoUpscale.Y, precision: 2);
    }

    [Fact]
    public void ScreenshotActionService_HandlesCopySaveUpdatingLastSavedDirPrintAndExplorerReveal()
    {
        string settingsPath = Path.Combine(_tempDir, "settings.json");
        SettingsStore store = new(settingsPath, startupRegistrar: null);

        string initialDir = Path.Combine(_tempDir, "InitialSaves");
        string nextSaveDir = Path.Combine(_tempDir, "ChosenFolder");
        Directory.CreateDirectory(initialDir);

        ReticleSettings settings = new()
        {
            DefaultImageFormat = "jpg",
            JpegQuality = 88,
            LastSavedDir = initialDir,
        };
        store.Save(settings);

        FakeScreenshotPlatformAdapter platform = new()
        {
            NextDialogResult = new SaveDialogSelection(
                Path.Combine(nextSaveDir, "annotated_shot.jpg"),
                ScreenshotImageFormat.Jpeg),
            PrintResult = true,
        };

        ScreenshotActionService service = new(store, platform);
        using Bitmap bitmap = CreateDetailedBitmap(120, 90);

        service.CopyToClipboard(bitmap);
        Assert.Equal(1, platform.ClipboardCopyCount);
        Assert.Equal(new Size(120, 90), platform.LastClipboardSize);

        DateTimeOffset fixedTimestamp = new(2026, 11, 30, 17, 30, 0, TimeSpan.Zero);
        ScreenshotSaveResult saveResult = service.SaveWithDialog(bitmap, settings, fixedTimestamp);

        Assert.True(saveResult.Saved);
        Assert.NotNull(saveResult.SavedFilePath);
        Assert.True(File.Exists(saveResult.SavedFilePath));
        Assert.Equal(ScreenshotImageFormat.Jpeg, saveResult.Format);
        Assert.NotNull(platform.LastSaveRequest);
        Assert.Equal(initialDir, platform.LastSaveRequest.InitialDirectory);
        Assert.Equal(ScreenshotImageFormat.Jpeg, platform.LastSaveRequest.DefaultFormat);

        Assert.Equal(Path.GetFullPath(nextSaveDir), settings.LastSavedDir);
        ReticleSettings reloaded = store.Load();
        Assert.Equal(Path.GetFullPath(nextSaveDir), reloaded.LastSavedDir);

        platform.NextDialogResult = null;
        ScreenshotSaveResult cancelled = service.SaveWithDialog(bitmap, settings, fixedTimestamp);
        Assert.False(cancelled.Saved);
        Assert.Null(cancelled.SavedFilePath);
        Assert.Equal(Path.GetFullPath(nextSaveDir), settings.LastSavedDir);

        string instantFirst = service.SaveInstant(bitmap, settings, fixedTimestamp);
        string instantSecond = service.SaveInstant(bitmap, settings, fixedTimestamp);
        Assert.True(File.Exists(instantFirst));
        Assert.True(File.Exists(instantSecond));
        Assert.NotEqual(instantFirst, instantSecond);

        Assert.True(service.Print(bitmap, "Test Capture"));
        Assert.Equal("Test Capture", platform.LastPrintTitle);

        Assert.False(service.RevealInExplorer(Path.Combine(_tempDir, "missing.png")));
        Assert.Null(platform.LastExplorerSelectPath);

        Assert.True(service.RevealInExplorer(saveResult.SavedFilePath));
        Assert.Equal(Path.GetFullPath(saveResult.SavedFilePath), platform.LastExplorerSelectPath);
        Assert.Equal(
            $"/select,\"{Path.GetFullPath(saveResult.SavedFilePath)}\"",
            ScreenshotActionService.BuildExplorerSelectArguments(saveResult.SavedFilePath));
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

    private static Bitmap CreateDetailedBitmap(int width, int height)
    {
        Bitmap bitmap = new(width, height);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int r = (x * 17 + y * 31) & 0xFF;
                int g = (x * 43 ^ y * 19) & 0xFF;
                int b = (x * 11 + y * 53) & 0xFF;
                bitmap.SetPixel(x, y, Color.FromArgb(255, r, g, b));
            }
        }

        return bitmap;
    }

    private sealed class FakeScreenshotPlatformAdapter : IScreenshotPlatformAdapter
    {
        public int ClipboardCopyCount { get; private set; }

        public Size LastClipboardSize { get; private set; }

        public SaveDialogRequest? LastSaveRequest { get; private set; }

        public SaveDialogSelection? NextDialogResult { get; set; }

        public bool PrintResult { get; set; }

        public string? LastPrintTitle { get; private set; }

        public string? LastExplorerSelectPath { get; private set; }

        public void SetClipboardBitmap(Bitmap bitmap)
        {
            ClipboardCopyCount++;
            LastClipboardSize = bitmap.Size;
        }

        public SaveDialogSelection? PromptSaveFile(SaveDialogRequest request)
        {
            LastSaveRequest = request;
            return NextDialogResult;
        }

        public bool PrintBitmap(Bitmap bitmap, string documentTitle)
        {
            LastPrintTitle = documentTitle;
            return PrintResult;
        }

        public void LaunchExplorerSelect(string fullFilePath)
        {
            LastExplorerSelectPath = fullFilePath;
        }
    }
}
