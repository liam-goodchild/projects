using System.Collections.Specialized;
using System.IO;
using System.Runtime.InteropServices;
using Reticle.Core.Config;
using Reticle.Core.Video;
using WpfClipboard = System.Windows.Clipboard;
using WpfDataObject = System.Windows.DataObject;
using WpfIDataObject = System.Windows.IDataObject;

namespace Reticle.App.Services;

public interface IVideoClipboardPlatform
{
    void SetClipboardDataObject(WpfIDataObject dataObject);

    string? PromptSaveMp4File(string initialDirectory, string defaultFileName);
}

public sealed class VideoClipboardService
{
    public const string Mp4DialogFilter = "MP4 Video (*.mp4)|*.mp4";

    private readonly SettingsStore _settingsStore;
    private readonly IVideoClipboardPlatform _platform;

    public VideoClipboardService()
        : this(new SettingsStore(), WindowsVideoClipboardPlatform.Instance)
    {
    }

    public VideoClipboardService(SettingsStore settingsStore, IVideoClipboardPlatform? platform = null)
    {
        ArgumentNullException.ThrowIfNull(settingsStore);
        _settingsStore = settingsStore;
        _platform = platform ?? WindowsVideoClipboardPlatform.Instance;
    }

    public static WpfDataObject CreateFileDropDataObject(string videoFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(videoFilePath);

        string fullPath = Path.GetFullPath(videoFilePath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("Recorded video file was not found.", fullPath);
        }

        StringCollection dropList = new()
        {
            fullPath,
        };

        WpfDataObject dataObject = new();
        dataObject.SetFileDropList(dropList);
        return dataObject;
    }

    public void CopyVideoFileToClipboard(string videoFilePath)
    {
        WpfDataObject dataObject = CreateFileDropDataObject(videoFilePath);
        _platform.SetClipboardDataObject(dataObject);
    }

    public string? SaveVideoWithDialog(
        string sourceCapturePath,
        ReticleSettings settings,
        TempCaptureStore tempCaptureStore)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceCapturePath);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(tempCaptureStore);

        string fullSource = Path.GetFullPath(sourceCapturePath);
        if (!File.Exists(fullSource))
        {
            throw new FileNotFoundException("Recorded video file was not found.", fullSource);
        }

        string initialDirectory = ResolveInitialSaveDirectory(settings);
        string defaultFileName = Path.GetFileName(fullSource);
        string? selectedDestination = _platform.PromptSaveMp4File(initialDirectory, defaultFileName);
        if (string.IsNullOrWhiteSpace(selectedDestination))
        {
            return null;
        }

        string exportedPath = tempCaptureStore.ExportSaveAs(fullSource, selectedDestination, overwrite: true);
        string? savedDirectory = Path.GetDirectoryName(exportedPath);
        if (!string.IsNullOrWhiteSpace(savedDirectory))
        {
            settings.LastSavedDir = savedDirectory;
            _settingsStore.Save(settings);
        }

        return exportedPath;
    }

    private static string ResolveInitialSaveDirectory(ReticleSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.LastSavedDir) && Directory.Exists(settings.LastSavedDir))
        {
            return Path.GetFullPath(settings.LastSavedDir);
        }

        string videos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        if (!string.IsNullOrWhiteSpace(videos) && Directory.Exists(videos))
        {
            return videos;
        }

        return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    }

    private sealed class WindowsVideoClipboardPlatform : IVideoClipboardPlatform
    {
        public static readonly WindowsVideoClipboardPlatform Instance = new();

        public void SetClipboardDataObject(WpfIDataObject dataObject)
        {
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    WpfClipboard.SetDataObject(dataObject, copy: true);
                    return;
                }
                catch (COMException) when (attempt < 4)
                {
                    Thread.Sleep(25);
                }
            }
        }

        public string? PromptSaveMp4File(string initialDirectory, string defaultFileName)
        {
            Microsoft.Win32.SaveFileDialog dialog = new()
            {
                Title = "Save Screen Recording",
                Filter = Mp4DialogFilter,
                DefaultExt = ".mp4",
                FileName = defaultFileName,
                AddExtension = true,
                OverwritePrompt = true,
            };

            if (!string.IsNullOrWhiteSpace(initialDirectory) && Directory.Exists(initialDirectory))
            {
                dialog.InitialDirectory = initialDirectory;
            }

            return dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.FileName)
                ? dialog.FileName
                : null;
        }
    }
}
