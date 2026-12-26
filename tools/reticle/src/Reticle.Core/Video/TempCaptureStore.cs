using System.Globalization;

namespace Reticle.Core.Video;

public sealed class TempCaptureStore
{
    public static readonly TimeSpan DefaultRetentionPeriod = TimeSpan.FromHours(24);

    private readonly Func<DateTimeOffset> _clock;

    public TempCaptureStore()
        : this(GetDefaultCapturesDirectory(), DefaultRetentionPeriod, () => DateTimeOffset.UtcNow)
    {
    }

    public TempCaptureStore(
        string capturesDirectory,
        TimeSpan? retentionPeriod = null,
        Func<DateTimeOffset>? clock = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(capturesDirectory);

        TimeSpan resolvedRetention = retentionPeriod ?? DefaultRetentionPeriod;
        if (resolvedRetention <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(retentionPeriod));
        }

        CapturesDirectory = Path.GetFullPath(capturesDirectory);
        RetentionPeriod = resolvedRetention;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public string CapturesDirectory { get; }

    public TimeSpan RetentionPeriod { get; }

    public static string GetDefaultCapturesDirectory()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "Reticle", "Captures");
    }

    public string AllocateCapturePath(DateTimeOffset? timestamp = null)
    {
        Directory.CreateDirectory(CapturesDirectory);

        DateTimeOffset instant = (timestamp ?? _clock()).ToLocalTime();
        string stem = $"Reticle_{instant.ToString("yyyy-MM-dd_HH-mm-ss-fff", CultureInfo.InvariantCulture)}";
        string candidate = Path.Combine(CapturesDirectory, $"{stem}.mp4");

        int suffix = 1;
        while (File.Exists(candidate))
        {
            candidate = Path.Combine(CapturesDirectory, $"{stem}_{suffix}.mp4");
            suffix++;
        }

        return candidate;
    }

    public string ExportSaveAs(string sourceCapturePath, string destinationPath, bool overwrite = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceCapturePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);

        string fullSource = Path.GetFullPath(sourceCapturePath);
        if (!File.Exists(fullSource))
        {
            throw new FileNotFoundException("Source capture file was not found.", fullSource);
        }

        string fullDestination = Path.GetFullPath(destinationPath);
        if (string.IsNullOrEmpty(Path.GetExtension(fullDestination)))
        {
            fullDestination += ".mp4";
        }

        string? destinationDir = Path.GetDirectoryName(fullDestination);
        if (!string.IsNullOrEmpty(destinationDir))
        {
            Directory.CreateDirectory(destinationDir);
        }

        if (!string.Equals(fullSource, fullDestination, StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(fullSource, fullDestination, overwrite);
        }

        return fullDestination;
    }

    public int PurgeExpiredCaptures(string? excludePath = null)
    {
        if (!Directory.Exists(CapturesDirectory))
        {
            return 0;
        }

        string? fullExclude = string.IsNullOrWhiteSpace(excludePath)
            ? null
            : Path.GetFullPath(excludePath);

        DateTimeOffset now = _clock();
        int deletedCount = 0;

        foreach (string filePath in Directory.EnumerateFiles(CapturesDirectory, "*.mp4", SearchOption.TopDirectoryOnly))
        {
            string fullCandidate = Path.GetFullPath(filePath);
            if (fullExclude is not null && string.Equals(fullCandidate, fullExclude, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                DateTimeOffset lastWriteUtc = new(File.GetLastWriteTimeUtc(fullCandidate), TimeSpan.Zero);
                if (now - lastWriteUtc > RetentionPeriod)
                {
                    File.Delete(fullCandidate);
                    deletedCount++;
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        return deletedCount;
    }
}
