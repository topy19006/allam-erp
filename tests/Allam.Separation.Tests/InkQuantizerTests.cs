using Allam.Separation.Analysis;
using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Separation;
using Allam.Separation.Trace;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// The ink plan is what decides how many screens a design needs. These tests pin the rules that
/// keep a shaded design on three screens instead of seven, and that keep letters and highlights
/// from being merged away.
/// </summary>
public class InkQuantizerTests
{
    /// <summary>White sheet, a red disc, a black block: three inks, no tone.</summary>
    private static PixelBuffer ThreeFlatColours()
    {
        var buffer = new PixelBuffer(400, 300, 300);
        buffer.Fill(Rgb.White);
        for (int y = 40; y < 160; y++)
            for (int x = 40; x < 200; x++) buffer.SetRgb(x, y, new Rgb(220, 40, 40));
        for (int y = 180; y < 280; y++)
            for (int x = 220; x < 380; x++) buffer.SetRgb(x, y, new Rgb(10, 10, 10));
        return buffer;
    }

    /// <summary>A soft grey ramp on white: the case that used to become five flat bands.</summary>
    private static PixelBuffer SoftShading()
    {
        var buffer = new PixelBuffer(400, 300, 300);
        buffer.Fill(Rgb.White);
        for (int y = 40; y < 260; y++)
            for (int x = 40; x < 360; x++)
            {
                double t = (x - 40) / 320.0;
                byte v = (byte)Math.Round(255 * (1 - t));
                buffer.SetRgb(x, y, new Rgb(v, v, v));
            }
        return buffer;
    }

    /// <summary>Black letters on white plus a 0.2% speck of an almost-red: the speck is not a screen.</summary>
    private static PixelBuffer LettersAndSpeck()
    {
        var buffer = new PixelBuffer(400, 300, 300);
        buffer.Fill(Rgb.White);
        for (int y = 60; y < 240; y++)
            for (int x = 60; x < 340; x++)
                if ((x / 20 + y / 20) % 3 == 0) buffer.SetRgb(x, y, new Rgb(5, 5, 5));
        // 0.2% of the design in a colour a hair off the red already used elsewhere
        for (int y = 20; y < 26; y++)
            for (int x = 20; x < 34; x++) buffer.SetRgb(x, y, new Rgb(219, 44, 43));
        return buffer;
    }

    [Fact]
    public void Flat_design_comes_out_as_its_three_inks()
    {
        var plan = InkQuantizer.Plan(ThreeFlatColours(), new InkPlanOptions { Garment = new Rgb(18, 18, 28) });

        Assert.Equal(3, plan.Inks.Count);
        Assert.Contains(plan.Inks, c => ColorMath.DeltaE(c, new Rgb(220, 40, 40)) < 6);
        Assert.Contains(plan.Inks, c => ColorMath.DeltaE(c, new Rgb(10, 10, 10)) < 6);
        Assert.Contains(plan.Inks, c => ColorMath.DeltaE(c, Rgb.White) < 6);
        Assert.All(plan.Shares, s => Assert.True(s >= 0.5, $"شبلونة بنسبة {s:0.00}% — المفروض تتدمج"));
    }

    [Fact]
    public void Soft_shading_is_a_tone_of_one_ink_not_a_screen_per_tone()
    {
        var plan = InkQuantizer.Plan(SoftShading(), new InkPlanOptions { Garment = Rgb.White });

        Assert.True(plan.Inks.Count <= 2, $"التدرّج طلع {plan.Inks.Count} أحبار — لازم يبقى تونال");
        int blackIndex = -1;
        for (int i = 0; i < plan.Inks.Count; i++)
            if (plan.Inks[i].Luminance < 0.2) blackIndex = i;
        Assert.True(blackIndex >= 0, "قناة الأسود مش موجودة");

        // The ramp has to survive as partial coverage: solid-only would flatten it.
        long tonal = 0;
        foreach (var v in plan.Coverage[blackIndex].Data)
            if (v > 0 && v < 255) tonal++;
        Assert.True(tonal > 400 * 300 * 0.2, $"التظليل ضاع: {tonal} بكسل تونال بس");
    }

    [Fact]
    public void Black_letters_stay_their_own_solid_screen()
    {
        var plan = InkQuantizer.Plan(LettersAndSpeck(), new InkPlanOptions { Garment = Rgb.White });

        int blackIndex = -1;
        for (int i = 0; i < plan.Inks.Count; i++)
            if (plan.Inks[i].Luminance < 0.2) blackIndex = i;
        Assert.True(blackIndex >= 0, "الأسود اتدمج غلط — الحروف لازم تفضل شبلونة");

        // Inside a letter stroke the screen is solid, not a tone.
        Assert.Equal(255, plan.Coverage[blackIndex][60, 60]);
        Assert.True(plan.Shares[blackIndex] > 5, $"نسبة الأسود {plan.Shares[blackIndex]:0.0}% أقل من المتوقع للحروف");
    }

    [Fact]
    public void Colour_below_the_share_threshold_does_not_get_a_screen()
    {
        var options = new InkPlanOptions { Garment = Rgb.White, MinInkShare = 0.005 };
        var plan = InkQuantizer.Plan(LettersAndSpeck(), options);

        // The 0.2% red speck cannot hold a station of its own.
        Assert.DoesNotContain(plan.Merges, m => m.Reason == InkMergeRecord.MixReason && m.Share > 1.0);
        Assert.True(plan.Inks.Count <= 3, $"طلع {plan.Inks.Count} أحبار");
        Assert.All(plan.Shares, s => Assert.True(s >= 0.5 || plan.Inks.Count <= 2,
            $"شبلونة بنسبة {s:0.00}% لسه موجودة"));
    }

    [Fact]
    public void Merge_strength_zero_keeps_the_detected_inks()
    {
        var image = LettersAndSpeck();
        var keep = InkQuantizer.Plan(image, new InkPlanOptions { Garment = Rgb.White, MergeStrength = 0, MixToleranceDeltaE = 0 });
        var merge = InkQuantizer.Plan(image, new InkPlanOptions { Garment = Rgb.White, MergeStrength = 1 });

        Assert.True(keep.Inks.Count >= merge.Inks.Count,
            $"قوة الدمج ٠ طلعت {keep.Inks.Count} و١ طلعت {merge.Inks.Count}");
    }

    [Fact]
    public void Tonal_off_falls_back_to_flat_masks()
    {
        var plan = InkQuantizer.Plan(SoftShading(), new InkPlanOptions { Garment = Rgb.White, Tonal = false });

        foreach (var mask in plan.Coverage)
            foreach (var v in mask.Data)
                Assert.True(v == 0 || v == 255, "الماسك المفروض يبقى ثنائي لما التونال مقفول");
    }

    [Fact]
    public void Engine_separates_a_shaded_design_without_empty_screens()
    {
        var image = SoftShading();
        var options = new SeparationOptions { Dpi = 300, TargetChannelCount = 7 };
        options.Garment.Color = Rgb.White;
        options.Underbase.Enabled = false;
        options.Choke.Enabled = false;

        var result = new SeparationEngine().Separate(image, options);
        var metrics = SeparationMetrics.Compute(result, image, Rgb.White);

        Assert.True(metrics.ChannelCount <= 3, $"طلع {metrics.ChannelCount} قناة");
        Assert.Equal(0, metrics.ThinChannels);
        Assert.True(metrics.Ssim > 0.9, $"SSIM {metrics.Ssim:0.000}");
        Assert.True(metrics.TonalPercent > 20, $"التونال {metrics.TonalPercent}% بس");
    }

    [Fact]
    public void BuildIndex_assigns_exactly_one_ink_per_pixel()
    {
        var image = ThreeFlatColours();
        var palette = new[] { new Rgb(220, 40, 40), new Rgb(10, 10, 10), Rgb.White };
        var quantized = ColorQuantizer.BuildIndex(image, palette);

        // كل بكسل ظاهر لازم يكون على حبر واحد بالظبط، ومجموع العدّادات = عدد البكسلات الظاهرة.
        Assert.All(quantized.Index, i => Assert.InRange(i, 0, palette.Length - 1));
        Assert.Equal((long)image.Width * image.Height, quantized.Counts.Sum());
        Assert.Equal(quantized.Index.Count(i => i == 0), quantized.Counts[0]);
        Assert.Equal(quantized.Index.Count(i => i == 1), quantized.Counts[1]);
        Assert.Equal(quantized.Index.Count(i => i == 2), quantized.Counts[2]);
    }

    [Fact]
    public void Background_remover_takes_the_flat_sheet_before_the_inks_are_counted()
    {
        // The pipeline order: the sheet comes off first, then the inks are counted. A white sheet
        // behind the artwork must not come back as a white screen.
        var image = ThreeFlatColours();

        var removed = BackgroundRemover.Remove(image, new BackgroundOptions { Mode = BackgroundMode.Solid });
        Assert.True(removed.SolidDetected, $"الخلفية مش سادة: {removed.ModeUsed}");
        Assert.True(removed.RemovedPercent > 40, $"اتشال {removed.RemovedPercent:0}% بس");

        var plan = InkQuantizer.Plan(removed.Output, new InkPlanOptions { Garment = new Rgb(18, 18, 28) });
        Assert.DoesNotContain(plan.Inks, c => c.Luminance > 0.9);
        Assert.Equal(2, plan.Inks.Count);
    }

    [Fact]
    public void Metrics_measure_ink_by_coverage_not_by_pixel_count()
    {
        var image = ThreeFlatColours();
        var options = new SeparationOptions { Dpi = 300, TargetChannelCount = 7 };
        options.Garment.Color = Rgb.White;
        options.Underbase.Enabled = false;
        options.Choke.Enabled = false;

        var result = new SeparationEngine().Separate(image, options);
        var metrics = SeparationMetrics.Compute(result, image, Rgb.White);

        // The sheet itself is not printed, so the ink stays well under a full cover.
        Assert.InRange(metrics.TotalInkPercent, 5, 80);
        Assert.All(metrics.Channels, c => Assert.True(c.CoveragePercent >= 0));
        Assert.True(metrics.Channels.Count(c => c.CoveragePercent > 0.5) <= 3);
        Assert.True(metrics.FaithfulPercent > 90, $"الأمانة {metrics.FaithfulPercent}%");
    }
}
