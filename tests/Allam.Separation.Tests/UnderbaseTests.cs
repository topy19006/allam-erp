using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

public class UnderbaseTests
{
    [Theory]
    [InlineData(0.25)]
    [InlineData(0.5)]
    [InlineData(1.0)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void Underbase_is_smaller_by_exactly_the_typed_amount(double amountMm)
    {
        var design = Designs.SolidSquare(600, 600, new Rgb(200, 30, 40), 200, 200, 200, 300);
        var options = new SeparationOptions { TargetChannelCount = 3, Dpi = 300 };
        options.MinStrokeMm = 0;
        options.CloseGapsByReconstruction = false;
        options.TrapUnder = false;
        options.Garment.Color = new Rgb(18, 18, 28);
        options.Underbase.Enabled = true;
        options.Underbase.AmountMm = amountMm;
        options.Underbase.Style = HalftoneStyle.Solid;
        options.Choke.Enabled = false;

        var result = new SeparationEngine().Separate(design, options);
        var underbase = result.Underbase;
        Assert.NotNull(underbase);

        var artwork = Mask.UnionAll(result.Channels.Where(c => c.Kind != ChannelKind.Underbase).Select(c => c.Coverage));
        var art = artwork.Box();
        var bas = underbase!.Coverage.Box();
        double pxPerMm = 300 / 25.4;

        Assert.InRange((bas.X - art.X) / pxPerMm, amountMm - 0.35, amountMm + 0.35);
        Assert.InRange((art.Right - bas.Right) / pxPerMm, amountMm - 0.35, amountMm + 0.35);
        Assert.InRange((bas.Y - art.Y) / pxPerMm, amountMm - 0.35, amountMm + 0.35);
        Assert.InRange((art.Bottom - bas.Bottom) / pxPerMm, amountMm - 0.35, amountMm + 0.35);
    }

    [Fact]
    public void Underbase_never_leaves_the_artwork()
    {
        var design = Designs.SolidSquare(400, 400, new Rgb(20, 120, 200), 120, 120, 160, 300);
        var options = new SeparationOptions { TargetChannelCount = 3 };
        options.MinStrokeMm = 0;
        options.CloseGapsByReconstruction = false;
        options.TrapUnder = false;
        options.Garment.Color = new Rgb(15, 15, 20);
        options.Underbase.AmountMm = 1.0;

        var result = new SeparationEngine().Separate(design, options);
        var underbase = result.Underbase!;
        var artwork = Mask.UnionAll(result.Channels.Where(c => c.Kind != ChannelKind.Underbase).Select(c => c.Coverage));

        for (int i = 0; i < underbase.Coverage.Data.Length; i++)
            if (underbase.Coverage.Data[i] > 0)
                Assert.True(artwork.Data[i] > 0, "الأرضية خرجت بره التصميم");
    }

    [Fact]
    public void Light_garment_with_auto_underbase_skips_the_underbase()
    {
        var design = Designs.SolidSquare(300, 300, new Rgb(200, 30, 40), 80, 80, 140, 300);
        var options = new SeparationOptions();
        options.MinStrokeMm = 0;
        options.CloseGapsByReconstruction = false;
        options.TrapUnder = false;
        options.Garment.Color = Rgb.White;
        options.Garment.AutoUnderbase = true;

        var result = new SeparationEngine().Separate(design, options);
        Assert.Null(result.Underbase);
    }

    [Fact]
    public void Underbase_choke_is_a_user_setting_with_presets()
    {
        var options = new SeparationOptions();
        options.MinStrokeMm = 0;
        options.CloseGapsByReconstruction = false;
        options.TrapUnder = false;
        Assert.Equal(0.5, options.Underbase.UnderbaseChokeMm, 3); // الافتراضي الجديد
        Assert.Equal(new[] { 0.25, 0.5, 0.75, 1.0 }, UnderbaseOptions.ChokePresetsMm);

        // نفس القيمة من الاسمين
        options.Underbase.UnderbaseChokeMm = 0.75;
        Assert.Equal(0.75, options.Underbase.AmountMm, 3);

        // ومحدودة بين ٠ و٢ مم
        options.Underbase.UnderbaseChokeMm = 5;
        Assert.Equal(2, options.Underbase.UnderbaseChokeMm, 3);
    }

    [Fact]
    public void Measured_underbase_inset_follows_the_choke_value()
    {
        foreach (double choke in new[] { 0.25, 0.5, 0.75, 1.0 })
        {
            var image = Designs.SolidSquare(600, 600, new Rgb(200, 30, 40), 200, 200, 200, 300);
            var options = new SeparationOptions { TargetChannelCount = 3, Dpi = 300 };
        options.MinStrokeMm = 0;
        options.CloseGapsByReconstruction = false;
        options.TrapUnder = false;
            options.Garment.Color = new Rgb(18, 18, 28);
            options.Underbase.Enabled = true;
            options.Underbase.Style = HalftoneStyle.Solid;
            options.Choke.Enabled = false;
            options.Underbase.UnderbaseChokeMm = choke;

            var result = new SeparationEngine().Separate(image, options);
            var underbase = result.Underbase;
            Assert.NotNull(underbase);

            // الأرضية أصغر من الشكل الأصلي بالمسافة المطلوبة (تقريب نصف بكسل)
            double pxPerMm = image.Dpi / 25.4;
            double expectedPx = 200 - 2 * choke * pxPerMm;
            var box = underbase!.Coverage.Box();
            Assert.InRange(box.Width, expectedPx - 2, expectedPx + 2);
        }
    }
}
