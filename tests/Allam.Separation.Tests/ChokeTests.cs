using Allam.Separation.Colors;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

public class ChokeTests
{
    [Fact]
    public void Choke_pulls_the_colour_back_under_black_by_the_typed_amount()
    {
        var design = Designs.TwoTouchingSquares(600, new Rgb(220, 30, 40), 300);
        var options = new SeparationOptions { TargetChannelCount = 3, Dpi = 300 };
        options.MinStrokeMm = 0;
        options.CloseGapsByReconstruction = false;
        options.TrapUnder = false;
        options.Garment.Color = new Rgb(18, 18, 28);
        options.Underbase.Enabled = false;
        options.Choke.Enabled = true;
        options.Choke.UnderBlackMm = 0.3;

        var result = new SeparationEngine().Separate(design, options);
        var black = result.Channels.First(c => c.Kind == ChannelKind.Black);
        var red = result.Channels.First(c => c.InkColor.R > 150);

        var blackBox = black.Coverage.Box();
        var redBox = red.Coverage.Box();
        double pxPerMm = 300 / 25.4;

        Assert.Equal(300, blackBox.Right);
        Assert.InRange((redBox.X - 300) / pxPerMm, 0.3 - 0.35, 0.3 + 0.35);
    }

    [Fact]
    public void Choke_off_keeps_the_colours_touching()
    {
        var design = Designs.TwoTouchingSquares(600, new Rgb(220, 30, 40), 300);
        var options = new SeparationOptions { TargetChannelCount = 3, Dpi = 300 };
        options.MinStrokeMm = 0;
        options.CloseGapsByReconstruction = false;
        options.TrapUnder = false;
        options.Garment.Color = new Rgb(18, 18, 28);
        options.Underbase.Enabled = false;
        options.Choke.Enabled = false;

        var result = new SeparationEngine().Separate(design, options);
        var red = result.Channels.First(c => c.InkColor.R > 150);
        Assert.Equal(300, red.Coverage.Box().X);
    }
}
