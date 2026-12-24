using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// الخلفية = القميص. تصميم بخلفية غامقة (SILENCED #111111) لازم يطلع منه:
/// لون قماش غامق + فيلم أرضية. من غير كده البرنامج بيطلع ٣ أفلام والفيلم اللي في إيد
/// محمد فيه أرضية — والفرق بيبان على الشاشة مش في التقرير.
/// </summary>
public class GarmentFromBackgroundTests
{
    private static PixelBuffer DarkBackgroundDesign()
    {
        var buffer = new PixelBuffer(240, 240, 300);
        buffer.Fill(new Rgb(17, 17, 17));
        for (var y = 90; y < 150; y++)
            for (var x = 90; x < 150; x++)
                buffer.SetRgb(x, y, new Rgb(220, 40, 40));
        return buffer;
    }

    [Fact]
    public void Dark_background_sets_the_garment_colour_and_keeps_the_underbase()
    {
        var image = DarkBackgroundDesign();
        var options = new SeparationOptions
        {
            Dpi = 300,
            Underbase = { Mode = UnderbaseMode.Auto, AmountMm = 0.5 },
        };

        var result = new SeparationEngine().Separate(image, options);

        Assert.True(options.Garment.IsColorSpecified, "لون القماش ما اتحددش من الخلفية");
        Assert.True(options.Garment.Color.Luminance < 0.2,
            $"لون القماش طلع فاتح ({options.Garment.Color.ToHex()}) — المفروض غامق زي الخلفية");
        Assert.Contains(result.Warnings, w => w.Code == "GARMENT_FROM_BACKGROUND");
        Assert.Contains(result.Channels, c => c.Kind == ChannelKind.Underbase);
    }

    [Fact]
    public void White_background_leaves_the_garment_light_and_drops_the_underbase()
    {
        var buffer = new PixelBuffer(240, 240, 300);
        buffer.Fill(new Rgb(242, 242, 242));
        for (var y = 90; y < 150; y++)
            for (var x = 90; x < 150; x++)
                buffer.SetRgb(x, y, new Rgb(220, 40, 40));

        var options = new SeparationOptions
        {
            Dpi = 300,
            Underbase = { Mode = UnderbaseMode.Auto, AmountMm = 0.5 },
        };

        var result = new SeparationEngine().Separate(buffer, options);

        Assert.True(options.Garment.Color.Luminance > 0.8, "القماش المفروض يطلع فاتح");
        Assert.DoesNotContain(result.Channels, c => c.Kind == ChannelKind.Underbase);
    }
}
