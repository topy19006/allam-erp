using Allam.Separation.Core;

namespace Allam.Separation.Separation;

/// <summary>
/// أرضية التصميم (الورق/القماش اللي حوالين الرسمة). مش مضمون إنها أبيض ناصع — تصميم JPEG
/// خلفيته (240,240,240) بيفضل يطلع حبر ضعيف في كل القنوات، والمونوتون بالتحديد بيطلع
/// معكوس: أرضية مدهونة وتصميم فاتح. فبنقيس الأرضية من حدود الصورة نفسها.
/// </summary>
public static class PaperDetector
{
    public static Rgb Detect(PixelBuffer image)
    {
        var width = image.Width;
        var height = image.Height;
        var band = Math.Max(1, Math.Min(width, height) / 100);
        var counts = new Dictionary<int, int>();

        void Sample(int x, int y)
        {
            if (image.GetAlpha(x, y) < 8) return;
            var c = image.GetRgb(x, y);
            // تقريب لـ٨ مستويات عشان الضوضاء ماتفرّقش اللون الواحد
            var key = ((c.R & 0xF8) << 16) | ((c.G & 0xF8) << 8) | (c.B & 0xF8);
            counts[key] = counts.TryGetValue(key, out var n) ? n + 1 : 1;
        }

        for (var y = 0; y < band; y++)
            for (var x = 0; x < width; x++) { Sample(x, y); Sample(x, height - 1 - y); }
        for (var x = 0; x < band; x++)
            for (var y = 0; y < height; y++) { Sample(x, y); Sample(width - 1 - x, y); }

        if (counts.Count == 0) return Rgb.White;
        var best = counts.OrderByDescending(kv => kv.Value).First().Key;
        return new Rgb((byte)((best >> 16) & 0xFF), (byte)((best >> 8) & 0xFF), (byte)(best & 0xFF));
    }

    /// <summary>نسخة من الصورة والأرضية شفافة — كل المفصولات بتتخطى الشفاف أصلًا.</summary>
    public static PixelBuffer ClearPaper(PixelBuffer image, Rgb paper, double tolerance, out long cleared)
    {
        var copy = new PixelBuffer(image.Width, image.Height, image.Dpi, (byte[])image.Data.Clone());
        cleared = 0;
        for (var y = 0; y < copy.Height; y++)
            for (var x = 0; x < copy.Width; x++)
            {
                if (copy.GetAlpha(x, y) < 8) continue;
                if (Rgb.Distance(copy.GetRgb(x, y), paper) > tolerance) continue;
                copy.Data[copy.Offset(x, y) + 3] = 0;
                cleared++;
            }
        return copy;
    }
}
