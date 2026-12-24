using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// الخلفية مش حبر، وكل قناة بافرها لوحدها، والحدود لبكسل واحد.
/// </summary>
public class ChannelOwnershipTests
{
    /// <summary>خلفية بيضا سادة + مربع أحمر في النص.</summary>
    private static PixelBuffer RedSquareOnWhite()
    {
        var buffer = new PixelBuffer(600, 600, 300);
        buffer.Fill(Rgb.White);
        for (int y = 200; y < 400; y++)
            for (int x = 200; x < 400; x++)
                buffer.SetRgb(x, y, new Rgb(200, 30, 40));
        return buffer;
    }

    [Fact]
    public void Solid_background_is_not_counted_as_an_ink()
    {
        var options = new SeparationOptions { TargetChannelCount = 3, Dpi = 300, GenerateBlack = false };
        options.Garment.GarmentColor = Rgb.White;

        var result = new SeparationEngine().Separate(RedSquareOnWhite(), options);

        // الخلفية البيضا ٥٦٠×٦٠٠ ناقص المربع — لو اتحسبت حبر القناة البيضا هتبقى ضخمة
        var white = result.Channels.FirstOrDefault(c => c.Kind == ChannelKind.White);
        long whitePixels = white?.Coverage.CountNonZero() ?? 0;
        Assert.True(whitePixels < 5000, $"الخلفية اتحسبت حبر: القناة البيضا {whitePixels:N0} بكسل");

        var red = result.Channels.First(c => c.InkColor.R > 150 && c.InkColor.G < 90);
        Assert.InRange(red.Coverage.CountNonZero(), 200 * 200 * 0.9, 200 * 200 * 1.1);
    }

    [Fact]
    public void Each_channel_owns_its_own_buffer()
    {
        var options = new SeparationOptions { TargetChannelCount = 4, Dpi = 300, GenerateBlack = true, TrapUnder = false };
        options.Garment.GarmentColor = new Rgb(18, 18, 28);

        var result = new SeparationEngine().Separate(RedSquareOnWhite(), options);
        Assert.True(result.Channels.Count > 1);

        var buffers = result.Channels.Select(c => c.Coverage.Data).ToArray();
        for (int i = 0; i < buffers.Length; i++)
            for (int j = i + 1; j < buffers.Length; j++)
                Assert.False(ReferenceEquals(buffers[i], buffers[j]), $"قناتين بيشاركوا نفس البافر: {result.Channels[i].Name} و{result.Channels[j].Name}");

        // تعديل بكسل في قناة مايغيّرش قناة تانية
        var before = result.Channels.Select(c => c.Coverage.CountNonZero()).ToArray();
        var first = result.Channels[0];
        int changed = Array.IndexOf(first.Coverage.Data, (byte)0);
        if (changed >= 0) first.Coverage.Data[changed] = 255;
        var after = result.Channels.Select(c => c.Coverage.CountNonZero()).ToArray();

        for (int i = 1; i < before.Length; i++)
            Assert.Equal(before[i], after[i]);
    }

    [Fact]
    public void A_pixel_belongs_to_one_colour_ink_only()
    {
        var options = new SeparationOptions { TargetChannelCount = 4, Dpi = 300, GenerateBlack = false, TrapUnder = false };
        options.Garment.GarmentColor = Rgb.White;

        var result = new SeparationEngine().Separate(Designs.TwoTouchingSquares(200, new Rgb(200, 30, 40), 300), options);
        var inks = result.Channels.Where(c => c.Kind == ChannelKind.Color || c.Kind == ChannelKind.White).ToList();

        int shared = 0;
        for (int i = 0; i < inks[0].Coverage.Data.Length; i++)
        {
            int owners = inks.Count(c => c.Coverage.Data[i] > 0);
            if (owners > 1) shared++;
        }
        Assert.Equal(0, shared);
    }
}
