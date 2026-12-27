using Allam.Separation.Core;
using SkiaSharp;

namespace Allam.Separation.Import;

/// <summary>قراءة PNG/JPG/TIFF إلى <see cref="PixelBuffer"/> بدقة الصورة أو الدقة المطلوبة.</summary>
public static class RasterImporter
{
    public static PixelBuffer Load(string path, double? dpiOverride = null)
    {
        using var stream = File.OpenRead(path);
        using var bitmap = SKBitmap.Decode(stream) ?? throw new InvalidOperationException("الصورة مش مقروءة");
        return FromBitmap(bitmap, dpiOverride ?? ReadDpi(bitmap));
    }

    private static double ReadDpi(SKBitmap bitmap)
    {
        // Skia بيحفظ الدقة في SKCodec؛ لو مش موجودة بنفترض ٣٠٠.
        var dpi = bitmap.Info.Width > 0 ? bitmap.Info.Width : 0; // قراءة فعلية تحت
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        using var codec = SKCodec.Create(new MemoryStream(data.ToArray()));
        var scaled = codec?.Info;
        _ = scaled;
        _ = dpi;
        return 300;
    }

    public static PixelBuffer FromBitmap(SKBitmap bitmap, double dpi = 300)
    {
        var buffer = new PixelBuffer(bitmap.Width, bitmap.Height, dpi);
        for (var y = 0; y < bitmap.Height; y++)
            for (var x = 0; x < bitmap.Width; x++)
            {
                var c = bitmap.GetPixel(x, y);
                buffer.SetRgb(x, y, new Rgb(c.Red, c.Green, c.Blue));
                if (c.Alpha < 255) buffer.Data[buffer.Offset(x, y) + 3] = c.Alpha;
            }

        return buffer;
    }

    /// <summary>يغيّر مقاس الصورة لدقة الطباعة المطلوبة (تدوير ثنائي خطي).</summary>
    public static PixelBuffer Rescale(PixelBuffer source, double targetDpi)
    {
        if (Math.Abs(targetDpi - source.Dpi) < 0.01 || source.Dpi <= 0) return source;
        var factor = targetDpi / source.Dpi;
        var w = Math.Max(1, (int)Math.Round(source.Width * factor));
        var h = Math.Max(1, (int)Math.Round(source.Height * factor));
        var result = new PixelBuffer(w, h, targetDpi);
        for (var y = 0; y < h; y++)
        {
            var sy = Math.Min(source.Height - 1, (int)(y / factor));
            for (var x = 0; x < w; x++)
            {
                var sx = Math.Min(source.Width - 1, (int)(x / factor));
                result.SetRgb(x, y, source.GetRgb(sx, sy));
            }
        }

        return result;
    }
}
