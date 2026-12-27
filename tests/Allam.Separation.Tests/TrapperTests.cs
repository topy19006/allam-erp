using Allam.Separation.Core;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// الترابينج: المقاس بالبكسل من الـDPI، الحدود ٠٫١–٠٫٥ مم، والتوسيع على الحواف
/// المشتركة بس — والفجوة البيضاء اللي بين حبرين لازم تقل بعده.
/// </summary>
public sealed class TrapperTests
{
    [Theory]
    [InlineData(720, 0.1, 3)]
    [InlineData(720, 0.2, 6)]
    [InlineData(720, 0.5, 14)]
    [InlineData(300, 0.2, 2)]
    [InlineData(300, 0.1, 1)]
    public void Radius_comes_from_dpi_and_mm(double dpi, double mm, int expected)
        => Assert.Equal(expected, Trapper.RadiusFor(dpi, mm));

    [Theory]
    [InlineData(0.0, 0.1)]
    [InlineData(0.05, 0.1)]
    [InlineData(0.3, 0.3)]
    [InlineData(0.9, 0.5)]
    public void Mm_is_clamped_to_the_range(double given, double expected)
        => Assert.Equal(expected, Trapper.ClampMm(given), 3);

    [Fact]
    public void Trapping_covers_the_white_gap_between_two_inks()
    {
        // تصميم: أحمر | خط أبيض بعرض ٢ بكسل | أزرق
        const int width = 60;
        const int height = 20;
        var image = new PixelBuffer(width, height, 300);
        var red = Rgb.FromHex("#C0392B");
        var blue = Rgb.FromHex("#1F3A93");
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
            image.SetRgb(x, y, x < 29 ? red : x > 30 ? blue : Rgb.White);

        var options = new SeparationOptions { Dpi = 300, PrintWidthMm = 60 };
        var channels = new List<SeparationChannel>();
        foreach (var ink in new[] { red, blue })
        {
            var mask = new Mask(width, height);
            for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                if (image.GetRgb(x, y) == ink) mask[x, y] = 255;
            channels.Add(new SeparationChannel { Name = "حبر", InkColor = ink, Coverage = mask });
        }

        var (trapped, report) = Trapper.Apply(channels, image, options, 0.5);

        Assert.True(report.RadiusPx >= 1);
        Assert.True(report.TrappedPixels > 0, "مفيش بكسل اتغطى — الترابينج مش شغال");
        Assert.True(report.HaloPixelsAfter < report.HaloPixelsBefore,
            $"الفجوة مقلتش: قبل {report.HaloPixelsBefore} بعد {report.HaloPixelsAfter}");
        Assert.Equal(2, trapped.Count);
    }

    [Fact]
    public void Trapping_does_not_expand_into_the_garment()
    {
        const int width = 40;
        const int height = 10;
        var image = new PixelBuffer(width, height, 300);
        var ink = Rgb.FromHex("#C0392B");
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
            image.SetRgb(x, y, x < 20 ? ink : Rgb.White);

        var mask = new Mask(width, height);
        for (var y = 0; y < height; y++)
        for (var x = 0; x < 20; x++) mask[x, y] = 255;
        var channels = new[] { new SeparationChannel { Name = "أحمر", InkColor = ink, Coverage = mask } };

        var (trapped, report) = Trapper.Apply(channels, image, new SeparationOptions { Dpi = 300 }, 0.5);

        Assert.Equal(0, report.TrappedPixels); // مفيش حبر تاني جنبه، فمفيش تراب على القماش
        Assert.Equal(0, trapped[0].Coverage.CountNonZero() - mask.CountNonZero());
    }
}
