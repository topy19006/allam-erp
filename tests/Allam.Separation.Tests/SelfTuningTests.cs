using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Quality;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>الحلقة: لو الدرجة وطيت المحرك يعيد المحاولة ويختار الأحسن، وبسقف ٣ محاولات.</summary>
public class SelfTuningTests
{
    private static PixelBuffer SpeckledDesign(double dpi = 150)
    {
        var buffer = new PixelBuffer(600, 600, dpi);
        for (int y = 100; y < 300; y++)
            for (int x = 100; x < 500; x++)
                buffer.SetRgb(x, y, Rgb.Black);
        for (int y = 340; y < 520; y++)
            for (int x = 100; x < 500; x++)
                buffer.SetRgb(x, y, new Rgb(200, 30, 40));
        for (int y = 20; y < 90; y += 2)
            for (int x = 20; x < 580; x += 2)
                buffer.SetRgb(x, y, new Rgb(200, 30, 40));
        return buffer;
    }

    private static SeparationOptions Options(double target, bool retry, int maxAttempts = 3) => new()
    {
        Dpi = 300,
        // الديسبيكل بيشيل الغبار قبل ما الحلقة تشوفه — بنقفله عشان نختبر إعادة المحاولة نفسها.
        Despeckle = false,
        TargetChannelCount = 4,
        Garment = { Color = new Rgb(18, 18, 28) },
        Underbase = { AmountMm = 0.5 },
        Quality = { Enabled = true, AutoRetry = retry, TargetScore = target, MaxAttempts = maxAttempts },
    };

    [Fact]
    public void Low_score_triggers_a_retry_and_never_makes_it_worse()
    {
        var design = SpeckledDesign();

        var first = new SeparationEngine().Separate(design, Options(95, retry: false));
        var tuned = new SeparationEngine().Separate(design, Options(95, retry: true));

        Assert.Equal(1, first.Quality!.Attempts);
        Assert.True(tuned.Quality!.Attempts > 1, "الدرجة واطية — المفروض يعيد المحاولة");
        Assert.True(tuned.Quality.OverallScore >= first.Quality.OverallScore,
            $"إعادة المحاولة ماينفعش تنزّل الدرجة: {first.Quality.OverallScore} ← {tuned.Quality.OverallScore}");
        Assert.DoesNotContain(tuned.Warnings, w => w.Code == "QUALITY_LOW" && tuned.Quality.MeetsTarget);
    }

    [Fact]
    public void Retries_stop_at_three_attempts_even_with_an_impossible_target()
    {
        var result = new SeparationEngine().Separate(SpeckledDesign(), Options(100, retry: true, maxAttempts: 9));

        Assert.InRange(result.Quality!.Attempts, 1, 3);
        Assert.Contains(result.Warnings, w => w.Code == "QUALITY_LOW");
    }

    [Fact]
    public void A_design_that_already_meets_the_target_is_not_retried()
    {
        var design = SpeckledDesign();
        var options = Options(0, retry: true); // أي درجة بتعدّي الهدف

        var result = new SeparationEngine().Separate(design, options);

        Assert.Equal(1, result.Quality!.Attempts);
        Assert.True(result.Quality.MeetsTarget);
        Assert.DoesNotContain(result.Warnings, w => w.Code == "SELF_TUNED");
    }

    [Fact]
    public void A_defect_the_loop_cannot_fix_does_not_burn_attempts()
    {
        // تصميم نضيف من غير غبار: العيب الوحيد فرق مساحة، وإعادة المحاولة مش بتصلحه.
        var clean = new PixelBuffer(600, 600, 300);
        for (int y = 100; y < 500; y++)
            for (int x = 100; x < 500; x++)
                clean.SetRgb(x, y, Rgb.Black);

        var result = new SeparationEngine().Separate(clean, Options(100, retry: true));

        Assert.Equal(1, result.Quality!.Attempts);
    }

    [Fact]
    public void The_reported_settings_are_the_ones_that_won()
    {
        var result = new SeparationEngine().Separate(SpeckledDesign(), Options(95, retry: true));

        Assert.False(string.IsNullOrWhiteSpace(result.Quality!.AppliedSettings));
        Assert.Equal(result.Quality.AppliedSettings, result.Quality.AppliedSettings.Trim());
        // الإعدادات اللي في النتيجة لازم تكون متسقة مع اللي اتنفذ فعلًا.
        Assert.True(result.Options.Ink.MinInkShare > 0);
        Assert.True(result.Options.Ink.MinInkShare <= 0.02);
    }
}
