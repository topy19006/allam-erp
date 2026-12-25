using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// قناة السبوت صلبة افتراضيًا، والتونال لكل قناة بيتظبط من الشاشة باسم القناة.
/// الاختبار بيقفل الاتنين: القناة المسطّحة بتطلع ٠/٢٥٥، والقناة اللي المشغّل فتحها تونال
/// بتحتفظ بالتدرّج، واللي قفلها تونال بتتحوّل قناع صلب.
/// </summary>
public class ChannelTonalOverrideTests
{
    /// <summary>مربع أحمر متدرّج من ٣٠٪ لـ١٠٠٪ — تدرّج حقيقي، مش لون مسطّح.</summary>
    private static PixelBuffer GradientSquare(int size = 400)
    {
        var buffer = new PixelBuffer(size, size, 300);
        var garment = Rgb.White;
        var red = new Rgb(210, 30, 40);
        for (int y = 60; y < size - 60; y++)
            for (int x = 60; x < size - 60; x++)
            {
                double t = 0.3 + 0.7 * (x - 60) / (double)(size - 120);
                buffer.SetRgb(x, y, Rgb.Lerp(garment, red, t));
            }
        return buffer;
    }

    private static SeparationOptions Options() => new()
    {
        Dpi = 600,
        TargetChannelCount = 2,
        GenerateBlack = false,
        TrapUnder = false,
        Despeckle = false,
        MinStrokeMm = 0,
        RemoveBackground = false,
        Quality = { Enabled = false },
    };

    private static SeparationChannel Colour(SeparationResult result) =>
        result.Channels.First(c => c.Kind == ChannelKind.Color);

    private static bool IsBinary(Mask mask)
    {
        foreach (var value in mask.Data)
            if (value is not (0 or 255)) return false;
        return true;
    }

    private static bool HasTones(Mask mask)
    {
        foreach (var value in mask.Data)
            if (value is > 0 and < 255) return true;
        return false;
    }

    [Fact]
    public void A_spot_channel_can_be_forced_solid()
    {
        var design = GradientSquare();
        var first = new SeparationEngine().Separate(design, Options());
        var name = Colour(first).Name;

        var options = Options();
        options.ChannelTonalOverrides[name] = false;
        var solid = new SeparationEngine().Separate(design, options);

        Assert.True(IsBinary(Colour(solid).Coverage), "القناة المقفولة تونال لسه فيها تدرّج");
    }

    [Fact]
    public void A_spot_channel_can_be_forced_tonal()
    {
        var design = GradientSquare();
        var first = new SeparationEngine().Separate(design, Options());
        var name = Colour(first).Name;

        var options = Options();
        options.ChannelTonalOverrides[name] = true;
        var tonal = new SeparationEngine().Separate(design, options);

        Assert.True(HasTones(Colour(tonal).Coverage), "القناة المفتوحة تونال طلعت صلبة");
    }

    [Fact]
    public void The_override_does_not_change_the_other_channels()
    {
        var design = GradientSquare();
        var baseline = new SeparationEngine().Separate(design, Options());
        var name = Colour(baseline).Name;

        var options = Options();
        options.ChannelTonalOverrides[name] = true;
        var tonal = new SeparationEngine().Separate(design, options);

        // الأرضية (لو ظهرت) مش بتتأثر بمفتاح السبوت.
        var before = baseline.Channels.Where(c => c.Kind != ChannelKind.Color).Select(c => c.Name).ToList();
        var after = tonal.Channels.Where(c => c.Kind != ChannelKind.Color).Select(c => c.Name).ToList();
        Assert.Equal(before, after);
    }
}
