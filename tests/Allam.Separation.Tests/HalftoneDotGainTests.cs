using Allam.Separation.Halftone;
using Xunit;

namespace Allam.Separation.Tests;

public sealed class HalftoneDotGainTests
{
    private static double InkShare(HalftoneScreen screen, byte coverage, int size = 240)
    {
        int inked = 0;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                if (screen.IsInk(x, y, coverage)) inked++;
        return (double)inked / (size * size);
    }

    [Fact]
    public void Solid_coverage_prints_solid_and_zero_prints_nothing()
    {
        var screen = new HalftoneScreen(1200, 45, 45, DotShape.Round);
        Assert.Equal(1.0, InkShare(screen, 255), 3);
        Assert.Equal(0.0, InkShare(screen, 0), 3);
    }

    [Fact]
    public void Half_coverage_prints_half_the_area()
    {
        var screen = new HalftoneScreen(1200, 45, 45, DotShape.Ellipse);
        Assert.InRange(InkShare(screen, 128), 0.45, 0.55);
    }

    [Fact]
    public void Dot_gain_grows_midtones_and_leaves_flats_alone()
    {
        var plain = new HalftoneScreen(1200, 45, 45, DotShape.Round);
        var gained = new HalftoneScreen(1200, 45, 45, DotShape.Round, 25);

        Assert.True(InkShare(gained, 128) > InkShare(plain, 128) + 0.05);
        Assert.Equal(plain.Transfer(255), gained.Transfer(255));
        Assert.Equal(plain.Transfer(0), gained.Transfer(0));
    }

    [Fact]
    public void Negative_dot_gain_shrinks_midtones()
    {
        var plain = new HalftoneScreen(1200, 45, 45, DotShape.Round);
        var compensated = new HalftoneScreen(1200, 45, 45, DotShape.Round, -25);
        Assert.True(InkShare(compensated, 128) < InkShare(plain, 128) - 0.05);
    }

    [Theory]
    [InlineData(20, 35)]
    [InlineData(90, 65)]
    [InlineData(45, 45)]
    public void Lpi_is_clamped_to_the_shop_range(double input, double expected)
        => Assert.Equal(expected, HalftoneSettings.ClampLpi(input));

    [Fact]
    public void Black_always_takes_the_45_degree_screen()
    {
        Assert.Equal(45, AngleAssigner.PresetForInk("Black", 0.02, Array.Empty<double>()));
        Assert.Equal(45, AngleAssigner.PresetForInk("Charcoal", 0.1, new[] { 15.0 }));

        var red = AngleAssigner.PresetForInk("Red", 0.45, new[] { 45.0 });
        var blue = AngleAssigner.PresetForInk("Blue", 0.4, new[] { 45.0, red });
        Assert.Contains(red, HalftoneSettings.StandardAngles);
        Assert.Contains(blue, HalftoneSettings.StandardAngles);
        Assert.NotEqual(red, blue);
    }

    [Fact]
    public void Preview_renders_the_same_dots_the_film_would_print()
    {
        var coverage = new Allam.Separation.Core.Mask(120, 120);
        for (int y = 0; y < 120; y++)
            for (int x = 0; x < 120; x++)
                coverage[x, y] = x < 60 ? (byte)255 : (byte)128; // نص سادة ونص ٥٠٪

        var screen = new HalftoneScreen(1200, 45, 45, DotShape.Round);
        var preview = HalftonePreview.Render(coverage, screen);

        // النص السادة بيتطبع كله
        int solidInked = 0;
        for (int y = 0; y < 120; y++)
            for (int x = 0; x < 60; x++)
                if (preview.GetRgb(x, y).R < 128) solidInked++;
        Assert.Equal(120 * 60, solidInked);

        // والنص ٥٠٪ بيتطبع حوالي النص
        double share = HalftonePreview.InkShare(coverage, screen);
        Assert.InRange(share, 0.70, 0.80); // ١٠٠٪ للنص السادة + ~٥٠٪ للنص التاني
    }

    [Theory]
    [InlineData(64, 0.25)]
    [InlineData(128, 0.50)]
    [InlineData(191, 0.75)]
    [InlineData(230, 0.90)]
    public void Requested_coverage_prints_the_same_area(byte coverage, double expected)
    {
        var screen = new HalftoneScreen(1200, 45, 45, DotShape.Round);
        // القياس على مساحة كبيرة عشان خطأ تقريب الخلية يبقى صغير
        Assert.InRange(InkShare(screen, coverage, 600), expected - 0.04, expected + 0.04);
    }

    [Fact]
    public void Coverage_accuracy_holds_for_ellipse_and_square_dots()
    {
        foreach (var shape in new[] { DotShape.Ellipse, DotShape.Square })
        {
            var screen = new HalftoneScreen(1200, 45, 45, shape);
            Assert.InRange(InkShare(screen, 128, 600), 0.46, 0.54);
        }
    }

    [Fact]
    public void Band_rendering_matches_the_full_channel_render()
    {
        const int w = 160, h = 120;
        var coverage = new byte[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                coverage[y * w + x] = (byte)((x < w / 2) ? 255 : 128);

        var screen = new HalftoneScreen(1200, 45, 45, DotShape.Ellipse, 10);
        var full = HalftonePreview.Render(coverage, w, h, screen);

        var band = new byte[40 * w * 4];
        for (int start = 0; start < h; start += 40)
        {
            Array.Clear(band);
            HalftonePreview.RenderBand(coverage, w, h, start, 40, screen, null, band);
            for (int row = 0; row < 40; row++)
                for (int x = 0; x < w; x++)
                {
                    bool bandInk = band[(row * w + x) * 4 + 3] == 255;
                    bool fullInk = full.GetAlpha(x, start + row) == 255;
                    Assert.Equal(fullInk, bandInk);
                }
        }
    }

    [Fact]
    public void Single_channel_api_keeps_eight_bit_coverage()
    {
        const int w = 64, h = 64;
        var coverage = new byte[w * h];
        Array.Fill(coverage, (byte)128);
        var screen = new HalftoneScreen(1200, 45, 45, DotShape.Round);
        // ١٢٨ لازم يتطبع ~٥٠٪ — لو التغطية اتضغطت لبت واحد النتيجة تبقى ٠ أو ١٠٠
        Assert.InRange(HalftonePreview.InkShare(coverage, w, h, screen), 0.44, 0.56);
    }
}
