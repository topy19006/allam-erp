using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>حافة الأبيض الملاصقة للحبر بترجع للحبر، والأبيض الرفيع مايتخنش، والـtrap مقفول افتراضيًا.</summary>
public class FringeAndTrapTests
{
    /// <summary>مربع أحمر فيه شق أبيض رفيع (الحبر على الجهتين) — ده اللي الحافة بتقفله.</summary>
    private static PixelBuffer RedWithWhiteSlit()
    {
        var buffer = new PixelBuffer(400, 400, 300);
        buffer.Fill(Rgb.White);
        for (int y = 100; y < 300; y++)
            for (int x = 100; x < 300; x++)
                buffer.SetRgb(x, y, new Rgb(200, 30, 40));
        for (int y = 150; y < 250; y++)
            for (int x = 199; x < 201; x++)
                buffer.SetRgb(x, y, Rgb.White);
        return buffer;
    }

    [Fact]
    public void Fringe_pass_fills_the_seam_between_two_ink_areas()
    {
        var without = new SeparationOptions { Dpi = 300, TargetChannelCount = 3, GenerateBlack = false, FringeDepthPx = 0, MinStrokeMm = 0, CloseGapsByReconstruction = false, TrapUnder = false };
        without.Garment.GarmentColor = new Rgb(18, 18, 28);
        var before = new SeparationEngine().Separate(RedWithWhiteSlit(), without);

        var with = new SeparationOptions { Dpi = 300, TargetChannelCount = 3, GenerateBlack = false, FringeDepthPx = 1, MinStrokeMm = 0, CloseGapsByReconstruction = false, TrapUnder = false };
        with.Garment.GarmentColor = new Rgb(18, 18, 28);
        var after = new SeparationEngine().Separate(RedWithWhiteSlit(), with);

        var whiteBefore = before.Channels.FirstOrDefault(c => c.Kind == ChannelKind.White);
        var whiteAfter = after.Channels.FirstOrDefault(c => c.Kind == ChannelKind.White);
        Assert.NotNull(whiteBefore);
        Assert.NotNull(whiteAfter);

        long whitePxBefore = whiteBefore!.Coverage.CountNonZero();
        long whitePxAfter = whiteAfter!.Coverage.CountNonZero();
        Assert.True(whitePxAfter < whitePxBefore,
            $"الشق الأبيض المفروض يتقفل: {whitePxBefore:N0} → {whitePxAfter:N0}");

        var redBefore = before.Channels.First(c => c.InkColor.R > 150 && c.InkColor.G < 90);
        var redAfter = after.Channels.First(c => c.InkColor.R > 150 && c.InkColor.G < 90);
        Assert.True(redAfter.Coverage.CountNonZero() > redBefore.Coverage.CountNonZero());
    }

    [Fact]
    public void Fringe_pass_never_moves_the_outer_boundary()
    {
        var without = new SeparationOptions { Dpi = 300, TargetChannelCount = 3, GenerateBlack = false, FringeDepthPx = 0, MinStrokeMm = 0, CloseGapsByReconstruction = false, TrapUnder = false };
        without.Garment.GarmentColor = new Rgb(18, 18, 28);
        var before = new SeparationEngine().Separate(RedWithWhiteSlit(), without);

        var with = new SeparationOptions { Dpi = 300, TargetChannelCount = 3, GenerateBlack = false, FringeDepthPx = 1, MinStrokeMm = 0, CloseGapsByReconstruction = false, TrapUnder = false };
        with.Garment.GarmentColor = new Rgb(18, 18, 28);
        var after = new SeparationEngine().Separate(RedWithWhiteSlit(), with);

        var redBefore = before.Channels.First(c => c.InkColor.R > 150 && c.InkColor.G < 90).Coverage.Box();
        var redAfter = after.Channels.First(c => c.InkColor.R > 150 && c.InkColor.G < 90).Coverage.Box();
        Assert.Equal(redBefore.X, redAfter.X);
        Assert.Equal(redBefore.Y, redAfter.Y);
        Assert.Equal(redBefore.Right, redAfter.Right);
        Assert.Equal(redBefore.Bottom, redAfter.Bottom);
    }

    [Fact]
    public void Minimum_stroke_never_touches_the_white_channel()
    {
        // ماسك شرطة رفيعة ٢ بكسل — لو اتحطّ عليه MinStrokeMm بيتخن، والمطلوب إنه مايتلمسش
        var thin = new Mask(200, 200);
        for (int y = 20; y < 180; y++)
            for (int x = 99; x < 101; x++)
                thin.Data[y * 200 + x] = 200;

        var options = new SeparationOptions { Dpi = 300, MinStrokeMm = 0.3, CloseGapsByReconstruction = false };

        var forWhite = InkChannelBuilder.CleanCoverage(thin, options, 300, applyMinStroke: false, out _);
        var forInk = InkChannelBuilder.CleanCoverage(thin, options, 300, applyMinStroke: true, out _);

        Assert.Equal(thin.CountNonZero(), forWhite.CountNonZero());
        for (int i = 0; i < thin.Data.Length; i++) Assert.Equal(thin.Data[i], forWhite.Data[i]);
        // الخط الرفيع على القناة الملوّنة بيتخن للحد الأدنى (opening + إعادة إضافة)
        Assert.True(forInk.CountNonZero() >= thin.CountNonZero(), "الخط الرفيع مايتشالش من القناة الملوّنة");
        Assert.True(forInk.CountNonZero() > 0);
    }

    [Fact]
    public void Defaults_are_safe()
    {
        var defaults = new SeparationOptions();
        Assert.True(defaults.TrapUnder);          // محمد طلب الحلقة كاملة تحت الحروف
        Assert.Equal(0.15, defaults.MinStrokeMm);
        Assert.True(defaults.CloseGapsByReconstruction);
        Assert.Equal(0.1, defaults.TrapMm);
        Assert.True(defaults.FringeDepthPx >= 1);
    }

    [Fact]
    public void Trap_under_grows_the_earlier_channel_when_enabled()
    {
        var buffer = new PixelBuffer(400, 400, 300);
        buffer.Fill(Rgb.White);
        for (int y = 100; y < 300; y++)
            for (int x = 100; x < 200; x++)
                buffer.SetRgb(x, y, new Rgb(200, 30, 40));
        for (int y = 100; y < 300; y++)
            for (int x = 200; x < 300; x++)
                buffer.SetRgb(x, y, new Rgb(20, 20, 90));

        var off = new SeparationOptions { Dpi = 300, TargetChannelCount = 2, GenerateBlack = false };
        var on = new SeparationOptions { Dpi = 300, TargetChannelCount = 2, GenerateBlack = false, TrapUnder = true, TrapMm = 0.2 };

        var a = new SeparationEngine().Separate(buffer, off);
        var b = new SeparationEngine().Separate(buffer, on);

        Assert.True(a.Channels.Count >= 2, $"المفروض قناتين: {a.Channels.Count}");
        long inkedA = a.Channels.Sum(c => c.Coverage.CountNonZero());
        long inkedB = b.Channels.Sum(c => c.Coverage.CountNonZero());
        Assert.True(inkedB > inkedA, $"الـtrap المفروض يزوّد التغطية: {inkedA:N0} → {inkedB:N0}");
    }
}
