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
    public void White_background_is_removed_before_the_ink_count()
    {
        var design = Circle(Canvas(240, Rgb.White), 120, 120, 60, new Rgb(220, 40, 40));

        var outcome = BackgroundRemover.Remove(design);

        Assert.True(outcome.Removed, "الخلفية البيضا ما اتشالتش");
        Assert.True(outcome.AreaShare > BackgroundRemover.AreaShareThreshold,
            $"مساحة الخلفية {outcome.AreaShare:P0} أقل من الحد");
        Assert.Equal(0, outcome.Image.GetAlpha(2, 2));      // الكورنر خلفية
        Assert.Equal(255, outcome.Image.GetAlpha(120, 120)); // الدايرة نفسها لسه موجودة
    }

    [Fact]
    public void Dark_background_keeps_dark_linework_inside_the_design()
    {
        // خلفية غامقة + دايرة بيضا جواها خط غامق بنفس لون الخلفية:
        // الخط مش متصل بالمحيط، فممنوع يتشال مع الخلفية.
        var design = Circle(Canvas(240, new Rgb(17, 17, 17)), 120, 120, 80, Rgb.White);
        for (var y = 100; y < 140; y++)
            for (var x = 100; x < 140; x++)
                design.SetRgb(x, y, new Rgb(17, 17, 17));

        var outcome = BackgroundRemover.Remove(design);

        Assert.True(outcome.Removed, "الخلفية الغامقة ما اتشالتش");
        Assert.Equal(0, outcome.Image.GetAlpha(2, 2));
        Assert.Equal(255, outcome.Image.GetAlpha(120, 120)); // الخط الغامق جوه التصميم
        Assert.Equal(255, outcome.Image.GetAlpha(120, 60));  // الدايرة البيضا
    }

    [Fact]
    public void Border_without_a_dominant_colour_is_not_treated_as_background()
    {
        var buffer = new PixelBuffer(240, 240, 300);
        var colours = new[] { Rgb.White, Rgb.Black, new Rgb(220, 40, 40), new Rgb(40, 90, 220) };
        for (var y = 0; y < 240; y++)
            for (var x = 0; x < 240; x++)
                buffer.SetRgb(x, y, colours[(x < 120 ? 0 : 1) + (y < 120 ? 0 : 2)]);

        var outcome = BackgroundRemover.Remove(buffer);

        Assert.False(outcome.Removed);
        Assert.Same(buffer, outcome.Image);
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

    [Fact]
    public void Design_itself_is_unchanged_after_removal_ssim()
    {
        // تصميم فيه أشكال متعددة: دايرة حمرا + شريط أسود + مربع أزرق، على خلفية بيضا.
        var design = Canvas(240, Rgb.White);
        Circle(design, 120, 120, 60, new Rgb(220, 40, 40));
        for (var y = 20; y < 45; y++)
            for (var x = 30; x < 210; x++)
                design.SetRgb(x, y, Rgb.Black);
        for (var y = 180; y < 220; y++)
            for (var x = 150; x < 210; x++)
                design.SetRgb(x, y, new Rgb(40, 90, 220));

        var outcome = BackgroundRemover.Remove(design);
        Assert.True(outcome.Removed);

        // الشفافية اللي اتشالت بتتعامل كخلفية بيضا (زي القميص) عشان نقارن بالصورة الأصلية.
        var flattened = new PixelBuffer(design.Width, design.Height, design.Dpi);
        for (var y = 0; y < design.Height; y++)
        {
            for (var x = 0; x < design.Width; x++)
            {
                flattened.SetRgb(x, y, outcome.Image.GetAlpha(x, y) <= 8
                    ? Rgb.White
                    : outcome.Image.GetRgb(x, y));
            }
        }

        var score = StructuralSimilarity(design, flattened);
        Assert.True(score >= 0.95, $"SSIM بعد إزالة الخلفية {score:0.000} — التصميم اتغيّر");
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
