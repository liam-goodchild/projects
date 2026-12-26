using Reticle.Core.Video;
using Xunit;

namespace Reticle.Tests.Video;

public sealed class TempCaptureStoreTests : IDisposable
{
    private readonly string _tempDir;

    public TempCaptureStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"Reticle.CaptureStoreTests.{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void GetDefaultCapturesDirectory_TargetsLocalAppDataReticleCaptures()
    {
        string defaultDir = TempCaptureStore.GetDefaultCapturesDirectory();
        string expectedSuffix = Path.Combine("Reticle", "Captures");

        Assert.EndsWith(expectedSuffix, defaultDir, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            defaultDir,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AllocateCapturePath_CreatesDirectoryAndGeneratesUniqueTimestampedMp4Paths()
    {
        string capturesDir = Path.Combine(_tempDir, "Captures");
        DateTimeOffset fixedNow = new(2026, 11, 30, 14, 25, 36, 120, TimeSpan.Zero);
        TempCaptureStore store = new(capturesDir, clock: () => fixedNow);

        string firstPath = store.AllocateCapturePath();
        File.WriteAllBytes(firstPath, [1, 2, 3]);
        string secondPath = store.AllocateCapturePath();

        Assert.True(Directory.Exists(capturesDir));
        Assert.Equal(".mp4", Path.GetExtension(firstPath));
        Assert.StartsWith(capturesDir, firstPath, StringComparison.OrdinalIgnoreCase);
        Assert.NotEqual(firstPath, secondPath);
        Assert.Equal(".mp4", Path.GetExtension(secondPath));
    }

    [Fact]
    public void ExportSaveAs_CopiesCaptureToDestinationDirectoryAndPreservesSource()
    {
        string capturesDir = Path.Combine(_tempDir, "Captures");
        TempCaptureStore store = new(capturesDir);
        string sourcePath = store.AllocateCapturePath();
        byte[] payload = [0x00, 0x00, 0x00, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p'];
        File.WriteAllBytes(sourcePath, payload);

        string exportPath = Path.Combine(_tempDir, "Exported", "SavedClip.mp4");
        string exported = store.ExportSaveAs(sourcePath, exportPath);

        Assert.Equal(Path.GetFullPath(exportPath), exported);
        Assert.True(File.Exists(sourcePath));
        Assert.True(File.Exists(exportPath));
        Assert.Equal(payload, File.ReadAllBytes(exportPath));
    }

    [Fact]
    public void PurgeExpiredCaptures_DeletesOnlyMp4FilesOlderThan24HoursAndRespectsExcludedPath()
    {
        string capturesDir = Path.Combine(_tempDir, "Retention");
        Directory.CreateDirectory(capturesDir);

        DateTimeOffset now = new(2026, 11, 30, 18, 0, 0, TimeSpan.Zero);
        TempCaptureStore store = new(capturesDir, TimeSpan.FromHours(24), () => now);

        string expiredClip = Path.Combine(capturesDir, "expired.mp4");
        string boundaryFreshClip = Path.Combine(capturesDir, "fresh.mp4");
        string excludedExpiredClip = Path.Combine(capturesDir, "active_excluded.mp4");
        string unrelatedNote = Path.Combine(capturesDir, "readme.txt");

        File.WriteAllBytes(expiredClip, [1]);
        File.SetLastWriteTimeUtc(expiredClip, now.AddHours(-25).UtcDateTime);

        File.WriteAllBytes(boundaryFreshClip, [2]);
        File.SetLastWriteTimeUtc(boundaryFreshClip, now.AddHours(-12).UtcDateTime);

        File.WriteAllBytes(excludedExpiredClip, [3]);
        File.SetLastWriteTimeUtc(excludedExpiredClip, now.AddHours(-30).UtcDateTime);

        File.WriteAllText(unrelatedNote, "keep");
        File.SetLastWriteTimeUtc(unrelatedNote, now.AddHours(-48).UtcDateTime);

        int deletedCount = store.PurgeExpiredCaptures(excludePath: excludedExpiredClip);

        Assert.Equal(1, deletedCount);
        Assert.False(File.Exists(expiredClip));
        Assert.True(File.Exists(boundaryFreshClip));
        Assert.True(File.Exists(excludedExpiredClip));
        Assert.True(File.Exists(unrelatedNote));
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
}
