using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Reticle.Core.Video;

public sealed class Mp4FrameWriter : IDisposable
{
    private readonly long _frameDurationHns;
    private readonly byte[] _frameScratch;
    private readonly uint _streamIndex;
    private IMFSinkWriter? _sinkWriter;
    private bool _mfStarted;
    private bool _isPaused;
    private bool _completed;
    private bool _abandoned;
    private bool _disposed;
    private TimeSpan _pauseStartedAt;
    private TimeSpan _accumulatedPauseDuration;
    private long _lastSampleTimeHns = -1;

    public Mp4FrameWriter(string outputPath, int width, int height, int fps = 30, int? bitrate = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(fps);

        OutputPath = Path.GetFullPath(outputPath);
        string? directory = Path.GetDirectoryName(OutputPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        Width = AlignDimensionEven(width);
        Height = AlignDimensionEven(height);
        Fps = fps;
        _frameDurationHns = Math.Max(1L, 10_000_000L / fps);
        _frameScratch = new byte[checked(Width * Height * 4)];

        uint targetBitrate = bitrate is > 0
            ? (uint)bitrate.Value
            : (uint)Math.Clamp((long)Width * Height * Fps / 8L, 500_000L, 25_000_000L);

        IMFAttributes? writerAttributes = null;
        IMFMediaType? outputMediaType = null;
        IMFMediaType? inputMediaType = null;

        try
        {
            MfInterop.CheckHr(MfInterop.MFStartup(MfInterop.MfVersion, MfInterop.MfStartupNoSocket), "MFStartup");
            _mfStarted = true;

            MfInterop.CheckHr(MfInterop.MFCreateAttributes(out writerAttributes, 2), "MFCreateAttributes");
            Guid hwKey = MfInterop.MfReadwriteEnableHardwareTransforms;
            Guid containerKey = MfInterop.MfTranscodeContainerType;
            Guid mpeg4Container = MfInterop.MfTranscodeContainerTypeMpeg4;
            MfInterop.CheckHr(writerAttributes.SetUINT32(ref hwKey, 1), "SetHardwareTransforms");
            MfInterop.CheckHr(writerAttributes.SetGUID(ref containerKey, ref mpeg4Container), "SetContainerType");

            MfInterop.CheckHr(
                MfInterop.MFCreateSinkWriterFromURL(OutputPath, IntPtr.Zero, writerAttributes, out IMFSinkWriter sinkWriter),
                "MFCreateSinkWriterFromURL");
            _sinkWriter = sinkWriter;

            MfInterop.CheckHr(MfInterop.MFCreateMediaType(out outputMediaType), "MFCreateOutputMediaType");
            ConfigureCommonVideoType(outputMediaType, MfInterop.MfVideoFormatH264, Width, Height, Fps);
            Guid bitrateKey = MfInterop.MfMtAvgBitrate;
            MfInterop.CheckHr(outputMediaType.SetUINT32(ref bitrateKey, targetBitrate), "SetBitrate");

            MfInterop.CheckHr(_sinkWriter.AddStream(outputMediaType, out _streamIndex), "AddStream");

            MfInterop.CheckHr(MfInterop.MFCreateMediaType(out inputMediaType), "MFCreateInputMediaType");
            ConfigureCommonVideoType(inputMediaType, MfInterop.MfVideoFormatRgb32, Width, Height, Fps);

            MfInterop.CheckHr(_sinkWriter.SetInputMediaType(_streamIndex, inputMediaType, null), "SetInputMediaType");
            MfInterop.CheckHr(_sinkWriter.BeginWriting(), "BeginWriting");
        }
        catch
        {
            ReleaseResources();
            throw;
        }
        finally
        {
            if (inputMediaType is not null) Marshal.ReleaseComObject(inputMediaType);
            if (outputMediaType is not null) Marshal.ReleaseComObject(outputMediaType);
            if (writerAttributes is not null) Marshal.ReleaseComObject(writerAttributes);
        }
    }

    public string OutputPath { get; }

    public int Width { get; }

    public int Height { get; }

    public int Fps { get; }

    public bool IsPaused => _isPaused;

    public int FramesWritten { get; private set; }

    public static int AlignDimensionEven(int dimension)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dimension);
        return dimension < 2 ? 2 : (dimension & ~1);
    }

    public static Rectangle AlignCaptureBounds(Rectangle selection, Rectangle virtualBounds)
    {
        if (virtualBounds.Width < 2 || virtualBounds.Height < 2)
        {
            throw new ArgumentOutOfRangeException(nameof(virtualBounds));
        }

        int left = Math.Clamp(selection.Left, virtualBounds.Left, virtualBounds.Right - 1);
        int top = Math.Clamp(selection.Top, virtualBounds.Top, virtualBounds.Bottom - 1);
        int right = Math.Clamp(Math.Max(left + 1, selection.Right), virtualBounds.Left + 1, virtualBounds.Right);
        int bottom = Math.Clamp(Math.Max(top + 1, selection.Bottom), virtualBounds.Top + 1, virtualBounds.Bottom);

        int width = right - left;
        int height = bottom - top;

        if (width < 2)
        {
            width = 2;
            if (left + width > virtualBounds.Right)
            {
                left = virtualBounds.Right - width;
            }
        }
        else
        {
            width &= ~1;
        }

        if (height < 2)
        {
            height = 2;
            if (top + height > virtualBounds.Bottom)
            {
                top = virtualBounds.Bottom - height;
            }
        }
        else
        {
            height &= ~1;
        }

        return new Rectangle(left, top, width, height);
    }

    public TimeSpan GetCompensatedTimestamp(TimeSpan wallElapsed)
    {
        TimeSpan effectiveWall = _isPaused && wallElapsed > _pauseStartedAt
            ? _pauseStartedAt
            : wallElapsed;
        TimeSpan compensated = effectiveWall - _accumulatedPauseDuration;
        return compensated < TimeSpan.Zero ? TimeSpan.Zero : compensated;
    }

    public void Pause(TimeSpan wallElapsed)
    {
        EnsureWritableState();
        if (_isPaused)
        {
            return;
        }

        _isPaused = true;
        _pauseStartedAt = wallElapsed;
    }

    public void Resume(TimeSpan wallElapsed)
    {
        EnsureWritableState();
        if (!_isPaused)
        {
            return;
        }

        if (wallElapsed > _pauseStartedAt)
        {
            _accumulatedPauseDuration += wallElapsed - _pauseStartedAt;
        }

        _isPaused = false;
    }

    public void WriteFrame(Bitmap bitmap, TimeSpan wallElapsed)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        EnsureWritableState();
        if (_isPaused)
        {
            return;
        }

        int lockWidth = Math.Min(bitmap.Width, Width);
        int lockHeight = Math.Min(bitmap.Height, Height);
        BitmapData bitmapData = bitmap.LockBits(
            new Rectangle(0, 0, lockWidth, lockHeight),
            ImageLockMode.ReadOnly,
            PixelFormat.Format32bppArgb);

        try
        {
            PackTopDownFromPointer(bitmapData.Scan0, lockWidth, lockHeight, bitmapData.Stride);
        }
        finally
        {
            bitmap.UnlockBits(bitmapData);
        }

        WriteScratchSample(wallElapsed);
    }

    public void WriteBgraFrame(
        ReadOnlySpan<byte> bgraPixels,
        int sourceWidth,
        int sourceHeight,
        int sourceStride,
        TimeSpan wallElapsed)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sourceWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sourceHeight);
        long minStride = checked((long)sourceWidth * 4L);
        if (sourceStride < minStride)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceStride));
        }

        long requiredBytes = checked(((long)(sourceHeight - 1) * sourceStride) + minStride);
        if (bgraPixels.Length < requiredBytes)
        {
            throw new ArgumentException("Source pixel buffer is smaller than the declared dimensions and stride.", nameof(bgraPixels));
        }

        EnsureWritableState();
        if (_isPaused)
        {
            return;
        }

        Array.Clear(_frameScratch);
        int copyWidthBytes = checked(Math.Min(sourceWidth, Width) * 4);
        int copyHeight = Math.Min(sourceHeight, Height);
        int destStride = checked(Width * 4);

        for (int srcY = 0; srcY < copyHeight; srcY++)
        {
            int destY = Height - 1 - srcY;
            ReadOnlySpan<byte> srcRow = bgraPixels.Slice(checked((int)((long)srcY * sourceStride)), copyWidthBytes);
            Span<byte> destRow = _frameScratch.AsSpan(checked(destY * destStride), copyWidthBytes);
            srcRow.CopyTo(destRow);
        }

        WriteScratchSample(wallElapsed);
    }

    public void Complete()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_completed || _abandoned)
        {
            return;
        }

        _completed = true;
        if (_sinkWriter is not null)
        {
            MfInterop.CheckHr(_sinkWriter.Finalize_(), "Finalize");
        }
    }

    public void Abandon()
    {
        if (_disposed || _completed || _abandoned)
        {
            return;
        }

        _abandoned = true;
        ReleaseResources();

        try
        {
            if (File.Exists(OutputPath))
            {
                File.Delete(OutputPath);
            }
        }
        catch
        {
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        if (!_completed && !_abandoned && FramesWritten > 0 && _sinkWriter is not null)
        {
            try
            {
                _sinkWriter.Finalize_();
                _completed = true;
            }
            catch
            {
            }
        }

        _disposed = true;
        ReleaseResources();
    }

    private static void ConfigureCommonVideoType(IMFMediaType mediaType, Guid subtype, int width, int height, int fps)
    {
        Guid majorKey = MfInterop.MfMtMajorType;
        Guid videoMajor = MfInterop.MfMediaTypeVideo;
        Guid subtypeKey = MfInterop.MfMtSubtype;
        Guid interlaceKey = MfInterop.MfMtInterlaceMode;
        Guid frameSizeKey = MfInterop.MfMtFrameSize;
        Guid frameRateKey = MfInterop.MfMtFrameRate;
        Guid aspectKey = MfInterop.MfMtPixelAspectRatio;

        MfInterop.CheckHr(mediaType.SetGUID(ref majorKey, ref videoMajor), "SetMajorType");
        MfInterop.CheckHr(mediaType.SetGUID(ref subtypeKey, ref subtype), "SetSubtype");
        MfInterop.CheckHr(mediaType.SetUINT32(ref interlaceKey, MfInterop.MfVideoInterlaceProgressive), "SetInterlaceMode");
        MfInterop.CheckHr(mediaType.SetUINT64(ref frameSizeKey, MfInterop.Pack2UInt32AsUInt64((uint)width, (uint)height)), "SetFrameSize");
        MfInterop.CheckHr(mediaType.SetUINT64(ref frameRateKey, MfInterop.Pack2UInt32AsUInt64((uint)fps, 1u)), "SetFrameRate");
        MfInterop.CheckHr(mediaType.SetUINT64(ref aspectKey, MfInterop.Pack2UInt32AsUInt64(1u, 1u)), "SetAspectRatio");
    }

    private void PackTopDownFromPointer(IntPtr scan0, int sourceWidth, int sourceHeight, int sourceStride)
    {
        Array.Clear(_frameScratch);
        int copyWidthBytes = checked(Math.Min(sourceWidth, Width) * 4);
        int copyHeight = Math.Min(sourceHeight, Height);
        int destStride = checked(Width * 4);

        for (int srcY = 0; srcY < copyHeight; srcY++)
        {
            int destY = Height - 1 - srcY;
            IntPtr rowPtr = scan0 + checked((nint)srcY * sourceStride);
            Marshal.Copy(rowPtr, _frameScratch, checked(destY * destStride), copyWidthBytes);
        }
    }

    private void WriteScratchSample(TimeSpan wallElapsed)
    {
        if (_sinkWriter is null)
        {
            throw new InvalidOperationException("Sink writer is not initialized.");
        }

        long compensatedHns = GetCompensatedTimestamp(wallElapsed).Ticks;
        long sampleTimeHns = _lastSampleTimeHns < 0
            ? compensatedHns
            : Math.Max(compensatedHns, _lastSampleTimeHns + 1);

        IMFMediaBuffer? mediaBuffer = null;
        IMFSample? sample = null;

        try
        {
            MfInterop.CheckHr(MfInterop.MFCreateMemoryBuffer((uint)_frameScratch.Length, out mediaBuffer), "MFCreateMemoryBuffer");
            MfInterop.CheckHr(mediaBuffer.Lock(out IntPtr bufferPtr, out uint maxLen, out _), "Lock");
            try
            {
                if (bufferPtr == IntPtr.Zero || maxLen < (uint)_frameScratch.Length)
                {
                    throw new InvalidOperationException("Media Foundation buffer lock returned an invalid pointer or insufficient capacity.");
                }

                Marshal.Copy(_frameScratch, 0, bufferPtr, _frameScratch.Length);
            }
            finally
            {
                mediaBuffer.Unlock();
            }

            MfInterop.CheckHr(mediaBuffer.SetCurrentLength((uint)_frameScratch.Length), "SetCurrentLength");
            MfInterop.CheckHr(MfInterop.MFCreateSample(out sample), "MFCreateSample");
            MfInterop.CheckHr(sample.AddBuffer(mediaBuffer), "AddBuffer");
            MfInterop.CheckHr(sample.SetSampleTime(sampleTimeHns), "SetSampleTime");
            MfInterop.CheckHr(sample.SetSampleDuration(_frameDurationHns), "SetSampleDuration");

            MfInterop.CheckHr(_sinkWriter.WriteSample(_streamIndex, sample), "WriteSample");
            _lastSampleTimeHns = sampleTimeHns;
            FramesWritten++;
        }
        finally
        {
            if (sample is not null) Marshal.ReleaseComObject(sample);
            if (mediaBuffer is not null) Marshal.ReleaseComObject(mediaBuffer);
        }
    }

    private void EnsureWritableState()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_completed || _abandoned)
        {
            throw new InvalidOperationException("Cannot write frames after the recording has ended.");
        }
    }

    private void ReleaseResources()
    {
        if (_sinkWriter is not null)
        {
            Marshal.ReleaseComObject(_sinkWriter);
            _sinkWriter = null;
        }

        if (_mfStarted)
        {
            MfInterop.MFShutdown();
            _mfStarted = false;
        }
    }
}
