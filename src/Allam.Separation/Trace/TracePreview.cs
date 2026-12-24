using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Output;

namespace Allam.Separation.Trace;

/// <summary>
/// معاينات قبل/بعد: الصورة الأصلية، بعد إزالة الخلفية، والشكل المتبع. كل التركيب بيتعمل
/// على البكسلات مباشرة (نسخ بأقرب بكسل + رسم خطوط) عشان المعاينة تطلع نفس اللي في الملفات.
/// </summary>
public static class TracePreview
{
    private const int Gap = 12;
    private const int Margin = 12;

    /// <summary>أكتر من صورة جنب بعض على خلفية شطرنجية تبيّن الشفافية.</summary>
    public static void SavePanels(IReadOnlyList<PixelBuffer> panels, string path, int maxPanelWidth = 900)
    {
        if (panels.Count == 0) throw new ArgumentException("مفيش صور للمعاينة", nameof(panels));

        var scaled = panels.Select(p => Fit(p, maxPanelWidth)).ToList();
        int width = Margin * 2 + scaled.Sum(p => p.Width) + Gap * (panels.Count - 1);
        int height = Margin * 2 + scaled.Max(p => p.Height);

        var canvas = new PixelBuffer(width, height, 96);
        DrawChecker(canvas);

        int x = Margin;
        foreach (var panel in scaled)
        {
            Blit(panel, canvas, x, Margin);
            DrawRect(canvas, x, Margin, panel.Width, panel.Height, new Rgb(150, 150, 150));
            x += panel.Width + Gap;
        }

        SavePng(canvas, path);
    }

    /// <summary>الأصل جنب اللي بعد إزالة الخلفية جنب الشكل المتبع.</summary>
    public static void SaveBeforeAfter(PixelBuffer before, TraceResult result, string path)
    {
        var traced = VectorRasterizer.Render(result.Document, before.Dpi, Rgb.White);
        SavePanels(new[] { before, result.WorkingImage, traced }, path);
    }

    /// <summary>حدود المسارات مرسومة فوق الصورة — بيبيّن نضافة الحواف.</summary>
    public static void SaveOutlineOverlay(PixelBuffer source, VectorDocument document, string path, Rgb? outline = null)
    {
        var canvas = source.Clone();
        var color = outline ?? new Rgb(0, 150, 255);
        double scale = source.Dpi / 25.4;

        foreach (var shape in document.Shapes)
        {
            foreach (var contour in shape.Contours)
            {
                var pts = contour.Points;
                if (pts.Count < 2) continue;
                for (int i = 0; i < pts.Count; i++)
                {
                    var a = pts[i];
                    var b = pts[(i + 1) % pts.Count];
                    DrawLine(canvas, a.X * scale, a.Y * scale, b.X * scale, b.Y * scale, color);
                }
            }
        }

        SavePng(canvas, path);
    }

    /// <summary>يرسم الحدود على خلفية بيضا عشان تبان لوحدها.</summary>
    public static void SavePathsOnly(VectorDocument document, string path, double dpi = 96, Rgb? color = null)
    {
        var white = new PixelBuffer(
            Math.Max(1, (int)Math.Round(document.WidthMm / 25.4 * dpi)),
            Math.Max(1, (int)Math.Round(document.HeightMm / 25.4 * dpi)), dpi);
        white.Fill(Rgb.White);
        SaveOutlineOverlay(white, document, path, color ?? new Rgb(20, 20, 20));
    }

    private static PixelBuffer Fit(PixelBuffer buffer, int maxWidth)
    {
        if (buffer.Width <= maxWidth) return buffer;
        double f = (double)maxWidth / buffer.Width;
        int w = maxWidth;
        int h = Math.Max(1, (int)Math.Round(buffer.Height * f));
        var result = new PixelBuffer(w, h, buffer.Dpi);
        for (int y = 0; y < h; y++)
        {
            int sy = Math.Min(buffer.Height - 1, (int)(y / f));
            for (int x = 0; x < w; x++)
            {
                int sx = Math.Min(buffer.Width - 1, (int)(x / f));
                int si = buffer.Offset(sx, sy);
                int di = result.Offset(x, y);
                Buffer.BlockCopy(buffer.Data, si, result.Data, di, 4);
            }
        }
        return result;
    }

    private static void Blit(PixelBuffer src, PixelBuffer dst, int dx, int dy)
    {
        for (int y = 0; y < src.Height; y++)
        {
            int ty = dy + y;
            if (ty < 0 || ty >= dst.Height) continue;
            for (int x = 0; x < src.Width; x++)
            {
                int tx = dx + x;
                if (tx < 0 || tx >= dst.Width) continue;
                int si = src.Offset(x, y);
                int di = dst.Offset(tx, ty);
                byte alpha = src.Data[si + 3];
                if (alpha == 255)
                {
                    Buffer.BlockCopy(src.Data, si, dst.Data, di, 4);
                    continue;
                }
                for (int c = 0; c < 3; c++)
                {
                    double fg = src.Data[si + c];
                    double bg = dst.Data[di + c];
                    dst.Data[di + c] = (byte)Math.Round(bg + (fg - bg) * (alpha / 255.0));
                }
                dst.Data[di + 3] = 255;
            }
        }
    }

    private static void DrawChecker(PixelBuffer canvas)
    {
        const int cell = 10;
        for (int y = 0; y < canvas.Height; y++)
            for (int x = 0; x < canvas.Width; x++)
            {
                bool dark = ((x / cell) + (y / cell)) % 2 == 0;
                canvas.SetRgb(x, y, dark ? new Rgb(233, 233, 233) : new Rgb(250, 250, 250));
            }
    }

    private static void DrawRect(PixelBuffer canvas, int x, int y, int w, int h, Rgb color)
    {
        DrawLine(canvas, x, y, x + w - 1, y, color);
        DrawLine(canvas, x, y + h - 1, x + w - 1, y + h - 1, color);
        DrawLine(canvas, x, y, x, y + h - 1, color);
        DrawLine(canvas, x + w - 1, y, x + w - 1, y + h - 1, color);
    }

    /// <summary>خط Bresenham بعرض بكسل واحد.</summary>
    private static void DrawLine(PixelBuffer canvas, double x0, double y0, double x1, double y1, Rgb color)
    {
        int ix0 = (int)Math.Round(x0), iy0 = (int)Math.Round(y0);
        int ix1 = (int)Math.Round(x1), iy1 = (int)Math.Round(y1);
        int dx = Math.Abs(ix1 - ix0), dy = Math.Abs(iy1 - iy0);
        int sx = ix0 < ix1 ? 1 : -1, sy = iy0 < iy1 ? 1 : -1;
        int err = dx - dy;

        while (true)
        {
            if (canvas.InBounds(ix0, iy0)) canvas.SetRgb(ix0, iy0, color);
            if (ix0 == ix1 && iy0 == iy1) break;
            int e2 = 2 * err;
            if (e2 > -dy) { err -= dy; ix0 += sx; }
            if (e2 < dx) { err += dx; iy0 += sy; }
        }
    }

    private static void SavePng(PixelBuffer buffer, string path)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(path, PngExporter.Encode(buffer));
    }
}
