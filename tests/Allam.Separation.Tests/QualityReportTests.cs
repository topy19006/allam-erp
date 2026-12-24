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
        // الديسبيكل في المحرك بيشيل الغبار قبل التقييم — بنقفله عشان نختبر عدّ النقط نفسه.
        Despeckle = false,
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

        var pruned = ChannelPruner.Prune(channels, 600L * 600, 0.5, new Rgb(255, 255, 255), warnings);

        Assert.Equal(1, pruned);
        Assert.DoesNotContain(channels, c => c.Name == "Red 2");
        Assert.Contains(warnings, w => w.Code == "CHANNEL_MERGED");
        Assert.Equal(2, channels.Count); // اتحذفت واحدة، والاتنين الباقيين زي ما هما
    }

    [Fact]
    public void White_is_never_merged_on_a_dark_garment()
    {
        var channels = new List<SeparationChannel>
        {
            new() { Name = "Black", InkColor = Rgb.Black, Coverage = Fill(600, 600, 100, 400), Kind = ChannelKind.Black },
            new() { Name = "Red", InkColor = new Rgb(200, 30, 40), Coverage = Fill(600, 600, 100, 400), Kind = ChannelKind.Color },
            new() { Name = "White", InkColor = Rgb.White, Coverage = Tiny(600, 600), Kind = ChannelKind.White },
        };
        var warnings = new List<SeparationWarning>();

        var pruned = ChannelPruner.Prune(channels, 600L * 600, 0.5, new Rgb(18, 18, 28), warnings);

        Assert.Equal(0, pruned);
        Assert.Contains(channels, c => c.Name == "White");
        Assert.Contains(warnings, w => w.Code == "CHANNEL_KEPT");
    }

    [Fact]
    public void An_unknown_garment_keeps_the_white_screen_and_warns()
    {
        var channels = new List<SeparationChannel>
        {
            new() { Name = "Black", InkColor = Rgb.Black, Coverage = Fill(600, 600, 100, 400), Kind = ChannelKind.Black },
            new() { Name = "White", InkColor = Rgb.White, Coverage = Tiny(600, 600), Kind = ChannelKind.White },
        };
        var warnings = new List<SeparationWarning>();

        var pruned = ChannelPruner.Prune(channels, 600L * 600, 0.5, null, warnings);

        Assert.Equal(0, pruned);
        Assert.Contains(channels, c => c.Name == "White");
        Assert.Contains(warnings, w => w.Code == "CHANNEL_KEPT" && w.Message.Contains("غير محدد"));
    }

    [Fact]
    public void A_thin_channel_far_in_colour_is_left_alone_and_flagged()
    {
        var channels = new List<SeparationChannel>
        {
            new() { Name = "Black", InkColor = Rgb.Black, Coverage = Fill(600, 600, 100, 400), Kind = ChannelKind.Black },
            // أصفر شاحب صغير جدًا وأقرب قناة ليه سودا — ΔE كبير، فمش بيتدمج.
            new() { Name = "Cream", InkColor = new Rgb(250, 240, 200), Coverage = Tiny(600, 600), Kind = ChannelKind.Color },
        };
        var warnings = new List<SeparationWarning>();

        var pruned = ChannelPruner.Prune(channels, 600L * 600, 0.5, new Rgb(255, 255, 255), warnings);

        Assert.Equal(0, pruned);
        Assert.Contains(channels, c => c.Name == "Cream");
        Assert.Contains(warnings, w => w.Code == "CHANNEL_TOO_SMALL");
    }

    [Fact]
    public void Two_colours_under_five_deltaE_become_one_screen()
    {
        var channels = new List<SeparationChannel>
        {
            new() { Name = "Red", InkColor = new Rgb(200, 30, 40), Coverage = Fill(600, 600, 100, 400), Kind = ChannelKind.Color },
            new() { Name = "Red 2", InkColor = new Rgb(206, 34, 44), Coverage = Fill(600, 600, 400, 460), Kind = ChannelKind.Color },
        };
        var warnings = new List<SeparationWarning>();

        var merged = ChannelPruner.MergeNearDuplicates(channels, 600L * 600, 5, 30, new Rgb(255, 255, 255), warnings);

        Assert.Equal(1, merged);
        Assert.Single(channels);
        Assert.Contains(warnings, w => w.Code == "CHANNEL_MERGED");
    }

    [Fact]
    public void Two_colours_far_apart_stay_two_screens()
    {
        var channels = new List<SeparationChannel>
        {
            new() { Name = "Red", InkColor = new Rgb(200, 30, 40), Coverage = Fill(600, 600, 100, 400), Kind = ChannelKind.Color },
            new() { Name = "Blue", InkColor = new Rgb(30, 60, 200), Coverage = Fill(600, 600, 400, 460), Kind = ChannelKind.Color },
        };

        var merged = ChannelPruner.MergeNearDuplicates(channels, 600L * 600, 5, 30, new Rgb(255, 255, 255), new List<SeparationWarning>());

        Assert.Equal(0, merged);
        Assert.Equal(2, channels.Count);
    }

    [Fact]
    public void A_merge_that_would_grow_the_survivor_too_much_is_only_warned_about()
    {
        var channels = new List<SeparationChannel>
        {
            new() { Name = "Red", InkColor = new Rgb(200, 30, 40), Coverage = Fill(600, 600, 100, 200), Kind = ChannelKind.Color },
            // أكبر من الأحمر بكتير — دمجها هيكبّر الأحمر أكتر من ٣٠٪.
            new() { Name = "Red 2", InkColor = new Rgb(206, 34, 44), Coverage = Fill(600, 600, 200, 260), Kind = ChannelKind.Color },
        };
        var warnings = new List<SeparationWarning>();

        var merged = ChannelPruner.MergeNearDuplicates(channels, 600L * 600, 5, 30, new Rgb(255, 255, 255), warnings);

        Assert.Equal(0, merged);
        Assert.Equal(2, channels.Count);
        Assert.Contains(warnings, w => w.Code == "CHANNEL_MERGE_BLOCKED");
    }

    [Fact]
    public void Merging_black_keeps_the_survivor_black_for_the_press_order()
    {
        var channels = new List<SeparationChannel>
        {
            new() { Name = "Black", InkColor = Rgb.Black, Coverage = Fill(600, 600, 100, 300), Kind = ChannelKind.Black },
            new() { Name = "Ink", InkColor = new Rgb(6, 6, 6), Coverage = Fill(600, 600, 300, 340), Kind = ChannelKind.Color },
        };

        ChannelPruner.MergeNearDuplicates(channels, 600L * 600, 5, 30, new Rgb(255, 255, 255), new List<SeparationWarning>());

        Assert.Single(channels);
        Assert.Equal(ChannelKind.Black, channels[0].Kind);
    }

    [Fact]
    public void Colours_between_five_and_ten_deltaE_are_only_warned_about()
    {
        var channels = new List<SeparationChannel>
        {
            new() { Name = "Red", InkColor = new Rgb(198, 84, 83), Coverage = Fill(600, 600, 100, 400), Kind = ChannelKind.Color },
            new() { Name = "Red 2", InkColor = new Rgb(156, 89, 90), Coverage = Fill(600, 600, 400, 460), Kind = ChannelKind.Color },
        };
        var warnings = new List<SeparationWarning>();

        var merged = ChannelPruner.MergeNearDuplicates(channels, 600L * 600, 5, 30, new Rgb(255, 255, 255), warnings);

        Assert.Equal(0, merged);
        Assert.Equal(2, channels.Count);
        Assert.Contains(warnings, w => w.Code == "CHANNEL_NEAR_DUPLICATE");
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
