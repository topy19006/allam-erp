using Allam.Separation.Analysis;
using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// خلفية التصميم = القميص مش شبلونة. الاختبارات دي بتحمي الحالتين اللي ظهروا على تصميمات
/// محمد: SILENCED (خلفية غامقة طلعت فيلم أسود ٧٦٪) وSTAY FOCUSED (خلفية بيضا طلعت أبيض ٤٤٪).
/// </summary>
public class BackgroundRemovalTests
{
    private static PixelBuffer Canvas(int size, Rgb background)
    {
        var buffer = new PixelBuffer(size, size, 300);
        buffer.Fill(background);
        return buffer;
    }

    private static PixelBuffer Circle(PixelBuffer buffer, int cx, int cy, int radius, Rgb color)
    {
        for (var y = 0; y < buffer.Height; y++)
        {
            for (var x = 0; x < buffer.Width; x++)
            {
                var dx = x - cx;
                var dy = y - cy;
                if (dx * dx + dy * dy <= radius * radius) buffer.SetRgb(x, y, color);
            }
        }

        return buffer;
    }

    [Fact]
    public void White_screen_disappears_when_the_background_is_the_shirt()
    {
        // #F2F2F2 مش أبيض صافي: الأبيض الصافي المحرك بيعتبره «مفيش حبر» أصلاً، لكن خلفية
        // التصميم الحقيقية (JPEG) بتبقى قريبة من الأبيض فبتطلع فيلم أبيض — زي STAY FOCUSED ٤٤٪.
        var design = Circle(Canvas(240, new Rgb(242, 242, 242)), 120, 120, 60, new Rgb(220, 40, 40));
        var options = new SeparationOptions
        {
            Dpi = 300,
            // من غير لون خام محدد — نفس حالة التقرير اللي طلّعت الأبيض ٤٤٪ على STAY FOCUSED.
            Underbase = { Mode = UnderbaseMode.Never },
        };

        var kept = new SeparationEngine().Separate(design, WithBackground(options, remove: false));
        var cleaned = new SeparationEngine().Separate(design, WithBackground(options, remove: true));

        var whiteBefore = kept.Channels.Where(c => c.Kind == ChannelKind.White)
            .Select(c => c.Coverage.CoveragePercent).DefaultIfEmpty(0).Max();
        var whiteAfter = cleaned.Channels.Where(c => c.Kind == ChannelKind.White)
            .Select(c => c.Coverage.CoveragePercent).DefaultIfEmpty(0).Max();

        Assert.True(whiteBefore > 20, $"قبل الإصلاح الأبيض كان {whiteBefore:0.#}% — الاختبار مش بيقيس الحالة الأصلية");
        Assert.True(whiteAfter < 5, $"بعد الإصلاح الأبيض لسه {whiteAfter:0.#}% — الخلفية بقت شبلونة");
        Assert.Contains(cleaned.Warnings, w => w.Code == "BACKGROUND_REMOVED");
    }

    private static SeparationOptions WithBackground(SeparationOptions options, bool remove)
    {
        options.RemoveBackground = remove;
        return options;
    }

    /// <summary>SSIM على التدرّج الرمادي، نوافذ ٨×٨ بخطوة ٤ — كفاية لقياس إن الصورة ما اتغيّرتش.</summary>
    private static double StructuralSimilarity(PixelBuffer a, PixelBuffer b, int window = 8, int step = 4)
    {
        const double c1 = 6.5025;   // (0.01 * 255)^2
        const double c2 = 58.5225;  // (0.03 * 255)^2
        var sum = 0.0;
        var windows = 0;

        for (var y = 0; y + window <= a.Height; y += step)
        {
            for (var x = 0; x + window <= a.Width; x += step)
            {
                double meanA = 0, meanB = 0;
                for (var wy = 0; wy < window; wy++)
                    for (var wx = 0; wx < window; wx++)
                    {
                        meanA += Grey(a, x + wx, y + wy);
                        meanB += Grey(b, x + wx, y + wy);
                    }

                var n = window * window;
                meanA /= n;
                meanB /= n;

                double varA = 0, varB = 0, covariance = 0;
                for (var wy = 0; wy < window; wy++)
                    for (var wx = 0; wx < window; wx++)
                    {
                        var da = Grey(a, x + wx, y + wy) - meanA;
                        var db = Grey(b, x + wx, y + wy) - meanB;
                        varA += da * da;
                        varB += db * db;
                        covariance += da * db;
                    }

                varA /= n;
                varB /= n;
                covariance /= n;

                sum += ((2 * meanA * meanB + c1) * (2 * covariance + c2)) /
                       ((meanA * meanA + meanB * meanB + c1) * (varA + varB + c2));
                windows++;
            }
        }

        return windows == 0 ? 1 : sum / windows;
    }

    private static double Grey(PixelBuffer buffer, int x, int y)
    {
        var colour = buffer.GetRgb(x, y);
        return 0.299 * colour.R + 0.587 * colour.G + 0.114 * colour.B;
    }
}
