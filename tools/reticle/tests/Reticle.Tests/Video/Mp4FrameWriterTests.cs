using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Reticle.Core.Video;
using Xunit;

namespace Reticle.Tests.Video;

public sealed class Mp4FrameWriterTests : IDisposable
{
    private readonly string _tempDir;

    public Mp4FrameWriterTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"Reticle.Mp4Tests.{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Theory]
    [InlineData(320, 320)]
    [InlineData(321, 320)]
    [InlineData(1919, 1918)]
    [InlineData(1, 2)]
    public void AlignDimensionEven_ProducesValidEvenDimensions(int input, int expected)
    {
        Assert.Equal(expected, Mp4FrameWriter.AlignDimensionEven(input));
    }

    [Fact]
    public void AlignCaptureBounds_ClampsOddSelectionInsideVirtualScreen()
    {
        Rectangle virtualScreen = new(-1920, 0, 3840, 1080);
        Rectangle oddSelection = new(1919, 1079, 1, 1);

        Rectangle aligned = Mp4FrameWriter.AlignCaptureBounds(oddSelection, virtualScreen);

        Assert.Equal(0, aligned.Width % 2);
        Assert.Equal(0, aligned.Height % 2);
        Assert.True(aligned.Width >= 2);
        Assert.True(aligned.Height >= 2);
        Assert.True(virtualScreen.Contains(aligned));
    }

    [Fact]
    public void WriteFrame_EncodesPlayableH264Mp4FromOddSizedBitmapsWithTopDownOrientation()
    {
        string outputPath = Path.Combine(_tempDir, "odd_region.mp4");

        using (Mp4FrameWriter writer = new(outputPath, width: 321, height: 241, fps: 30))
        {
            Assert.Equal(320, writer.Width);
            Assert.Equal(240, writer.Height);

            using Bitmap frame = CreateSplitColorBitmap(321, 241, Color.FromArgb(255, 240, 10, 10), Color.FromArgb(255, 10, 20, 240));
            for (int i = 0; i < 15; i++)
            {
                writer.WriteFrame(frame, TimeSpan.FromMilliseconds(i * 33.333));
            }

            Assert.Equal(15, writer.FramesWritten);
            writer.Complete();
        }

        Assert.True(File.Exists(outputPath));
        byte[] fileBytes = File.ReadAllBytes(outputPath);
        Assert.True(fileBytes.Length > 256);
        Assert.Equal((byte)'f', fileBytes[4]);
        Assert.Equal((byte)'t', fileBytes[5]);
        Assert.Equal((byte)'y', fileBytes[6]);
        Assert.Equal((byte)'p', fileBytes[7]);

        DecodedVideoProbe probe = ProbeEncodedMp4(outputPath);
        Assert.Equal(MfInterop.MfVideoFormatH264, probe.NativeSubtype);
        Assert.Equal(320u, probe.Width);
        Assert.Equal(240u, probe.Height);
        Assert.Equal(15, probe.SampleTimestampsHns.Count);

        Assert.True(probe.FirstFrameTopPixel.R > 170 && probe.FirstFrameTopPixel.B < 80, $"Expected red top pixel, got {probe.FirstFrameTopPixel}");
        Assert.True(probe.FirstFrameBottomPixel.B > 170 && probe.FirstFrameBottomPixel.R < 80, $"Expected blue bottom pixel, got {probe.FirstFrameBottomPixel}");
    }

    [Fact]
    public void WriteBgraFrame_HandlesNonTightPaddedSourceStride()
    {
        string outputPath = Path.Combine(_tempDir, "padded_stride.mp4");
        int sourceWidth = 163;
        int sourceHeight = 123;
        int sourceStride = (sourceWidth * 4) + 28;
        byte[] buffer = new byte[sourceStride * sourceHeight];

        for (int y = 0; y < sourceHeight; y++)
        {
            for (int x = 0; x < sourceWidth; x++)
            {
                int offset = (y * sourceStride) + (x * 4);
                buffer[offset] = 30;
                buffer[offset + 1] = 210;
                buffer[offset + 2] = 40;
                buffer[offset + 3] = 255;
            }
        }

        using (Mp4FrameWriter writer = new(outputPath, sourceWidth, sourceHeight, fps: 24))
        {
            Assert.Equal(162, writer.Width);
            Assert.Equal(122, writer.Height);

            for (int i = 0; i < 8; i++)
            {
                writer.WriteBgraFrame(buffer, sourceWidth, sourceHeight, sourceStride, TimeSpan.FromMilliseconds(i * 41.667));
            }

            writer.Complete();
        }

        DecodedVideoProbe probe = ProbeEncodedMp4(outputPath);
        Assert.Equal(162u, probe.Width);
        Assert.Equal(122u, probe.Height);
        Assert.Equal(8, probe.SampleTimestampsHns.Count);
        Assert.True(probe.FirstFrameTopPixel.G > 150, $"Expected green pixel, got {probe.FirstFrameTopPixel}");
    }

    [Fact]
    public void PauseAndResume_CompensatesPresentationTimestampsAndIgnoresFramesWhilePaused()
    {
        string outputPath = Path.Combine(_tempDir, "paused_timeline.mp4");

        using (Mp4FrameWriter writer = new(outputPath, width: 160, height: 120, fps: 10))
        {
            using Bitmap frame = CreateSplitColorBitmap(160, 120, Color.White, Color.Black);

            writer.WriteFrame(frame, TimeSpan.Zero);
            writer.WriteFrame(frame, TimeSpan.FromMilliseconds(100));

            writer.Pause(TimeSpan.FromMilliseconds(200));
            Assert.True(writer.IsPaused);
            writer.WriteFrame(frame, TimeSpan.FromMilliseconds(2500));
            Assert.Equal(2, writer.FramesWritten);

            writer.Resume(TimeSpan.FromMilliseconds(5200));
            Assert.False(writer.IsPaused);

            writer.WriteFrame(frame, TimeSpan.FromMilliseconds(5200));
            writer.WriteFrame(frame, TimeSpan.FromMilliseconds(5300));
            Assert.Equal(4, writer.FramesWritten);

            writer.Complete();
        }

        DecodedVideoProbe probe = ProbeEncodedMp4(outputPath);
        Assert.Equal(4, probe.SampleTimestampsHns.Count);

        double[] timestampsMs = probe.SampleTimestampsHns.Select(t => t / 10_000.0).OrderBy(t => t).ToArray();
        Assert.InRange(timestampsMs[0], 0, 5);
        Assert.InRange(timestampsMs[1], 90, 110);
        Assert.InRange(timestampsMs[2], 190, 210);
        Assert.InRange(timestampsMs[3], 290, 310);

        (byte topLuma, byte bottomLuma) = ProbeFirstFrameNv12Luma(outputPath);
        Assert.True(topLuma > 200, $"Expected bright top luma in raw H.264 NV12 output, got {topLuma}");
        Assert.True(bottomLuma < 40, $"Expected dark bottom luma in raw H.264 NV12 output, got {bottomLuma}");
    }

    [Fact]
    public void Abandon_ReleasesSinkAndDeletesIncompleteMp4File()
    {
        string outputPath = Path.Combine(_tempDir, "abandoned.mp4");

        using (Mp4FrameWriter writer = new(outputPath, width: 160, height: 120, fps: 30))
        {
            using Bitmap frame = CreateSplitColorBitmap(160, 120, Color.White, Color.Black);
            writer.WriteFrame(frame, TimeSpan.Zero);
            writer.Abandon();
        }

        Assert.False(File.Exists(outputPath));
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

    private static Bitmap CreateSplitColorBitmap(int width, int height, Color topColor, Color bottomColor)
    {
        Bitmap bmp = new(width, height, PixelFormat.Format32bppArgb);
        using Graphics g = Graphics.FromImage(bmp);
        int half = height / 2;
        using SolidBrush topBrush = new(topColor);
        using SolidBrush bottomBrush = new(bottomColor);
        g.FillRectangle(topBrush, 0, 0, width, half);
        g.FillRectangle(bottomBrush, 0, half, width, height - half);
        return bmp;
    }

    private static DecodedVideoProbe ProbeEncodedMp4(string filePath)
    {
        MfInterop.CheckHr(MfInterop.MFStartup(MfInterop.MfVersion, MfInterop.MfStartupNoSocket), "MFStartup");
        IMFAttributes? readerAttrs = null;
        IMFSourceReader? reader = null;
        IMFMediaType? nativeType = null;
        IMFMediaType? rgbRequestType = null;
        IMFMediaType? currentType = null;

        try
        {
            MfInterop.CheckHr(MfInterop.MFCreateAttributes(out readerAttrs, 1), "MFCreateAttributes");
            Guid enableProc = MfInterop.MfSourceReaderEnableVideoProcessing;
            MfInterop.CheckHr(readerAttrs.SetUINT32(ref enableProc, 1), "SetEnableVideoProcessing");

            MfInterop.CheckHr(MfInterop.MFCreateSourceReaderFromURL(filePath, readerAttrs, out reader), "MFCreateSourceReaderFromURL");
            MfInterop.CheckHr(reader.GetNativeMediaType(MfInterop.MfSourceReaderFirstVideoStream, 0, out nativeType), "GetNativeMediaType");

            Guid subtypeKey = MfInterop.MfMtSubtype;
            MfInterop.CheckHr(nativeType.GetGUID(ref subtypeKey, out Guid nativeSubtype), "GetNativeSubtype");

            Guid frameSizeKey = MfInterop.MfMtFrameSize;
            MfInterop.CheckHr(nativeType.GetUINT64(ref frameSizeKey, out ulong packedSize), "GetFrameSize");
            MfInterop.Unpack2UInt32FromUInt64(packedSize, out uint width, out uint height);

            MfInterop.CheckHr(MfInterop.MFCreateMediaType(out rgbRequestType), "MFCreateMediaType");
            Guid majorKey = MfInterop.MfMtMajorType;
            Guid videoMajor = MfInterop.MfMediaTypeVideo;
            Guid rgb32 = MfInterop.MfVideoFormatRgb32;
            MfInterop.CheckHr(rgbRequestType.SetGUID(ref majorKey, ref videoMajor), "SetMajorType");
            MfInterop.CheckHr(rgbRequestType.SetGUID(ref subtypeKey, ref rgb32), "SetSubtype");
            MfInterop.CheckHr(reader.SetCurrentMediaType(MfInterop.MfSourceReaderFirstVideoStream, IntPtr.Zero, rgbRequestType), "SetCurrentMediaType");
            MfInterop.CheckHr(reader.GetCurrentMediaType(MfInterop.MfSourceReaderFirstVideoStream, out currentType), "GetCurrentMediaType");

            Guid strideKey = MfInterop.MfMtDefaultStride;
            int stride = (int)width * 4;
            if (currentType.GetUINT32(ref strideKey, out uint rawStride) >= 0)
            {
                stride = unchecked((int)rawStride);
            }

            List<long> timestamps = [];
            Color topPixel = Color.Empty;
            Color bottomPixel = Color.Empty;
            bool capturedPixels = false;

            while (true)
            {
                MfInterop.CheckHr(
                    reader.ReadSample(
                        MfInterop.MfSourceReaderFirstVideoStream,
                        0,
                        out _,
                        out uint streamFlags,
                        out long timestamp,
                        out IMFSample? sample),
                    "ReadSample");

                if ((streamFlags & MfInterop.MfSourceReaderEndOfStream) != 0)
                {
                    if (sample is not null)
                    {
                        Marshal.ReleaseComObject(sample);
                    }

                    break;
                }

                if (sample is null)
                {
                    continue;
                }

                try
                {
                    timestamps.Add(timestamp);
                    if (!capturedPixels)
                    {
                        MfInterop.CheckHr(sample.ConvertToContiguousBuffer(out IMFMediaBuffer mediaBuffer), "ConvertToContiguousBuffer");
                        try
                        {
                            MfInterop.CheckHr(mediaBuffer.Lock(out IntPtr ptr, out _, out uint currentLen), "Lock");
                            try
                            {
                                byte[] raw = new byte[currentLen];
                                Marshal.Copy(ptr, raw, 0, (int)currentLen);
                                topPixel = SampleRgb32Pixel(raw, (int)width, (int)height, stride, (int)width / 2, (int)height / 4);
                                bottomPixel = SampleRgb32Pixel(raw, (int)width, (int)height, stride, (int)width / 2, ((int)height * 3) / 4);
                                capturedPixels = true;
                            }
                            finally
                            {
                                mediaBuffer.Unlock();
                            }
                        }
                        finally
                        {
                            Marshal.ReleaseComObject(mediaBuffer);
                        }
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(sample);
                }
            }

            return new DecodedVideoProbe(nativeSubtype, width, height, timestamps, topPixel, bottomPixel);
        }
        finally
        {
            if (currentType is not null) Marshal.ReleaseComObject(currentType);
            if (rgbRequestType is not null) Marshal.ReleaseComObject(rgbRequestType);
            if (nativeType is not null) Marshal.ReleaseComObject(nativeType);
            if (reader is not null) Marshal.ReleaseComObject(reader);
            if (readerAttrs is not null) Marshal.ReleaseComObject(readerAttrs);
            MfInterop.MFShutdown();
        }
    }

    private static Color SampleRgb32Pixel(byte[] buffer, int width, int height, int stride, int x, int y)
    {
        int rowOffset = stride >= 0
            ? y * stride
            : (height - 1 - y) * (-stride);
        int idx = rowOffset + (x * 4);
        return Color.FromArgb(255, buffer[idx + 2], buffer[idx + 1], buffer[idx]);
    }

    private static (byte TopLuma, byte BottomLuma) ProbeFirstFrameNv12Luma(string filePath)
    {
        Guid mfVideoFormatNv12 = new(0x3231564E, 0x0000, 0x0010, 0x80, 0x00, 0x00, 0xAA, 0x00, 0x38, 0x9B, 0x71);
        MfInterop.CheckHr(MfInterop.MFStartup(MfInterop.MfVersion, MfInterop.MfStartupNoSocket), "MFStartup");
        IMFSourceReader? reader = null;
        IMFMediaType? nv12Type = null;
        IMFMediaType? currentType = null;

        try
        {
            MfInterop.CheckHr(MfInterop.MFCreateSourceReaderFromURL(filePath, null, out reader), "MFCreateSourceReaderFromURL");
            MfInterop.CheckHr(MfInterop.MFCreateMediaType(out nv12Type), "MFCreateMediaType");
            Guid majorKey = MfInterop.MfMtMajorType;
            Guid videoMajor = MfInterop.MfMediaTypeVideo;
            Guid subtypeKey = MfInterop.MfMtSubtype;
            MfInterop.CheckHr(nv12Type.SetGUID(ref majorKey, ref videoMajor), "SetMajorType");
            MfInterop.CheckHr(nv12Type.SetGUID(ref subtypeKey, ref mfVideoFormatNv12), "SetSubtype");
            MfInterop.CheckHr(reader.SetCurrentMediaType(MfInterop.MfSourceReaderFirstVideoStream, IntPtr.Zero, nv12Type), "SetCurrentMediaType");
            MfInterop.CheckHr(reader.GetCurrentMediaType(MfInterop.MfSourceReaderFirstVideoStream, out currentType), "GetCurrentMediaType");

            Guid frameSizeKey = MfInterop.MfMtFrameSize;
            MfInterop.CheckHr(currentType.GetUINT64(ref frameSizeKey, out ulong packedSize), "GetFrameSize");
            MfInterop.Unpack2UInt32FromUInt64(packedSize, out uint width, out uint height);

            Guid strideKey = MfInterop.MfMtDefaultStride;
            int stride = (int)width;
            if (currentType.GetUINT32(ref strideKey, out uint rawStride) >= 0 && rawStride > 0)
            {
                stride = (int)rawStride;
            }

            while (true)
            {
                MfInterop.CheckHr(
                    reader.ReadSample(MfInterop.MfSourceReaderFirstVideoStream, 0, out _, out uint flags, out _, out IMFSample? sample),
                    "ReadSample");

                if ((flags & MfInterop.MfSourceReaderEndOfStream) != 0)
                {
                    if (sample is not null) Marshal.ReleaseComObject(sample);
                    throw new InvalidOperationException("No NV12 frame decoded.");
                }

                if (sample is null)
                {
                    continue;
                }

                try
                {
                    MfInterop.CheckHr(sample.ConvertToContiguousBuffer(out IMFMediaBuffer buffer), "ConvertToContiguousBuffer");
                    try
                    {
                        MfInterop.CheckHr(buffer.Lock(out IntPtr ptr, out _, out uint len), "Lock");
                        try
                        {
                            byte[] yuv = new byte[len];
                            Marshal.Copy(ptr, yuv, 0, (int)len);
                            byte topY = yuv[((int)height / 4 * stride) + ((int)width / 2)];
                            byte bottomY = yuv[(((int)height * 3 / 4) * stride) + ((int)width / 2)];
                            return (topY, bottomY);
                        }
                        finally
                        {
                            buffer.Unlock();
                        }
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(buffer);
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(sample);
                }
            }
        }
        finally
        {
            if (currentType is not null) Marshal.ReleaseComObject(currentType);
            if (nv12Type is not null) Marshal.ReleaseComObject(nv12Type);
            if (reader is not null) Marshal.ReleaseComObject(reader);
            MfInterop.MFShutdown();
        }
    }

    private sealed record DecodedVideoProbe(
        Guid NativeSubtype,
        uint Width,
        uint Height,
        List<long> SampleTimestampsHns,
        Color FirstFrameTopPixel,
        Color FirstFrameBottomPixel);
}
