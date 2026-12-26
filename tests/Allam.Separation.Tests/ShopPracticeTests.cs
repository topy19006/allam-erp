using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Halftone;
using Allam.Separation.Layout;
using Allam.Separation.Output;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>Rules taken from working printers' tutorials (see docs/research-videos.md).</summary>
public class ShopPracticeTests
{
    private static PixelBuffer BlackAndBlueBlocks()
    {
        var buffer = new PixelBuffer(600, 400, 300);
        for (int y = 100; y < 300; y++)
            for (int x = 100; x < 300; x++) buffer.SetRgb(x, y, Rgb.Black);
        for (int y = 100; y < 300; y++)
            for (int x = 300; x < 500; x++) buffer.SetRgb(x, y, new Rgb(120, 190, 240));
        return buffer;
    }

    [Fact]
    public void Underbase_is_knocked_out_under_dark_inks()
    {
        var options = new SeparationOptions { Dpi = 300, TargetChannelCount = 4 };
        options.Garment.Color = new Rgb(18, 18, 28);
        options.Underbase.Enabled = true;
        options.Underbase.AmountMm = 1.0;
        options.Underbase.KnockoutDarkInks = true;
        options.Choke.Enabled = false;

        var result = new SeparationEngine().Separate(BlackAndBlueBlocks(), options);
        var underbase = result.Underbase!;

        // 200,200 is inside the black block; 400,200 is inside the light blue block.
        Assert.Equal(0, underbase.Coverage[200, 200]);
        Assert.True(underbase.Coverage[400, 200] > 0, "الأرضية لازم تفضل تحت اللون الفاتح");
        Assert.Contains(result.Warnings, w => w.Code == "UNDERBASE_DARK_KNOCKOUT");
    }

    [Fact]
    public void Underbase_covers_dark_inks_when_the_knockout_is_off()
    {
        var options = new SeparationOptions { Dpi = 300, TargetChannelCount = 4 };
        options.Garment.Color = new Rgb(18, 18, 28);
        options.Underbase.KnockoutDarkInks = false;
        options.Choke.Enabled = false;

        var result = new SeparationEngine().Separate(BlackAndBlueBlocks(), options);
        Assert.True(result.Underbase!.Coverage[200, 200] > 0);
    }

    [Fact]
    public void Lpi_that_the_mesh_cannot_hold_warns_with_a_safe_value()
    {
        // A screen that carries a tone (a shade of the red), not one flat block: the mesh limit
        // only matters where the screen has to print dots.
        var buffer = new PixelBuffer(400, 300, 300);
        for (int y = 80; y < 220; y++)
            for (int x = 80; x < 320; x++)
            {
                double t = (x - 80) / 240.0;
                buffer.SetRgb(x, y, new Rgb((byte)(200 - 80 * t), (byte)(60 - 30 * t), (byte)(40 - 20 * t)));
            }

        var options = new SeparationOptions { Dpi = 300 };
        options.Garment.Color = new Rgb(18, 18, 28);
        options.MeshLinesPerCm = 43;      // 110 mesh
        options.Halftone.Lpi = 45;

        var result = new SeparationEngine().Separate(buffer, options);
        var warning = Assert.Single(result.Warnings, w => w.Code == "LPI_TOO_HIGH_FOR_MESH");
        Assert.Contains("LPI", warning.Message);
    }

    [Fact]
    public void Faint_tones_below_the_minimum_dot_print_nothing()
    {
        var layout = FilmLayout.Create(100, 80, new SeparationOptions { Dpi = 150 }, new List<SeparationWarning>());
        var coverage = new Mask(100, 80);
        for (int y = 0; y < 80; y++)
            for (int x = 0; x < 100; x++)
                coverage[x, y] = (byte)(x < 50 ? 13 : 51); // 5% and 20%

        var channel = new SeparationChannel
        {
            Name = "Test",
            InkColor = new Rgb(20, 20, 20),
            Coverage = coverage,
            Style = HalftoneStyle.Halftone,
            Lpi = 45,
            AngleDegrees = 45,
            MinDotPercent = 10,
            MaxDotPercent = 100,
        };

        // الاختبار ده عن أقل نقطة، مش عن اتجاه الفيلم — بنقفل العكس عشان نص الشمال يفضل شمال.
        var filmOptions = new SeparationOptions { Dpi = 150 };
        filmOptions.Film.MirrorForExposure = false;
        var page = FilmRenderer.Render(channel, layout, filmOptions);
        int leftInk = 0, rightInk = 0;
        int px0 = layout.PrintXPx, py0 = layout.PrintYPx;
        for (int y = 0; y < layout.PrintHeightPx; y++)
            for (int x = 0; x < layout.PrintWidthPx; x++)
            {
                bool dark = page.GetRgb(px0 + x, py0 + y).R < 128;
                if (!dark) continue;
                if (x < layout.PrintWidthPx / 2) leftInk++; else rightInk++;
            }

        Assert.Equal(0, leftInk);
        Assert.True(rightInk > 0, "الـ20% لازم تطبع نقط");
    }

    [Fact]
    public void Safe_lpi_helper_follows_the_mesh_ratio()
    {
        Assert.Equal(31, Math.Floor(43 * 2.54 / SeparationEngine.MeshLpiRatioMinimum));
    }
}

public class DefaultsTests
{
    [Fact]
    public void Shop_defaults_are_two_tenths_millimetre_and_600_dpi()
    {
        var options = new SeparationOptions();
        Assert.Equal(0.5, options.Underbase.UnderbaseChokeMm, 3);
        Assert.Equal(600, options.Dpi, 3);
        Assert.True(options.Underbase.Enabled);
        Assert.True(options.Underbase.KnockoutDarkInks);
    }
}

public class BlackChannelTests
{
    private static PixelBuffer GradientDesign()
    {
        var buffer = new PixelBuffer(300, 200, 300);
        for (int y = 0; y < 200; y++)
            for (int x = 0; x < 300; x++)
            {
                byte v = (byte)(x * 255 / 299);
                buffer.SetRgb(x, y, new Rgb(v, v, v));
            }
        return buffer;
    }

    [Fact]
    public void Black_strength_scales_the_generated_channel()
    {
        var source = GradientDesign();
        var full = SeparationEngine.GenerateBlackTone(source, BlackLevel.Detailed, 100);
        var half = SeparationEngine.GenerateBlackTone(source, BlackLevel.Detailed, 50);

        long fullSum = 0, halfSum = 0;
        for (int i = 0; i < full.Data.Length; i++) { fullSum += full.Data[i]; halfSum += half.Data[i]; }

        Assert.True(fullSum > 0);
        Assert.InRange(halfSum / (double)fullSum, 0.45, 0.55);
    }

    [Fact]
    public void Skeletal_black_touches_less_of_the_image_than_sharper()
    {
        var source = GradientDesign();
        long skeletal = SeparationEngine.GenerateBlackTone(source, BlackLevel.Skeletal).CountNonZero();
        long sharper = SeparationEngine.GenerateBlackTone(source, BlackLevel.Sharper).CountNonZero();
        Assert.True(sharper > skeletal, "الدرجة الأقوى لازم تغطي مساحة أكبر");
    }
}

public class PowerMergeTests
{
    [Fact]
    public void Power_merge_folds_sources_into_the_target_channel()
    {
        var buffer = new PixelBuffer(600, 300, 300);
        for (int y = 80; y < 220; y++)
        {
            for (int x = 60; x < 200; x++) buffer.SetRgb(x, y, new Rgb(200, 60, 40));
            for (int x = 240; x < 380; x++) buffer.SetRgb(x, y, new Rgb(40, 160, 70));
            for (int x = 420; x < 560; x++) buffer.SetRgb(x, y, new Rgb(40, 90, 200));
        }

        var options = new SeparationOptions { Dpi = 300, TargetChannelCount = 4 };
        options.Garment.Color = new Rgb(18, 18, 28);
        options.Underbase.Enabled = false;
        options.Choke.Enabled = false;

        var before = new SeparationEngine().Separate(buffer, options);
        Assert.True(before.Channels.Count >= 3);

        var green = before.Channels.OrderByDescending(c => c.InkColor.G).First();
        var blue = before.Channels.OrderByDescending(c => c.InkColor.B).First();
        Assert.NotEqual(green.Name, blue.Name);
        options.MergeRequests.Add(new ChannelMergeRequest(blue.Name, green.Name));

        var after = new SeparationEngine().Separate(buffer, options);
        Assert.True(after.Channels.Count < before.Channels.Count);
        Assert.DoesNotContain(after.Channels, c => c.Name == green.Name);
        var merged = after.ByName(blue.Name)!;
        Assert.True(merged.InkedPixels > before.ByName(blue.Name)!.InkedPixels);
        Assert.Contains(after.Warnings, w => w.Code == "POWER_MERGE");
    }
}

public class ColorCrunchTests
{
    private static PixelBuffer FiveColours()
    {
        var buffer = new PixelBuffer(800, 300, 300);
        var colours = new[]
        {
            new Rgb(200, 40, 40), new Rgb(40, 160, 70), new Rgb(40, 90, 200),
            new Rgb(230, 200, 30), new Rgb(120, 60, 160),
        };
        for (int y = 80; y < 220; y++)
            for (int i = 0; i < colours.Length; i++)
                for (int x = 40 + i * 150; x < 40 + i * 150 + 120; x++)
                    buffer.SetRgb(x, y, colours[i]);
        return buffer;
    }

    private static SeparationOptions Options()
    {
        var options = new SeparationOptions { Dpi = 300, TargetChannelCount = 8, PressStations = 3 };
        options.Garment.Color = new Rgb(18, 18, 28);
        options.Underbase.Enabled = false;
        options.Choke.Enabled = false;
        return options;
    }

    [Fact]
    public void Crunch_is_off_by_default_and_only_suggests_itself()
    {
        var result = new SeparationEngine().Separate(FiveColours(), Options());
        Assert.True(result.Channels.Count > 3);
        Assert.Contains(result.Warnings, w => w.Code == "TOO_MANY_CHANNELS");
        Assert.Contains(result.Warnings, w => w.Code == "COLOR_CRUNCH_SUGGESTED");
    }

    [Fact]
    public void Crunch_merges_down_to_the_press_station_count()
    {
        var options = Options();
        options.ColorCrunch = true;
        var result = new SeparationEngine().Separate(FiveColours(), options);

        Assert.True(result.Channels.Count <= 3, $"طلع {result.Channels.Count} قناة");
        Assert.Contains(result.Warnings, w => w.Code == "COLOR_CRUNCH");
        Assert.DoesNotContain(result.Warnings, w => w.Code == "COLOR_CRUNCH_SUGGESTED");
    }
}
