using Allam.Separation.Core;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// التراب الاتجاهي: الحبر الأفتح هو اللي بيمتد تحت الحبر الأغمق (اللي بيتطبع بعده)،
/// والأغمق ما بيمتدش تحت الأفتح. الافتراضي (متماثل) بيمد الاتنين في بعض.
/// </summary>
public class TrapUnderTests
{
    private static PixelBuffer TwoInks(out Mask light, out Mask dark)
    {
        var image = new PixelBuffer(200, 100, 300);
        image.Fill(Rgb.White);
        light = new Mask(200, 100);
        dark = new Mask(200, 100);
        for (var y = 20; y < 80; y++)
        {
            for (var x = 20; x < 100; x++) { light[x, y] = 255; image.SetRgb(x, y, Rgb.FromHex("#F2C200")); }
            for (var x = 100; x < 180; x++) { dark[x, y] = 255; image.SetRgb(x, y, Rgb.FromHex("#111111")); }
        }
        return image;
    }

    private static (SeparationChannel Light, SeparationChannel Dark, TrapReport Report) Trap(bool directional)
    {
        var image = TwoInks(out var lightMask, out var darkMask);
        var light = new SeparationChannel
        {
            Name = "أصفر", InkColor = Rgb.FromHex("#F2C200"), Coverage = lightMask, PressOrder = 0,
        };
        var dark = new SeparationChannel
        {
            Name = "أسود", InkColor = Rgb.FromHex("#111111"), Coverage = darkMask, PressOrder = 1,
            Kind = ChannelKind.Black,
        };
        var options = new SeparationOptions { Dpi = 300 };
        options.Trap.Enabled = true;
        options.Trap.UnderDarkOnly = directional;
        var (channels, report) = Trapper.Apply(new[] { light, dark }, image, options, 0.3);
        return (channels[0], channels[1], report);
    }

    [Fact]
    public void Directional_trap_extends_the_light_ink_under_the_dark_one_only()
    {
        var (light, dark, report) = Trap(true);

        Assert.True(light.Coverage[100, 50] != 0, "الأفتح المفروض يمتد تحت الأغمق");
        Assert.Equal(0, dark.Coverage[99, 50]);
        Assert.True(report.UnderDarkPixels > 0);
        Assert.True(report.SkippedDirection > 0);
    }

    [Fact]
    public void Symmetric_trap_still_extends_both_ways_by_default()
    {
        var (light, dark, report) = Trap(false);

        Assert.True(light.Coverage[100, 50] != 0);
        Assert.True(dark.Coverage[99, 50] != 0);
        Assert.Equal(0, report.SkippedDirection);
    }

    [Fact]
    public void Halo_is_measured_before_and_after_in_both_modes()
    {
        var directional = Trap(true).Report;
        var symmetric = Trap(false).Report;

        Assert.True(directional.HaloPixelsAfter <= directional.HaloPixelsBefore);
        Assert.True(symmetric.HaloPixelsAfter <= symmetric.HaloPixelsBefore);
    }
}
