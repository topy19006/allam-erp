using Allam.Separation.Colors;
using Allam.Separation.Core;
using SkiaSharp;

namespace Allam.Separation.Trace;

/// <summary>يرسم مستند الفيكتور راستر عشان محرك الفصل أو المعاينة يستخدموه.</summary>
public static class VectorRasterizer
{
    public static PixelBuffer Render(VectorDocument document, double dpi, Rgb? background = null)
    {
        int w = Math.Max(1, (int)Math.Round(document.WidthMm / 25.4 * dpi));
        int h = Math.Max(1, (int)Math.Round(document.HeightMm / 25.4 * dpi));
        var info = new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        using var surface = SKSurface.Create(info);
        var canvas = surface.Canvas;
        canvas.Clear(background is { } bg
            ? new SKColor(bg.R, bg.G, bg.B, 255)
            : SKColors.Transparent);

        float scale = (float)(dpi / 25.4);
        using var paint = new SKPaint { IsAntialias = false, Style = SKPaintStyle.Fill };

        foreach (var shape in document.Shapes)
        {
            using var path = new SKPath { FillType = SKPathFillType.EvenOdd };
            foreach (var contour in shape.Contours)
            {
                if (contour.Points.Count < 3) continue;
                path.MoveTo((float)(contour.Points[0].X * scale), (float)(contour.Points[0].Y * scale));
                for (int i = 1; i < contour.Points.Count; i++)
                    path.LineTo((float)(contour.Points[i].X * scale), (float)(contour.Points[i].Y * scale));
                path.Close();
            }
            paint.Color = new SKColor(shape.Fill.R, shape.Fill.G, shape.Fill.B, 255);
            canvas.DrawPath(path, paint);
        }

        canvas.Flush();
        using var image = surface.Snapshot();
        using var bitmap = SKBitmap.FromImage(image);
        var buffer = new PixelBuffer(w, h, dpi);
        var pixmap = bitmap.PeekPixels();
        System.Runtime.InteropServices.Marshal.Copy(pixmap.GetPixels(), buffer.Data, 0, buffer.Data.Length);
        return buffer;
    }
}
