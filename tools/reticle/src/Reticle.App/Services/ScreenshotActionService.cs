using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Printing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Reticle.Core.Annotations;
using Reticle.Core.Config;
using Reticle.Core.Export;

namespace Reticle.App.Services;

public sealed record SaveDialogRequest(
    string InitialDirectory,
    string DefaultFileName,
    string Filter,
    ScreenshotImageFormat DefaultFormat);

public sealed record SaveDialogSelection(
    string FilePath,
    ScreenshotImageFormat SelectedFormat);

public sealed record ScreenshotSaveResult(
    bool Saved,
    string? SavedFilePath,
    ScreenshotImageFormat Format)
{
    public static readonly ScreenshotSaveResult Cancelled = new(false, null, ScreenshotImageFormat.Png);
}

public interface IScreenshotPlatformAdapter
{
    void SetClipboardBitmap(Bitmap bitmap);

    SaveDialogSelection? PromptSaveFile(SaveDialogRequest request);

    bool PrintBitmap(Bitmap bitmap, string documentTitle);

    void LaunchExplorerSelect(string fullFilePath);
}

public sealed class ScreenshotActionService
{
    private readonly SettingsStore _settingsStore;
    private readonly IScreenshotPlatformAdapter _platform;

    public ScreenshotActionService()
        : this(new SettingsStore(), WindowsScreenshotPlatformAdapter.Instance)
    {
    }

    public ScreenshotActionService(SettingsStore settingsStore, IScreenshotPlatformAdapter? platform = null)
    {
        ArgumentNullException.ThrowIfNull(settingsStore);
        _settingsStore = settingsStore;
        _platform = platform ?? WindowsScreenshotPlatformAdapter.Instance;
    }

    public static string BuildExplorerSelectArguments(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (filePath.Contains('"'))
        {
            throw new ArgumentException("File path must not contain double-quote characters.", nameof(filePath));
        }

        string fullPath = Path.GetFullPath(filePath);
        if (fullPath.Contains('"'))
        {
            throw new ArgumentException("File path must not contain double-quote characters.", nameof(filePath));
        }

        return $"/select,\"{fullPath}\"";
    }

    public static ProcessStartInfo CreateExplorerSelectStartInfo(string filePath)
    {
        string arguments = BuildExplorerSelectArguments(filePath);
        string explorerPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "explorer.exe");

        return new ProcessStartInfo(explorerPath, arguments)
        {
            UseShellExecute = false,
        };
    }

    public void CopyToClipboard(Bitmap bitmap)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        _platform.SetClipboardBitmap(bitmap);
    }

    public void CopyAnnotatedSelection(
        Bitmap virtualScreenBitmap,
        Rectangle virtualBounds,
        Rectangle physicalSelection,
        IEnumerable<AnnotationItem> annotations)
    {
        using Bitmap composited = AnnotationRenderer.RenderCroppedSelection(
            virtualScreenBitmap,
            virtualBounds,
            physicalSelection,
            annotations);
        CopyToClipboard(composited);
    }

    public ScreenshotSaveResult SaveWithDialog(
        Bitmap bitmap,
        ReticleSettings settings,
        DateTimeOffset? timestamp = null)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        ArgumentNullException.ThrowIfNull(settings);

        ScreenshotImageFormat defaultFormat = ImageExporter.ParseFormat(settings.DefaultImageFormat);
        string initialDirectory = ResolveInitialSaveDirectory(settings);
        string defaultFileName = ImageExporter.BuildDefaultFileName(defaultFormat, timestamp);

        SaveDialogRequest request = new(
            initialDirectory,
            defaultFileName,
            ImageExporter.FileDialogFilter,
            defaultFormat);

        SaveDialogSelection? selection = _platform.PromptSaveFile(request);
        if (selection is null || string.IsNullOrWhiteSpace(selection.FilePath))
        {
            return ScreenshotSaveResult.Cancelled;
        }

        ScreenshotImageFormat resolvedFormat = ImageExporter.ResolveFormatForPath(
            selection.FilePath,
            selection.SelectedFormat);

        string savedFilePath = ImageExporter.Save(
            bitmap,
            selection.FilePath,
            resolvedFormat,
            settings.JpegQuality);

        string? savedDirectory = Path.GetDirectoryName(savedFilePath);
        if (!string.IsNullOrWhiteSpace(savedDirectory))
        {
            settings.LastSavedDir = savedDirectory;
            _settingsStore.Save(settings);
        }

        return new ScreenshotSaveResult(true, savedFilePath, resolvedFormat);
    }

    public string SaveInstant(
        Bitmap bitmap,
        ReticleSettings settings,
        DateTimeOffset? timestamp = null)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        ArgumentNullException.ThrowIfNull(settings);

        ScreenshotImageFormat format = ImageExporter.ParseFormat(settings.DefaultImageFormat);
        string targetDirectory = ResolveInstantSaveDirectory(settings);
        Directory.CreateDirectory(targetDirectory);

        string baseFileName = Path.GetFileNameWithoutExtension(ImageExporter.BuildDefaultFileName(format, timestamp));
        string extension = ImageExporter.GetDefaultExtension(format);
        string candidatePath = Path.Combine(targetDirectory, $"{baseFileName}{extension}");

        int suffix = 1;
        while (File.Exists(candidatePath))
        {
            candidatePath = Path.Combine(targetDirectory, $"{baseFileName}_{suffix}{extension}");
            suffix++;
        }

        string savedPath = ImageExporter.Save(bitmap, candidatePath, format, settings.JpegQuality);
        if (string.IsNullOrWhiteSpace(settings.LastSavedDir))
        {
            settings.LastSavedDir = targetDirectory;
            _settingsStore.Save(settings);
        }

        return savedPath;
    }

    public bool Print(Bitmap bitmap, string documentTitle = "Reticle Screenshot")
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        string safeTitle = string.IsNullOrWhiteSpace(documentTitle) ? "Reticle Screenshot" : documentTitle.Trim();
        return _platform.PrintBitmap(bitmap, safeTitle);
    }

    public bool RevealInExplorer(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        string fullPath = Path.GetFullPath(filePath);
        if (!File.Exists(fullPath))
        {
            return false;
        }

        _platform.LaunchExplorerSelect(fullPath);
        return true;
    }

    private static string ResolveInitialSaveDirectory(ReticleSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.LastSavedDir) && Directory.Exists(settings.LastSavedDir))
        {
            return Path.GetFullPath(settings.LastSavedDir);
        }

        string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        if (!string.IsNullOrWhiteSpace(pictures) && Directory.Exists(pictures))
        {
            return pictures;
        }

        return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    }

    private static string ResolveInstantSaveDirectory(ReticleSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.LastSavedDir) && Directory.Exists(settings.LastSavedDir))
        {
            return Path.GetFullPath(settings.LastSavedDir);
        }

        string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        if (!string.IsNullOrWhiteSpace(pictures))
        {
            return Path.Combine(pictures, "Reticle");
        }

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Reticle", "Screenshots");
    }

    private sealed class WindowsScreenshotPlatformAdapter : IScreenshotPlatformAdapter
    {
        public static readonly WindowsScreenshotPlatformAdapter Instance = new();

        public void SetClipboardBitmap(Bitmap bitmap)
        {
            IntPtr hBitmap = bitmap.GetHbitmap();
            try
            {
                BitmapSource bitmapSource = Imaging.CreateBitmapSourceFromHBitmap(
                    hBitmap,
                    IntPtr.Zero,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                bitmapSource.Freeze();

                for (int attempt = 0; attempt < 5; attempt++)
                {
                    try
                    {
                        System.Windows.Clipboard.SetImage(bitmapSource);
                        return;
                    }
                    catch (COMException) when (attempt < 4)
                    {
                        Thread.Sleep(25);
                    }
                }
            }
            finally
            {
                DeleteObject(hBitmap);
            }
        }

        public SaveDialogSelection? PromptSaveFile(SaveDialogRequest request)
        {
            Microsoft.Win32.SaveFileDialog dialog = new()
            {
                Title = "Save Screenshot",
                Filter = request.Filter,
                FilterIndex = ImageExporter.GetFilterIndex(request.DefaultFormat),
                FileName = request.DefaultFileName,
                AddExtension = true,
                OverwritePrompt = true,
            };

            if (!string.IsNullOrWhiteSpace(request.InitialDirectory) && Directory.Exists(request.InitialDirectory))
            {
                dialog.InitialDirectory = request.InitialDirectory;
            }

            if (dialog.ShowDialog() != true || string.IsNullOrWhiteSpace(dialog.FileName))
            {
                return null;
            }

            ScreenshotImageFormat selectedFormat = ImageExporter.FromFilterIndex(dialog.FilterIndex);
            return new SaveDialogSelection(dialog.FileName, selectedFormat);
        }

        public bool PrintBitmap(Bitmap bitmap, string documentTitle)
        {
            using PrintDocument document = new()
            {
                DocumentName = documentTitle,
            };
            document.DefaultPageSettings.Landscape = bitmap.Width > bitmap.Height;
            document.PrintPage += (_, args) =>
            {
                if (args.Graphics is null)
                {
                    args.HasMorePages = false;
                    return;
                }

                args.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                args.Graphics.SmoothingMode = SmoothingMode.HighQuality;
                args.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;

                float dpiX = bitmap.HorizontalResolution > 0f ? bitmap.HorizontalResolution : 96f;
                float dpiY = bitmap.VerticalResolution > 0f ? bitmap.VerticalResolution : 96f;
                SizeF naturalSizeHundredths = new(bitmap.Width * 100f / dpiX, bitmap.Height * 100f / dpiY);
                RectangleF fitBounds = ImageExporter.ComputeAspectFitBounds(
                    naturalSizeHundredths,
                    args.MarginBounds,
                    allowUpscale: false);

                args.Graphics.DrawImage(bitmap, fitBounds);
                args.HasMorePages = false;
            };

            using System.Windows.Forms.PrintDialog printDialog = new()
            {
                Document = document,
                UseEXDialog = true,
            };

            if (printDialog.ShowDialog() != System.Windows.Forms.DialogResult.OK)
            {
                return false;
            }

            document.Print();
            return true;
        }

        public void LaunchExplorerSelect(string fullFilePath)
        {
            Process.Start(CreateExplorerSelectStartInfo(fullFilePath));
        }

        [DllImport("gdi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteObject(IntPtr hObject);
    }
}
