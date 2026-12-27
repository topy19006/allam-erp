using Allam.Separation.Output;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>قياس الفيلم: الفرق بين المفروض والفعلي، والمسموح ±٠٫١ مم.</summary>
public class FilmMeasureTests
{
    private static FilmLayout Layout(double printedWidth, double printedHeight) => new(
        FilmSize.A4, 210, 297, 2480, 3508, 100, 100, 10, 10, 5,
        printedWidth, printedHeight, printedWidth, printedHeight,
        true, false, false, printedWidth, 100, null);

    [Fact]
    public void ExactSizeIsWithinTolerance()
    {
        var layout = Layout(240, 426.5);
        // ٣٠٠ DPI: ١٠٠٠ بكسل = ٨٤٫٦٧ مم... بنقيس على ٢٤٠ مم = ٢٨٣٤ بكسل
        var measurement = FilmMeasure.Measure("أسود", layout, 300, 2835, 5037, 2480, 3508, 2835, 5037);
        Assert.True(measurement.WithinTolerance, $"فرق {measurement.MaxErrorMm:0.000} مم");
        Assert.True(Math.Abs(measurement.WidthErrorMm) < 0.1);
    }

    [Fact]
    public void HalfMillimetreErrorIsFlagged()
    {
        var layout = Layout(240, 426.5);
        // ٢٤٠ مم على ٣٠٠ DPI = ٢٨٣٤٫٦ بكسل — لو الفيلم طلع ٢٨٤٠ بكسل الفرق أكبر من ٠٫١ مم
        var measurement = FilmMeasure.Measure("أسود", layout, 300, 2840, 5037, 2480, 3508, 2840, 5037);
        Assert.False(measurement.WithinTolerance);
        Assert.True(measurement.MaxErrorMm > 0.1);
    }

    [Fact]
    public void ReportCountsOutOfToleranceFilms()
    {
        var layout = Layout(240, 426.5);
        var good = FilmMeasure.Measure("أسود", layout, 300, 2835, 5037, 2480, 3508, 2835, 5037);
        var bad = FilmMeasure.Measure("أحمر", layout, 300, 2840, 5037, 2480, 3508, 2840, 5037);
        var report = new FilmMeasure.MeasureReport(new[] { good, bad }, 300);
        Assert.Equal(1, report.OutOfTolerance);
        Assert.False(report.AllWithinTolerance);
        Assert.Contains("خارج المسموح", report.Summary);
        Assert.True(report.ToLines().Count >= 4);
    }
}
