using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Reticle.App.Tray;

public static class TrayIconFactory
{
    public static Bitmap CreateTrayBitmap(int size = 32)
    {
        int clampedSize = Math.Clamp(size, 16, 256);
        Bitmap bitmap = new(clampedSize, clampedSize, PixelFormat.Format32bppArgb);

        using Graphics graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        graphics.Clear(Color.Transparent);

        float scale = clampedSize / 32f;
        float center = clampedSize / 2f;
        float ringRadius = 10.5f * scale;
        float strokeWidth = Math.Max(1.6f, 2.2f * scale);

        using (SolidBrush backdropBrush = new(Color.FromArgb(185, 15, 23, 42)))
        {
            graphics.FillEllipse(
                backdropBrush,
                center - ringRadius,
                center - ringRadius,
                ringRadius * 2f,
                ringRadius * 2f);
        }

        using (Pen ringPen = new(Color.FromArgb(255, 56, 189, 248), strokeWidth))
        {
            graphics.DrawEllipse(
                ringPen,
                center - ringRadius,
                center - ringRadius,
                ringRadius * 2f,
                ringRadius * 2f);
        }

        using (Pen tickPen = new(Color.FromArgb(255, 248, 250, 252), strokeWidth)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
        })
        {
            float outerPad = 2f * scale;
            float innerGap = 5.5f * scale;

            graphics.DrawLine(tickPen, center, outerPad, center, center - innerGap);
            graphics.DrawLine(tickPen, center, center + innerGap, center, clampedSize - outerPad);
            graphics.DrawLine(tickPen, outerPad, center, center - innerGap, center);
            graphics.DrawLine(tickPen, center + innerGap, center, clampedSize - outerPad, center);
        }

        float dotRadius = Math.Max(2f, 2.6f * scale);
        using (SolidBrush centerDotBrush = new(Color.FromArgb(255, 239, 68, 68)))
        {
            graphics.FillEllipse(
                centerDotBrush,
                center - dotRadius,
                center - dotRadius,
                dotRadius * 2f,
                dotRadius * 2f);
        }

        return bitmap;
    }

    public static Icon CreateTrayIcon(int size = 32)
    {
        using Bitmap bitmap = CreateTrayBitmap(size);
        IntPtr rawHIcon = bitmap.GetHicon();
        try
        {
            using Icon borrowed = Icon.FromHandle(rawHIcon);
            return (Icon)borrowed.Clone();
        }
        finally
        {
            DestroyIcon(rawHIcon);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
