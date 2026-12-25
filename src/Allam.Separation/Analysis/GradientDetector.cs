using Allam.Separation.Colors;
using Allam.Separation.Core;

namespace Allam.Separation.Analysis;

public sealed class GradientReport
{
    /// <summary>التصميم فيه تدرّج لوني — الفصل السادة هيكسر الألوان لنطاقات.</summary>
    public bool HasGradient { get; init; }
    /// <summary>نسبة أزواج البكسلات المتجاورة اللي بينها فرق بسيط (تدرّج ناعم) من كل الأزواج.</summary>
    public double SmoothShare { get; init; }
    /// <summary>متوسط خطأ تمثيل الصورة بـ١٢ لون (للمعلومة والتشخيص).</summary>
    public double QuantizationError { get; init; }
    /// <summary>نسبة الأزواج اللي بينها فرق كبير (حواف حقيقية).</summary>
    public double EdgeShare { get; init; }
    /// <summary>عدد الألوان المختلفة (تقدير من عيّنة).</summary>
    public int UniqueColors { get; init; }
    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();

    /// <summary>رسالة جاهزة تتعرض للمستخدم.</summary>
    public string Message => HasGradient
        ? "التصميم فيه تدرّج لوني — محتاج سيم بروسيس (CMYK + هافتون). الفصل السادة هيطلع نطاقات ألوان حادة."
        : "التصميم ألوان سادة — الفصل السادة مناسب.";
}

/// <summary>
/// كاشف التدرّج: بيمشي على أزواج البكسلات المتجاورة ويقيس فرق اللون بينهم.
/// التصميم السادة أغلب أزواجه متطابقة (فرق ٠) مع حواف قليلة عالية التباين؛ التدرّج عنده نسبة
/// كبيرة من الأزواج بفرق بسيط متدرّج. النسبة دي + عدد الألوان هي أساس الحكم.
/// </summary>
public static class GradientDetector
{
    public const double FlatDeltaE = 0.2;
    public const double SmoothDeltaE = 12;
    /// <summary>حد خطأ التمثيل اللي فوقه بنقول فيه تدرّج (ΔE2000).</summary>
    public const double DefaultSmoothThreshold = 0.25;
    public const double DefaultErrorThreshold = 4.5;
    public const int DefaultMinColors = 32;
    public const int PaletteSize = 12;

    public static GradientReport Analyze(
        PixelBuffer image,
        byte alphaThreshold = 128,
        double smoothThreshold = DefaultSmoothThreshold,
        int minColors = DefaultMinColors)
    {
        int w = image.Width, h = image.Height;
        long total = (long)w * h;
        int step = total > 120_000 ? (int)Math.Ceiling(Math.Sqrt(total / 120_000.0)) : 1;

        long pairs = 0, flat = 0, smooth = 0, edges = 0;
        var colors = new HashSet<int>();

        for (int y = 0; y < h; y += step)
            for (int x = 0; x < w; x += step)
            {
                if (image.GetAlpha(x, y) < alphaThreshold) continue;
                var c = image.GetRgb(x, y);
                colors.Add((c.R >> 3) << 10 | (c.G >> 3) << 5 | (c.B >> 3));

                if (x + step < w && image.GetAlpha(x + step, y) >= alphaThreshold)
                    Classify(c, image.GetRgb(x + step, y), ref pairs, ref flat, ref smooth, ref edges);
                if (y + step < h && image.GetAlpha(x, y + step) >= alphaThreshold)
                    Classify(c, image.GetRgb(x, y + step), ref pairs, ref flat, ref smooth, ref edges);
            }

        if (pairs == 0)
            return new GradientReport { Notes = new[] { "الصورة فاضية — مفيش بكسلات للتحليل." } };

        double smoothShare = (double)smooth / pairs;
        double edgeShare = (double)edges / pairs;

        // خطأ التمثيل: قد إيه الصورة بعيدة عن ١٢ لون سادة — التدرّج ما بيتلقطش بفرق الجيران
        // (الفرق بين بكسلين متجاورين في التدرّج صغير جدًا) لكن بيتلقط بإن اللون ما يتغطاش بـ١٢ لون.
        double error = QuantizationError(image, alphaThreshold);
        // التدرّج = نسبة كبيرة من الجيران بينهم فرق بسيط (تدرّج ناعم) مع ألوان كتير
        bool hasGradient = smoothShare >= smoothThreshold && colors.Count >= minColors;

        var notes = new List<string>
        {
            $"تحليل التدرّج: خطأ التمثيل {error:0.##} ΔE (١٢ لون)، {colors.Count} لون مختلف، {smoothShare:P0} تدرّج ناعم بين الجيران، {edgeShare:P0} حواف.",
        };
        if (hasGradient)
            notes.Add("التصميم فيه تدرّج — الفصل السادة هيطلع نطاقات؛ السيم بروسيس (CMYK + هافتون) هو الصح.");

        return new GradientReport
        {
            HasGradient = hasGradient,
            SmoothShare = smoothShare,
            QuantizationError = error,
            EdgeShare = edgeShare,
            UniqueColors = colors.Count,
            Notes = notes,
        };
    }

    /// <summary>أقصى عدد بكسل بيتحسب عليه خطأ التمثيل. الرقم ده تقريري (مش بيدخل في قرار
    /// «فيه تدرّج ولا لأ»)، فعينه إحصائية كفاية — والتكميم الكامل على الصورة كلها كان
    /// بياخد ٦٧-٨٩٪ من زمن الفصل كله عشان رقم واحد.</summary>
    private const int ErrorSamplePixels = 30_000;

    /// <summary>عيّنة منتظمة من الصورة بعدد بكسل محدود — نفس توزيع الألوان، شغل أقل بكتير.</summary>
    private static PixelBuffer? Downsample(PixelBuffer image, byte alphaThreshold, int maxPixels)
    {
        long total = (long)image.Width * image.Height;
        if (total == 0) return null;
        int step = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(total / (double)maxPixels)));
        int w = (image.Width + step - 1) / step;
        int h = (image.Height + step - 1) / step;
        if (w <= 0 || h <= 0) return null;

        var sample = new PixelBuffer(w, h, image.Dpi);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int sx = Math.Min(image.Width - 1, x * step);
                int sy = Math.Min(image.Height - 1, y * step);
                byte alpha = image.GetAlpha(sx, sy);
                sample.SetRgb(x, y, alpha < alphaThreshold ? default : image.GetRgb(sx, sy));
                if (alpha < alphaThreshold) sample.Data[(y * w + x) * 4 + 3] = 0;
            }
        return sample;
    }

    /// <summary>متوسط ΔE بين بكسلات عيّنة وأقرب لون في پاليت من ١٢ لون.</summary>
    private static double QuantizationError(PixelBuffer image, byte alphaThreshold)
    {
        var sample = Downsample(image, alphaThreshold, ErrorSamplePixels);
        if (sample is null) return 0;

        var quantized = ColorQuantizer.Quantize(sample, PaletteSize, alphaThreshold, 0.0005);
        if (quantized.Palette.Count == 0) return 0;

        var paletteLab = quantized.Palette.Select(ColorMath.ToLab).ToArray();
        int w = sample.Width, h = sample.Height;

        double sum = 0;
        long n = 0;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                if (sample.GetAlpha(x, y) < alphaThreshold) continue;
                var lab = ColorMath.ToLab(sample.GetRgb(x, y));
                double best = double.MaxValue;
                foreach (var p in paletteLab)
                {
                    double d = ColorMath.DeltaE2000(lab, p);
                    if (d < best) best = d;
                }
                sum += best;
                n++;
            }
        return n > 0 ? sum / n : 0;
    }

    private static void Classify(Rgb a, Rgb b, ref long pairs, ref long flat, ref long smooth, ref long edges)
    {
        pairs++;
        double delta = ColorMath.DeltaE(a, b);
        if (delta < FlatDeltaE) flat++;
        else if (delta <= SmoothDeltaE) smooth++;
        else edges++;
    }
}
