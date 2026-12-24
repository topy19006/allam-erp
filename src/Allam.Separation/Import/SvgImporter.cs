using Allam.Separation.Core;
using SkiaSharp;
using Svg.Skia;

namespace Allam.Separation.Import;

/// <summary>SVG import: the vector file is rendered at the requested DPI instead of being
/// upscaled from a raster, so edges stay clean.</summary>
public static class SvgImporter
{
    public static PixelBuffer Load(string path, double dpi = 300)
    {
        using var svg = new SKSvg();
        svg.Load(path);
        var picture = svg.Picture ?? throw new InvalidOperationException("ملف SVG فاضي أو مش مقروء.");
        return Render(picture, dpi);
    }

    public static PixelBuffer Load(Stream stream, double dpi = 300)
    {
        using var svg = new SKSvg();
        svg.Load(stream);
        var picture = svg.Picture ?? throw new InvalidOperationException("ملف SVG فاضي أو مش مقروء.");
        return Render(picture, dpi);
    }

    private static PixelBuffer Render(SKPicture picture, double dpi)
    {
        var bounds = picture.CullRect;
        double widthPt = bounds.Width <= 0 ? 100 : bounds.Width;
        double heightPt = bounds.Height <= 0 ? 100 : bounds.Height;
        // SVG user units are CSS pixels: 1 unit = 1/96 inch.
        int pxW = Math.Max(1, (int)Math.Round(widthPt / 96.0 * dpi));
        int pxH = Math.Max(1, (int)Math.Round(heightPt / 96.0 * dpi));

        var info = new SKImageInfo(pxW, pxH, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        using var surface = SKSurface.Create(info);
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        float scale = (float)(dpi / 96.0);
        canvas.Scale(scale);
        canvas.Translate(-bounds.Left, -bounds.Top);
        canvas.DrawPicture(picture);
        canvas.Flush();

        using var image = surface.Snapshot();
        using var bitmap = SKBitmap.FromImage(image);
        var buffer = new PixelBuffer(pxW, pxH, dpi);
        var pixmap = bitmap.PeekPixels();
        System.Runtime.InteropServices.Marshal.Copy(pixmap.GetPixels(), buffer.Data, 0, buffer.Data.Length);
        return buffer;
    }
}
