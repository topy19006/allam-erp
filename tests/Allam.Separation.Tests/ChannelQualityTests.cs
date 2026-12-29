using Allam.Separation.Core;
using Allam.Separation.Quality;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// تقييم القناة الواحدة: المرجع هو التصميم نفسه — كل بكسل بيتنسب لأقرب حبر، والدرجة
/// من مساحة القناة مقابل المرجع + تشتّتها + غبارها.
/// </summary>
[Collection("ProcessSeparator")]
public class ChannelQualityTests
{
    private static PixelBuffer ThreeColours()
    {
        var image = new PixelBuffer(300, 200, 300);
        image.Fill(Rgb.White);
        for (var y = 20; y < 180; y++)
        {
            for (var x = 20; x < 100; x++) image.SetRgb(x, y, Rgb.FromHex("#C8102E"));
            for (var x = 100; x < 180; x++) image.SetRgb(x, y, Rgb.FromHex("#0033A0"));
            for (var x = 180; x < 280; x++) image.SetRgb(x, y, Rgb.FromHex("#F2C200"));
        }
        return image;
    }

    private static SeparationOptions Options()
    {
        var options = new SeparationOptions { MaxColors = 6, Dpi = 300, PrintWidthMm = 120 };
        options.ComputeChannelQuality = true;
        return options;
    }

    private static SeparationChannel Clone(SeparationChannel channel, Mask mask)
        => new()
        {
            Name = channel.Name, InkColor = channel.InkColor, Coverage = mask, Kind = channel.Kind,
            PressOrder = channel.PressOrder, AngleDegrees = channel.AngleDegrees, IsFlat = channel.IsFlat,
        };

    [Fact]
    public void A_clean_separation_scores_high_on_every_channel()
    {
        var channels = ProcessSeparator.Separate(ThreeColours(), Options(), out _, out _);
        var report = ProcessSeparator.LastChannelQuality;

        Assert.NotNull(report);
        Assert.Equal(channels.Count, report!.Channels.Count);
        Assert.All(report.Channels, c => Assert.True(c.Score >= 85, $"{c.Name} جاب {c.Score:0}"));
        Assert.True(report.OverallScore >= 90, $"الدرجة الكلية {report.OverallScore:0}");
        Assert.False(report.HasWeakChannel);
    }

    [Fact]
    public void A_channel_missing_a_third_of_its_area_is_flagged()
    {
        var channels = ProcessSeparator.Separate(ThreeColours(), Options(), out _, out _);
        var clean = ProcessSeparator.LastChannelQuality!.Channels.First(c => c.Name == "أحمر");

        var damaged = new List<SeparationChannel>();
        foreach (var channel in channels)
        {
            if (channel.Name != "أحمر") { damaged.Add(channel); continue; }
            var mask = channel.Coverage.Clone();
            for (var y = 20; y < 180; y++)
            for (var x = 20; x < 50; x++) mask[x, y] = 0;
            damaged.Add(Clone(channel, mask));
        }

        var report = ChannelQualityReport.Compute(damaged, ThreeColours(), Options());
        var after = report.Channels.First(c => c.Name == "أحمر");

        Assert.True(after.Score < clean.Score - 10, $"قبل {clean.Score:0} بعد {after.Score:0}");
        Assert.Contains(report.Findings, f => f.Contains("أحمر"));
        Assert.True(after.AreaRatio < 0.8);
    }

    [Fact]
    public void Speckles_are_counted_and_lower_the_score()
    {
        var channels = ProcessSeparator.Separate(ThreeColours(), Options(), out _, out _);
        var clean = ProcessSeparator.LastChannelQuality!.Channels.First(c => c.Name == "أحمر");

        var speckled = new List<SeparationChannel>();
        foreach (var channel in channels)
        {
            if (channel.Name != "أحمر") { speckled.Add(channel); continue; }
            var mask = channel.Coverage.Clone();
            var random = new Random(3);
            for (var i = 0; i < 200; i++) mask[random.Next(300), random.Next(200)] = 255;
            speckled.Add(Clone(channel, mask));
        }

        var report = ChannelQualityReport.Compute(speckled, ThreeColours(), Options());
        var after = report.Channels.First(c => c.Name == "أحمر");

        Assert.True(after.SpeckCount > 0);
        Assert.True(after.Score < clean.Score);
    }

    [Fact]
    public void An_empty_separation_reports_zero_and_says_why()
    {
        var report = ChannelQualityReport.Compute(Array.Empty<SeparationChannel>(), ThreeColours(), Options());
        Assert.Equal(0, report.OverallScore);
        Assert.Contains(report.Findings, f => f.Contains("مفيش شبلونات"));
    }
}
