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
        options.Garment.Color = Rgb.White;
        options.Garment.AutoUnderbase = true;

        var result = new SeparationEngine().Separate(design, options);
        Assert.Null(result.Underbase);
    }
}
