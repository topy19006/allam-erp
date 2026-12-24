using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Quality;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>التقييم الذاتي: المحرك لازم يقيس شغله ويقول المشكلة بالرقم، مش بالإحساس.</summary>
public class QualityReportTests
{
    private static PixelBuffer TwoBlocks(double dpi = 150)
    {
        var buffer = new PixelBuffer(600, 600, dpi);
        for (int y = 100; y < 300; y++)
            for (int x = 100; x < 500; x++)
                buffer.SetRgb(x, y, Rgb.Black);
        for (int y = 340; y < 520; y++)
            for (int x = 100; x < 500; x++)
                buffer.SetRgb(x, y, new Rgb(200, 30, 40));
        return buffer;
    }

    private static SeparationOptions Options(double target = 85, bool retry = false) => new()
    {
        Dpi = 300,
        TargetChannelCount = 4,
        Garment = { Color = new Rgb(18, 18, 28) },
        Underbase = { AmountMm = 0.5 },
        Quality = { Enabled = true, AutoRetry = retry, TargetScore = target },
    };

    [Fact]
    public void Report_gives_every_channel_a_score_and_the_result_an_overall_one()
    {
        var result = new SeparationEngine().Separate(TwoBlocks(), Options());

        var quality = result.Quality;
        Assert.NotNull(quality);
        Assert.Equal(result.Channels.Count, quality!.Channels.Count);
        Assert.InRange(quality.OverallScore, 0, 100);
        foreach (var channel in quality.Channels)
        {
            Assert.InRange(channel.Score, 0, 100);
            Assert.True(channel.ComponentCount >= 0);
            Assert.True(channel.LargestComponentShare is >= 0 and <= 100);
            Assert.True(channel.SpeckSharePercent is >= 0 and <= 100);
        }
        Assert.False(string.IsNullOrWhiteSpace(quality.Summary));
    }

    [Fact]
    public void A_clean_design_scores_higher_than_a_speckled_one()
    {
        var clean = TwoBlocks();
        var noisy = TwoBlocks();
        // غبار: بكسل واحد معزول كل ١٠ بكسل في الجزء الفاضي من التصميم.
        for (int y = 20; y < 90; y += 3)
            for (int x = 20; x < 580; x += 3)
                noisy.SetRgb(x, y, new Rgb(200, 30, 40));

        var cleanScore = new SeparationEngine().Separate(clean, Options()).Quality!.OverallScore;
        var noisyScore = new SeparationEngine().Separate(noisy, Options()).Quality!.OverallScore;

        Assert.True(cleanScore > noisyScore,
            $"النضيف {cleanScore} المفروض أعلى من المغبر {noisyScore}");
    }

    [Fact]
    public void Speckles_are_counted_and_reported_in_the_findings()
    {
        var noisy = TwoBlocks();
        for (int y = 20; y < 90; y += 3)
            for (int x = 20; x < 580; x += 3)
                noisy.SetRgb(x, y, new Rgb(200, 30, 40));

        var result = new SeparationEngine().Separate(noisy, Options());
        var quality = result.Quality!;

        Assert.True(quality.Channels.Sum(c => c.SpeckCount) > 0, "المفروض التقييم يلقط النقط الصغيرة");
        Assert.NotEmpty(quality.Findings);
    }

    [Fact]
    public void A_channel_with_almost_no_area_is_merged_instead_of_printed_empty()
    {
        var channels = new List<SeparationChannel>
        {
            new() { Name = "Black", InkColor = Rgb.Black, Coverage = Fill(600, 600, 100, 400), Kind = ChannelKind.Black },
            new() { Name = "Red", InkColor = new Rgb(200, 30, 40), Coverage = Fill(600, 600, 100, 400), Kind = ChannelKind.Color },
            // شبلونة ١٠ بكسل بس — أقل من ٠٫٥٪ بكتير.
            new() { Name = "Red 2", InkColor = new Rgb(190, 35, 45), Coverage = Tiny(600, 600), Kind = ChannelKind.Color },
        };
        var warnings = new List<SeparationWarning>();

        var pruned = ChannelPruner.Prune(channels, 600L * 600, 0.5, warnings);

        Assert.Equal(1, pruned);
        Assert.DoesNotContain(channels, c => c.Name == "Red 2");
        Assert.Contains(warnings, w => w.Code == "CHANNEL_MERGED");
        Assert.Equal(2, channels.Count); // اتحذفت واحدة، والاتنين الباقيين زي ما هما
    }

    private static Mask Fill(int w, int h, int from, int to)
    {
        var mask = new Mask(w, h);
        for (int y = from; y < to; y++)
            for (int x = from; x < to; x++)
                mask.Data[y * w + x] = 255;
        return mask;
    }

    private static Mask Tiny(int w, int h)
    {
        var mask = new Mask(w, h);
        for (int i = 0; i < 10; i++) mask.Data[i] = 255;
        return mask;
    }

    [Fact]
    public void Quality_can_be_switched_off_completely()
    {
        var options = Options();
        options.Quality.Enabled = false;

        var result = new SeparationEngine().Separate(TwoBlocks(), options);

        Assert.Null(result.Quality);
        Assert.Null(result.Diagnostics);
        Assert.DoesNotContain(result.Warnings, w => w.Code is "QUALITY_LOW" or "SELF_TUNED" or "DESIGN_KIND");
    }
}
