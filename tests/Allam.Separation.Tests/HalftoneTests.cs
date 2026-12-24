using Allam.Separation.Halftone;
using Xunit;

namespace Allam.Separation.Tests;

public class HalftoneTests
{
    [Theory]
    [InlineData(25)]
    [InlineData(50)]
    [InlineData(75)]
    public void Screen_reproduces_the_requested_tone(int percent)
    {
        var screen = new HalftoneScreen(1200, 45, 45, DotShape.Round);
        byte coverage = (byte)Math.Round(percent / 100.0 * 255);
        int on = 0;
        const int n = 240;
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
                if (screen.IsInk(x, y, coverage)) on++;
        double measured = on * 100.0 / (n * n);
        Assert.InRange(measured, percent - 4, percent + 4);
    }

    [Fact]
    public void Screen_angle_is_exact_on_the_pixel_grid()
    {
        var screen = new HalftoneScreen(1200, 45, 45, DotShape.Round);
        Assert.InRange(screen.EffectiveAngleDegrees, 44, 46);
        Assert.InRange(screen.EffectiveLpi, 42, 48);
    }

    [Fact]
    public void Zero_angle_screen_is_a_straight_lattice()
    {
        var screen = new HalftoneScreen(1200, 45, 0, DotShape.Round);
        Assert.Equal(0, screen.VectorB);
        Assert.True(screen.VectorA > 1);
    }

    [Fact]
    public void Solid_coverage_inks_every_pixel()
    {
        var screen = new HalftoneScreen(1200, 45, 15, DotShape.Round);
        for (int y = 0; y < 40; y++)
            for (int x = 0; x < 40; x++)
                Assert.True(screen.IsInk(x, y, 255));
    }

    [Fact]
    public void Moire_is_flagged_when_two_angles_are_closer_than_30_degrees()
    {
        var warnings = MoireAnalyzer.Check(new[] { ("Black", 45.0), ("Cream", 60.0), ("Blue", 75.0) });
        Assert.Contains(warnings, w => w.First == "Black" && w.Second == "Cream");
        Assert.Contains(warnings, w => w.First == "Cream" && w.Second == "Blue");
        Assert.DoesNotContain(warnings, w => w.First == "Black" && w.Second == "Blue");
    }

    [Fact]
    public void Angle_assigner_keeps_the_guide_angles()
    {
        var taken = new List<double>();
        Assert.Equal(45, AngleAssigner.ForInk("Black", 0.0, taken)); taken.Add(45);
        Assert.Equal(75, AngleAssigner.ForInk("Blue", 0.3, taken)); taken.Add(75);
        Assert.Equal(0, AngleAssigner.ForInk("Yellow", 0.9, taken));
    }
}
