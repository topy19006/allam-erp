using Allam.Separation.Core;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>الأرضية البيضا الأوتوماتيك من شفافية التصميم: بتطلع على القماش الغامق بس، وبشوك ١ مم.</summary>
/// <summary>
/// الحالة الثابتة في ProcessSeparator (LastFragments/LastTrap/LastUnderbase) مشتركة على مستوى العملية،
/// فلازم كل التيستات اللي بتنادي Separate تشتغل بالتتابع — من غير كده التيستات بتتسابق على نفس الحقل
/// وتفشل بشكل عشوائي (FragmentCleanerTests.DisabledCleanup كانت بتفشل ١ من ٨).
/// </summary>
[Collection("ProcessSeparator")]
public class UnderbaseTests
{
    private static PixelBuffer TransparentCircle(double dpi = 300)
    {
        var image = new PixelBuffer(600, 600, dpi);
        for (var y = 0; y < image.Height; y++)
        for (var x = 0; x < image.Width; x++)
        {
            var dx = x - 300;
            var dy = y - 300;
            if (dx * dx + dy * dy <= 200 * 200) image.SetRgb(x, y, Rgb.FromHex("#B0202E"));
        }
        return image;
    }

    private static SeparationOptions Options(Rgb garment, bool auto = true)
    {
        var options = new SeparationOptions
        {
            Process = SeparationProcess.SpotColor,
            MaxColors = 4,
            Dpi = 300,
            PrintWidthMm = 100,
            GarmentColor = garment,
        };
        options.Underbase.AutoFromTransparency = auto;
        return options;
    }

    [Fact]
    public void DarkGarment_TransparentDesign_GetsAWhiteUnderbase()
    {
        var channels = ProcessSeparator.Separate(TransparentCircle(), Options(Rgb.FromHex("#1B1B2F")), out _, out _);
        var report = ProcessSeparator.LastUnderbase;
        Assert.NotNull(report);
        Assert.True(report!.HasTransparency);
        Assert.True(report.Applied);
        Assert.Contains(channels, c => c.Kind == ChannelKind.Underbase);
    }

    [Fact]
    public void LightGarment_SkipsTheUnderbase()
    {
        var channels = ProcessSeparator.Separate(TransparentCircle(), Options(Rgb.White), out _, out _);
        var report = ProcessSeparator.LastUnderbase;
        Assert.NotNull(report);
        Assert.False(report!.Applied);
        Assert.DoesNotContain(channels, c => c.Kind == ChannelKind.Underbase);
    }

    [Fact]
    public void OpaqueDesign_OnDarkGarment_GetsAnUnderbaseFromInkCoverage()
    {
        // تصميم JPEG بخلفية ورق على قماش غامق: مفيش شفافية، فالسيلويت بيتاخد من تغطية الحبر.
        // من غير كده الطبعة بتنزل على القماش الغامق مباشرة وتضيع.
        var image = new PixelBuffer(400, 400, 300);
        image.Fill(Rgb.White);
        for (var y = 100; y < 300; y++)
        for (var x = 100; x < 300; x++)
            image.SetRgb(x, y, Rgb.FromHex("#B0202E"));

        var channels = ProcessSeparator.Separate(image, Options(Rgb.FromHex("#1B1B2F")), out _, out _);
        var report = ProcessSeparator.LastUnderbase!;
        Assert.False(report.HasTransparency);
        Assert.True(report.Applied, report.Reason);
        Assert.Contains("تغطية الحبر", report.Reason);
        var underbase = channels.First(c => c.Kind == ChannelKind.Underbase);
        Assert.True(underbase.Coverage.CountNonZero() > 0);
        // الأرضية جوه الحبر بس: بكسل الورق الأبيض مش داخل فيها
        Assert.Equal(0, underbase.Coverage[5, 5]);
    }

    [Fact]
    public void OpaqueDesign_WithTheOpaqueSwitchOff_ProducesNoUnderbase()
    {
        var image = new PixelBuffer(400, 400, 300);
        image.Fill(Rgb.FromHex("#B0202E"));
        var options = Options(Rgb.FromHex("#1B1B2F"));
        options.Underbase.AutoFromOpaque = false;
        var channels = ProcessSeparator.Separate(image, options, out _, out _);
        var report = ProcessSeparator.LastUnderbase!;
        Assert.False(report.Applied);
        Assert.DoesNotContain(channels, c => c.Kind == ChannelKind.Underbase);
    }

    [Fact]
    public void Shrink_IsOneMillimetre_AtTheImageDpi()
    {
        var channels = ProcessSeparator.Separate(TransparentCircle(), Options(Rgb.FromHex("#1B1B2F")), out _, out _);
        var report = ProcessSeparator.LastUnderbase!;
        // ١ مم على ٣٠٠ DPI = ١٢ بكسل (٠٫٠٣٩٣٧ مم للبكسل).
        Assert.Equal(12, report.ShrinkPx);
        Assert.Equal(1.0, report.ShrinkMm, 3);
        Assert.True(report.ShrunkPixels < report.SilhouettePixels, "الشوك لازم يشيل بكسلات من الحد");
        Assert.True(report.ShrinkRemovedPixels > 0);
        var underbase = channels.First(c => c.Kind == ChannelKind.Underbase);
        Assert.Equal(report.ShrunkPixels, underbase.Coverage.CountNonZero());
    }

    [Fact]
    public void Underbase_NeverGoesOutsideTheInk()
    {
        var channels = ProcessSeparator.Separate(TransparentCircle(), Options(Rgb.FromHex("#1B1B2F")), out _, out _);
        var underbase = channels.First(c => c.Kind == ChannelKind.Underbase);
        var inks = channels.Where(c => c.Kind != ChannelKind.Underbase).ToList();
        for (var y = 0; y < underbase.Coverage.Height; y++)
        for (var x = 0; x < underbase.Coverage.Width; x++)
        {
            if (underbase.Coverage[x, y] == 0) continue;
            Assert.Contains(inks, ink => ink.Coverage[x, y] > 0);
        }
    }

    [Fact]
    public void ThinLineArt_KeepsTheUnderbaseByReducingTheChoke()
    {
        // خطوط رفيعة: الشوك ١ مم كان بيشيل السيلويت كله والقناة تختفي، يعني التصميم
        // بيتطبع على قماش غامق من غير أرضية بيضا خالص. دلوقتي الشوك بيقلّل لحد ما نص
        // السيلويت يفضل، والأرضية تطلع موجودة بعرض الحبر بدل ما تختفي.
        var image = new PixelBuffer(600, 600, 300);
        for (var y = 100; y < 500; y++)
        for (var x = 100; x < 500; x++)
        {
            if (x % 20 < 3) image.SetRgb(x, y, Rgb.FromHex("#101010"));
        }

        var channels = ProcessSeparator.Separate(image, Options(Rgb.FromHex("#1B1B2F")), out _, out _);
        var report = ProcessSeparator.LastUnderbase!;
        Assert.True(report.Applied);
        Assert.True(report.ShrinkPx > report.EffectiveShrinkPx, $"شوك {report.ShrinkPx}px ← فعلي {report.EffectiveShrinkPx}px");
        Assert.Equal(50, report.FloorPercent);
        Assert.False(report.ThinLineRisk, $"removed {report.ShrinkRemovedShare:P0}");
        var underbase = channels.First(c => c.Kind == ChannelKind.Underbase);
        Assert.True(underbase.Coverage.CountNonZero() > 0);
    }

    [Fact]
    public void OnePixelLine_KeepsAnUnderbase()
    {
        // ١ بكسل على ٣٠٠ DPI = ٠٫٠٨٥ مم — أرفع من ٠٫١ مم. حتى الحالة دي لازم تطلع أرضية.
        var image = new PixelBuffer(600, 600, 300);
        for (var y = 100; y < 500; y += 24)
        for (var x = 100; x < 500; x++)
            image.SetRgb(x, y, Rgb.FromHex("#101010"));

        var channels = ProcessSeparator.Separate(image, Options(Rgb.FromHex("#1B1B2F")), out _, out _);
        var report = ProcessSeparator.LastUnderbase!;
        Assert.True(report.Applied, report.Reason);
        var underbase = channels.First(c => c.Kind == ChannelKind.Underbase);
        Assert.True(underbase.Coverage.CountNonZero() > 0);
    }

    [Fact]
    public void SolidShape_DoesNotRaiseTheThinLineWarning()
    {
        ProcessSeparator.Separate(TransparentCircle(), Options(Rgb.FromHex("#1B1B2F")), out _, out _);
        var report = ProcessSeparator.LastUnderbase!;
        Assert.True(report.Applied);
        Assert.False(report.ThinLineRisk, $"removed {report.ShrinkRemovedShare:P0}");
    }

    [Fact]
    public void Disabled_ProducesNoUnderbaseEvenWithTransparency()
    {
        var channels = ProcessSeparator.Separate(TransparentCircle(), Options(Rgb.FromHex("#1B1B2F"), auto: false), out _, out _);
        Assert.DoesNotContain(channels, c => c.Kind == ChannelKind.Underbase);
    }
}
