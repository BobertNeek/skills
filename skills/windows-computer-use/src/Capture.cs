using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace WinCua;

internal static class CaptureEngine
{
    public sealed record CaptureResult(
        string Path,
        string Method,
        int Width,
        int Height,
        int OriginalWidth,
        int OriginalHeight,
        double Scale,
        RectDto SourceBounds,
        bool LooksBlank);

    public static CaptureResult CaptureWindow(WindowDto win, string outPath, int? maxWidth = 1600, bool fallbackScreen = false)
    {
        var hWnd = new IntPtr(win.Hwnd);
        if (Native.IsIconic(hWnd))
            throw new InvalidOperationException($"Window '{win.Title}' (0x{win.Hwnd:X}) is minimized. Restore it first or run a background UIA action.");

        Native.GetWindowRect(hWnd, out Native.RECT rawRect);
        var dwmRect = Native.GetAccurateWindowRect(hWnd);

        int rawW = Math.Max(1, rawRect.Width);
        int rawH = Math.Max(1, rawRect.Height);

        using var rawBmp = new Bitmap(rawW, rawH, PixelFormat.Format32bppArgb);
        bool ok;
        using (var g = Graphics.FromImage(rawBmp))
        {
            IntPtr hdc = g.GetHdc();
            try
            {
                ok = Native.PrintWindow(hWnd, hdc, Native.PW_RENDERFULLCONTENT);
                if (!ok)
                    ok = Native.PrintWindow(hWnd, hdc, 0);
            }
            finally
            {
                g.ReleaseHdc(hdc);
            }
        }

        // Crop invisible drop-shadow border so image matches DWM extended frame bounds
        int cropX = Math.Clamp(dwmRect.Left - rawRect.Left, 0, Math.Max(0, rawW - 1));
        int cropY = Math.Clamp(dwmRect.Top - rawRect.Top, 0, Math.Max(0, rawH - 1));
        int cropW = Math.Clamp(dwmRect.Width, 1, rawW - cropX);
        int cropH = Math.Clamp(dwmRect.Height, 1, rawH - cropY);

        Bitmap finalBmp = rawBmp.Clone(new Rectangle(cropX, cropY, cropW, cropH), PixelFormat.Format32bppArgb);
        string method = "PrintWindow(PW_RENDERFULLCONTENT)";
        bool blank = !ok || IsLikelyBlank(finalBmp);

        if (blank && fallbackScreen)
        {
            finalBmp.Dispose();
            finalBmp = GrabScreenRegion(dwmRect.Left, dwmRect.Top, dwmRect.Width, dwmRect.Height);
            method = "CopyFromScreen(fallback)";
            blank = IsLikelyBlank(finalBmp);
        }

        try
        {
            return SaveScaled(finalBmp, outPath, maxWidth, method,
                new RectDto(dwmRect.Left, dwmRect.Top, dwmRect.Width, dwmRect.Height), blank);
        }
        finally
        {
            finalBmp.Dispose();
        }
    }

    public static CaptureResult CaptureRegion(RectDto region, string outPath, int? maxWidth = 1920, string method = "CopyFromScreen")
    {
        using var bmp = GrabScreenRegion(region.X, region.Y, region.Width, region.Height);
        return SaveScaled(bmp, outPath, maxWidth, method, region, IsLikelyBlank(bmp));
    }

    public static CaptureResult CaptureMonitor(int monitorIndex, string outPath, int? maxWidth = 1920)
    {
        var mons = DesktopQuery.GetMonitors();
        if (monitorIndex < 0 || monitorIndex >= mons.Count)
            throw new ArgumentOutOfRangeException(nameof(monitorIndex), $"Monitor {monitorIndex} out of range (0..{mons.Count - 1}).");
        return CaptureRegion(mons[monitorIndex].Bounds, outPath, maxWidth, $"Monitor[{monitorIndex}]");
    }

    public static CaptureResult CaptureVirtualDesktop(string outPath, int? maxWidth = 2400)
    {
        var r = new RectDto(
            Native.GetSystemMetrics(Native.SM_XVIRTUALSCREEN),
            Native.GetSystemMetrics(Native.SM_YVIRTUALSCREEN),
            Native.GetSystemMetrics(Native.SM_CXVIRTUALSCREEN),
            Native.GetSystemMetrics(Native.SM_CYVIRTUALSCREEN));
        return CaptureRegion(r, outPath, maxWidth, "VirtualDesktop");
    }

    public static void AnnotateImage(string imagePath, RectDto sourceBounds, double scale, List<ElementDto> elements)
    {
        using var src = new Bitmap(imagePath);
        using var canvas = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(canvas))
        {
            g.DrawImageUnscaled(src, 0, 0);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            using var font = new Font("Consolas", 9.5f, FontStyle.Bold);
            Color[] palette =
            [
                Color.FromArgb(220, 239, 68, 68),   // red
                Color.FromArgb(220, 37, 99, 235),   // blue
                Color.FromArgb(220, 22, 163, 74),   // green
                Color.FromArgb(220, 217, 119, 6),   // amber
                Color.FromArgb(220, 147, 51, 234),  // purple
                Color.FromArgb(220, 8, 145, 178),   // cyan
            ];

            foreach (var el in elements)
            {
                if (el.Offscreen || el.ScreenBounds.Width <= 0 || el.ScreenBounds.Height <= 0)
                    continue;

                float rx = (float)((el.ScreenBounds.X - sourceBounds.X) * scale);
                float ry = (float)((el.ScreenBounds.Y - sourceBounds.Y) * scale);
                float rw = (float)(el.ScreenBounds.Width * scale);
                float rh = (float)(el.ScreenBounds.Height * scale);

                if (rx + rw < 0 || ry + rh < 0 || rx >= canvas.Width || ry >= canvas.Height)
                    continue;

                var color = palette[el.Id % palette.Length];
                using var pen = new Pen(color, 1.75f);
                g.DrawRectangle(pen, rx, ry, Math.Max(2f, rw), Math.Max(2f, rh));

                string label = el.Id.ToString();
                var textSize = g.MeasureString(label, font);
                float lx = Math.Clamp(rx, 0, Math.Max(0, canvas.Width - textSize.Width - 4));
                float ly = ry >= textSize.Height + 2 ? ry - textSize.Height : Math.Clamp(ry, 0, Math.Max(0, canvas.Height - textSize.Height - 2));

                using var bgBrush = new SolidBrush(Color.FromArgb(235, color.R, color.G, color.B));
                g.FillRectangle(bgBrush, lx, ly, textSize.Width + 2, textSize.Height);
                g.DrawString(label, font, Brushes.White, lx + 1, ly);
            }
        }

        src.Dispose();
        canvas.Save(imagePath, ImageFormat.Png);
    }

    public static void DrawCoordinateGrid(string imagePath, RectDto sourceBounds, double scale, int stepPx = 100)
    {
        stepPx = Math.Clamp(stepPx, 40, 500);
        using var src = new Bitmap(imagePath);
        using var canvas = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(canvas))
        {
            g.DrawImageUnscaled(src, 0, 0);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            using var linePen = new Pen(Color.FromArgb(95, 0, 220, 255), 1f);
            using var font = new Font("Consolas", 8.5f, FontStyle.Bold);
            using var bgBrush = new SolidBrush(Color.FromArgb(180, 15, 23, 42));

            for (int wx = stepPx; wx < sourceBounds.Width; wx += stepPx)
            {
                float sx = (float)(wx * scale);
                g.DrawLine(linePen, sx, 0, sx, canvas.Height);
                string lbl = wx.ToString();
                var sz = g.MeasureString(lbl, font);
                g.FillRectangle(bgBrush, sx + 2, 2, sz.Width, sz.Height);
                g.DrawString(lbl, font, Brushes.Cyan, sx + 2, 2);
            }
            for (int wy = stepPx; wy < sourceBounds.Height; wy += stepPx)
            {
                float sy = (float)(wy * scale);
                g.DrawLine(linePen, 0, sy, canvas.Width, sy);
                string lbl = wy.ToString();
                var sz = g.MeasureString(lbl, font);
                g.FillRectangle(bgBrush, 2, sy + 2, sz.Width, sz.Height);
                g.DrawString(lbl, font, Brushes.Cyan, 2, sy + 2);
            }
        }
        src.Dispose();
        canvas.Save(imagePath, ImageFormat.Png);
    }

    private static Bitmap GrabScreenRegion(int x, int y, int w, int h)
    {
        var bmp = new Bitmap(Math.Max(1, w), Math.Max(1, h), PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.CopyFromScreen(x, y, 0, 0, new Size(bmp.Width, bmp.Height), CopyPixelOperation.SourceCopy);
        return bmp;
    }

    private static bool IsLikelyBlank(Bitmap bmp)
    {
        int stepX = Math.Max(1, bmp.Width / 24);
        int stepY = Math.Max(1, bmp.Height / 24);
        Color? first = null;
        int diffs = 0;
        for (int y = 0; y < bmp.Height; y += stepY)
        {
            for (int x = 0; x < bmp.Width; x += stepX)
            {
                var c = bmp.GetPixel(x, y);
                if (first == null) first = c;
                else if (Math.Abs(c.R - first.Value.R) + Math.Abs(c.G - first.Value.G) + Math.Abs(c.B - first.Value.B) > 6)
                {
                    if (++diffs >= 4) return false;
                }
            }
        }
        return true;
    }

    private static CaptureResult SaveScaled(Bitmap bmp, string outPath, int? maxWidth, string method, RectDto sourceBounds, bool blank)
    {
        string? dir = Path.GetDirectoryName(Path.GetFullPath(outPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        int origW = bmp.Width;
        int origH = bmp.Height;
        double scale = 1.0;

        if (maxWidth.HasValue && maxWidth.Value > 0 && origW > maxWidth.Value)
        {
            scale = (double)maxWidth.Value / origW;
            int newW = maxWidth.Value;
            int newH = Math.Max(1, (int)Math.Round(origH * scale));
            using var resized = new Bitmap(newW, newH, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(resized))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.DrawImage(bmp, 0, 0, newW, newH);
            }
            resized.Save(outPath, ImageFormat.Png);
            return new CaptureResult(Path.GetFullPath(outPath), method, newW, newH, origW, origH, scale, sourceBounds, blank);
        }

        bmp.Save(outPath, ImageFormat.Png);
        return new CaptureResult(Path.GetFullPath(outPath), method, origW, origH, origW, origH, 1.0, sourceBounds, blank);
    }
}
