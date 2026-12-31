using Allam.Separation.Core;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>أقرب Pantone بـΔE: ألوان معروفة بتطلع بالرقم الصح، والباقي بيتحسب.</summary>
public class PantoneMatcherTests
{
    [Fact]
    public void LibraryIsLoaded()
    {
        Assert.True(PantoneLibrary.Count > 1500, $"مكتبة Pantone صغيرة: {PantoneLibrary.Count}");
    }

    [Theory]
    [InlineData("#C8102E", "186 C")]
    [InlineData("#0033A0", "286 C")]
    [InlineData("#009639", "355 C")]
    public void KnownColoursMatchTheirPantone(string hex, string expected)
    {
        var nearest = PantoneMatcher.Nearest(Rgb.FromHex(hex));
        Assert.NotNull(nearest);
        Assert.Equal(expected, nearest!.Value.Entry.Name);
        Assert.True(nearest.Value.DeltaE < 1.5, $"ΔE {nearest.Value.DeltaE:0.00} للون {hex}");
    }

    [Fact]
    public void UncoveredColoursAreListed()
    {
        var channels = new List<SeparationChannel>
        {
            new() { Name = "أحمر", InkColor = Rgb.FromHex("#C8102E"), Coverage = new Mask(2, 2), IsFlat = true },
            new() { Name = "غريب", InkColor = new Rgb(3, 4, 5), Coverage = new Mask(2, 2), IsFlat = true },
        };
        // الحد ٠٫٥ مش ١٫٠: بعد ما اتضاف Process Black C، الأسود الغامق جدًا (#030405)
        // بقى مطابق للأساسي بفرق أقل من ١، فالحالة «بدون مطابق» بقت بحد أضيق.
        var report = PantoneMatcher.Build(channels, threshold: 0.5);
        Assert.Equal(2, report.Matches.Count);
        Assert.Contains(report.Uncovered, m => m.InkName == "غريب");
        Assert.DoesNotContain(report.Uncovered, m => m.InkName == "أحمر");
    }

    [Fact]
    public void SummaryCountsCoveredAndUncovered()
    {
        var channels = new List<SeparationChannel>
        {
            new() { Name = "أحمر", InkColor = Rgb.FromHex("#C8102E"), Coverage = new Mask(2, 2), IsFlat = true },
        };
        var report = PantoneMatcher.Build(channels);
        Assert.Contains("1/1", report.Summary);
        Assert.Contains("186 C", report.Summary);
    }
}
