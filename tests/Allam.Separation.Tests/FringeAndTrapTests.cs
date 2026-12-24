using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>حافة الأبيض الملاصقة للحبر بترجع للحبر، والأبيض الرفيع مايتخنش، والـtrap مقفول افتراضيًا.</summary>
public class FringeAndTrapTests
{
    /// <summary>مربع أحمر جواه بلوك أبيض، وحوالين الأبيض حلقة فاتحة = حافة anti-aliasing.</summary>
    private static PixelBuffer RedWithWhiteInside()
    {
        var buffer = new PixelBuffer(400, 400, 300);
        buffer.Fill(Rgb.White);
        for (int y = 100; y < 300; y++)
            for (int x = 100; x < 300; x++)
                buffer.SetRgb(x, y, new Rgb(200, 30, 40));
        for (int y = 180; y < 220; y++)
            for (int x = 180; x < 220; x++)
                buffer.SetRgb(x, y, Rgb.White);
        // حلقة الحافة: بكسل واحد حوالين البلوك الأبيض، لونه بين الأبيض والأحمر
        for (int y = 179; y <= 220; y++)
            for (int x = 179; x <= 220; x++)
            {
                if (x > 179 && x < 220 && y > 179 && y < 220) continue;
                buffer.SetRgb(x, y, new Rgb(246, 232, 232));
            }
        return buffer;
    }

    [Fact]
    public void Fringe_pass_moves_the_edge_pixels_into_the_ink()
    {
        var withoutFringe = new SeparationOptions { Dpi = 300, TargetChannelCount = 3, GenerateBlack = false, FringeDepthPx = 0 };
        withoutFringe.Garment.GarmentColor = new Rgb(18, 18, 28); // قماش غامق: الأبيض حبر فعلاً
        var before = new SeparationEngine().Separate(RedWithWhiteInside(), withoutFringe);

        var withFringe = new SeparationOptions { Dpi = 300, TargetChannelCount = 3, GenerateBlack = false, FringeDepthPx = 1 };
        withFringe.Garment.GarmentColor = new Rgb(18, 18, 28);
        var after = new SeparationEngine().Separate(RedWithWhiteInside(), withFringe);

        var whiteBefore = before.Channels.FirstOrDefault(c => c.Kind == ChannelKind.White);
        var whiteAfter = after.Channels.FirstOrDefault(c => c.Kind == ChannelKind.White);
        Assert.NotNull(whiteBefore);
        Assert.NotNull(whiteAfter);

        // بكسل الحافة عند (179, 200) كان أبيض، ولازم يبقى حبر ملوّن بعد التمريرة
        int idx = 200 * 400 + 179;
        Assert.True(whiteBefore!.Coverage.Data[idx] > 0, "المفروض بكسل الحافة يبدأ أبيض");
        Assert.Equal(0, whiteAfter!.Coverage.Data[idx]);

        var redBefore = before.Channels.First(c => c.InkColor.R > 150 && c.InkColor.G < 90);
        var redAfter = after.Channels.First(c => c.InkColor.R > 150 && c.InkColor.G < 90);
        Assert.True(redAfter.Coverage.CountNonZero() > redBefore.Coverage.CountNonZero(),
            $"الأحمر المفروض يزيد بالحافة: {redBefore.Coverage.CountNonZero():N0} → {redAfter.Coverage.CountNonZero():N0}");
        Assert.True(whiteAfter.Coverage.CountNonZero() < whiteBefore.Coverage.CountNonZero());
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
        Assert.True(forInk.CountNonZero() > thin.CountNonZero(), "على القنوات الملوّنة المفروض الخط الرفيع يتخن");
    }

    [Fact]
    public void Trap_under_is_off_by_default()
    {
        var defaults = new SeparationOptions();
        Assert.False(defaults.TrapUnder);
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
