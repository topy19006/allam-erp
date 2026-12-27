using Allam.Separation.Core;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>ΔE2000: الأرقام المرجعية المعروفة + سلوك الدمج تحت ٣.</summary>
public sealed class ColorDifferenceTests
{
    [Fact]
    public void Black_to_white_is_100()
    {
        Assert.Equal(100, ColorDifference.DeltaE2000(Rgb.Black, Rgb.White), 1);
    }

    [Fact]
    public void Same_colour_is_zero()
    {
        var c = Rgb.FromHex("#C0392B");
        Assert.Equal(0, ColorDifference.DeltaE2000(c, c), 6);
    }

    [Fact]
    public void Symmetric()
    {
        var a = Rgb.FromHex("#1F3A93");
        var b = Rgb.FromHex("#E8DCC4");
        Assert.Equal(ColorDifference.DeltaE2000(a, b), ColorDifference.DeltaE2000(b, a), 6);
    }

    /// <summary>أزواج Sharma المرجعية (Lab): ΔE2000 معروفة بالقيم.</summary>
    [Theory]
    [InlineData(50, 2.6772, -79.7751, 50, 0, -82.7485, 2.0425)]
    [InlineData(50, 3.1571, -77.2803, 50, 0, -82.7485, 2.8615)]
    [InlineData(50, 2.8361, -74.0200, 50, 0, -82.7485, 3.4412)]
    [InlineData(50, -1.3802, -84.2814, 50, 0, -82.7485, 1.0000)]
    [InlineData(50, 2.5, 0, 73, 25, -18, 27.1492)]
    [InlineData(60.2574, -34.0099, 36.2677, 60.4626, -34.1751, 39.4387, 1.2644)]
    public void Sharma_reference_pairs(double l1, double a1, double b1, double l2, double a2, double b2, double expected)
    {
        var delta = ColorDifference.DeltaE2000(l1, a1, b1, l2, a2, b2);
        Assert.Equal(expected, delta, 3);
    }

    [Fact]
    public void Lab_round_trip_is_close()
    {
        var original = Rgb.FromHex("#2E8B57");
        var (l, a, b) = Rgb.ToLab(original);
        var back = Rgb.FromLab(l, a, b);
        Assert.True(ColorDifference.DeltaE2000(original, back) < 0.5,
            $"round trip ΔE = {ColorDifference.DeltaE2000(original, back):0.000}");
    }
}
