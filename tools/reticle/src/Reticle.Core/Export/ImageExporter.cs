using System.Drawing;
using System.Drawing.Imaging;
using Reticle.Core.Config;

namespace Reticle.Core.Export;

public enum ScreenshotImageFormat
{
    Png = 0,
    Jpeg = 1,
    Bmp = 2,
}

public static class ImageExporter
{
    public const string FileDialogFilter =
        "PNG Image (*.png)|*.png|JPEG Image (*.jpg;*.jpeg)|*.jpg;*.jpeg|Bitmap Image (*.bmp)|*.bmp";

    public static ScreenshotImageFormat ParseFormat(string? formatOrExtension)
    {
        if (string.IsNullOrWhiteSpace(formatOrExtension))
        {
            return ScreenshotImageFormat.Png;
        }

        string normalized = formatOrExtension.Trim().TrimStart('.').ToLowerInvariant();
        return normalized switch
        {
            "jpg" or "jpeg" => ScreenshotImageFormat.Jpeg,
            "bmp" => ScreenshotImageFormat.Bmp,
            _ => ScreenshotImageFormat.Png,
        };
    }

    public static string GetDefaultExtension(ScreenshotImageFormat format)
    {
        return format switch
        {
            ScreenshotImageFormat.Jpeg => ".jpg",
            ScreenshotImageFormat.Bmp => ".bmp",
            _ => ".png",
        };
    }

    public static int GetFilterIndex(ScreenshotImageFormat format)
    {
        return format switch
        {
            ScreenshotImageFormat.Jpeg => 2,
            ScreenshotImageFormat.Bmp => 3,
            _ => 1,
        };
    }

    public static ScreenshotImageFormat FromFilterIndex(int filterIndex)
    {
        return filterIndex switch
        {
            2 => ScreenshotImageFormat.Jpeg,
            3 => ScreenshotImageFormat.Bmp,
            _ => ScreenshotImageFormat.Png,
        };
    }

    public static ScreenshotImageFormat ResolveFormatForPath(
        string filePath,
        ScreenshotImageFormat fallbackFormat = ScreenshotImageFormat.Png)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return fallbackFormat;
        }

        string extension = Path.GetExtension(filePath);
        if (string.IsNullOrWhiteSpace(extension))
        {
            return fallbackFormat;
        }

        return extension.TrimStart('.').ToLowerInvariant() switch
        {
            "png" => ScreenshotImageFormat.Png,
            "jpg" or "jpeg" => ScreenshotImageFormat.Jpeg,
            "bmp" => ScreenshotImageFormat.Bmp,
            _ => fallbackFormat,
        };
    }

    public static string EnsureExtension(string filePath, ScreenshotImageFormat format)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        string existingExt = Path.GetExtension(filePath);
        if (!string.IsNullOrWhiteSpace(existingExt))
        {
            return filePath;
        }

        return filePath + GetDefaultExtension(format);
    }

    public static string BuildDefaultFileName(ScreenshotImageFormat format, DateTimeOffset? timestamp = null)
    {
        DateTimeOffset effective = (timestamp ?? DateTimeOffset.Now).ToLocalTime();
        string extension = GetDefaultExtension(format);
        return $"Screenshot_{effective:yyyy-MM-dd_HH-mm-ss}{extension}";
    }

    public static string Save(
        Bitmap bitmap,
        string outputPath,
        ScreenshotImageFormat? format = null,
        int jpegQuality = ReticleSettings.DefaultJpegQuality)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        ScreenshotImageFormat effectiveFormat = format ?? ResolveFormatForPath(outputPath);
        string normalizedPath = Path.GetFullPath(EnsureExtension(outputPath, effectiveFormat));
        string? parentDir = Path.GetDirectoryName(normalizedPath);
        if (!string.IsNullOrEmpty(parentDir))
        {
            Directory.CreateDirectory(parentDir);
        }

        using FileStream stream = new(normalizedPath, FileMode.Create, FileAccess.Write, FileShare.None);
        SaveToStream(bitmap, stream, effectiveFormat, jpegQuality);
        return normalizedPath;
    }

    public static void SaveToStream(
        Bitmap bitmap,
        Stream destination,
        ScreenshotImageFormat format,
        int jpegQuality = ReticleSettings.DefaultJpegQuality)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        ArgumentNullException.ThrowIfNull(destination);

        switch (format)
        {
            case ScreenshotImageFormat.Png:
                bitmap.Save(destination, ImageFormat.Png);
                break;

            case ScreenshotImageFormat.Bmp:
                bitmap.Save(destination, ImageFormat.Bmp);
                break;

            case ScreenshotImageFormat.Jpeg:
                int clampedQuality = Math.Clamp(jpegQuality, 1, 100);
                ImageCodecInfo? jpegCodec = FindJpegEncoder();
                if (jpegCodec is null)
                {
                    bitmap.Save(destination, ImageFormat.Jpeg);
                    return;
                }

                using (EncoderParameters encoderParameters = new(1))
                {
                    encoderParameters.Param[0] = new EncoderParameter(Encoder.Quality, (long)clampedQuality);
                    bitmap.Save(destination, jpegCodec, encoderParameters);
                }

                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(format), format, null);
        }
    }

    public static RectangleF ComputeAspectFitBounds(
        SizeF contentSize,
        RectangleF containerBounds,
        bool allowUpscale = true)
    {
        if (contentSize.Width <= 0f || contentSize.Height <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(contentSize));
        }

        if (containerBounds.Width <= 0f || containerBounds.Height <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(containerBounds));
        }

        float scaleX = containerBounds.Width / contentSize.Width;
        float scaleY = containerBounds.Height / contentSize.Height;
        float scale = MathF.Min(scaleX, scaleY);
        if (!allowUpscale)
        {
            scale = MathF.Min(1f, scale);
        }

        float fittedWidth = contentSize.Width * scale;
        float fittedHeight = contentSize.Height * scale;
        float x = containerBounds.X + ((containerBounds.Width - fittedWidth) / 2f);
        float y = containerBounds.Y + ((containerBounds.Height - fittedHeight) / 2f);

        return new RectangleF(x, y, fittedWidth, fittedHeight);
    }

    private static ImageCodecInfo? FindJpegEncoder()
    {
        foreach (ImageCodecInfo codec in ImageCodecInfo.GetImageEncoders())
        {
            if (codec.FormatID == ImageFormat.Jpeg.Guid)
            {
                return codec;
            }
        }

        return null;
    }
}
