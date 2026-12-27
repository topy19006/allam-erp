using Allam.Separation.Output;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// قياس الفيلم: الفرق بين المفروض والفعلي، والمسموح ±٠٫١ مم.
/// القياس المعتبر هو اللي بيتقرا من الملف المكتوب (MeasureFile)؛ القياس من الذاكرة
/// مش دليل — الاختبار الأول بيثبت كده.
/// </summary>
public class FilmMeasureTests
{
    private static FilmLayout Layout(double printedWidth, double printedHeight) => new(
        FilmSize.A4, 210, 297, 2480, 3508, 100, 100, 10, 10, 5,
        printedWidth, printedHeight, printedWidth, printedHeight,
        true, false, false, printedWidth, 100, null);

    private static string WriteFilm(string dir, int width, int height, double dpi)
    {
        var path = Path.Combine(dir, $"film-{width}-{dpi:0}-{Guid.NewGuid():N}.png");
        var row = new byte[width];
        Array.Fill(row, (byte)255);
        PngGrayWriter.Write(path, width, height, dpi, Enumerable.Repeat(row, height));
        return path;
    }

    [Fact]
    public void MemoryMeasurementIsNotProof()
    {
        var layout = Layout(240, 426.5);
        // أرقام مضبوطة بالظبط من الذاكرة — ومع ذلك مش «مقيس»: مفيش ملف اتقرا.
        var measurement = FilmMeasure.Measure("أسود", layout, 300, 2835, 5037, 2480, 3508, 2835, 5037);
        Assert.False(measurement.Measured);
        Assert.False(measurement.WithinTolerance);
    }

    [Fact]
    public void ExactFileSizeIsWithinTolerance()
    {
        var dir = Directory.CreateTempSubdirectory("allam-fm-exact");
        try
        {
            var layout = Layout(240, 426.5);
            // ٢٤٠ مم على ٣٠٠ DPI = ٢٨٣٤٫٦ بكسل → ٢٨٣٥ بكسل مكتوبة في الملف بـ٣٠٠ DPI.
            var path = WriteFilm(dir.FullName, 2835, 5037, 300);
            var measurement = FilmMeasure.MeasureFile("أسود", layout, path,
                SeparationPipeline.FilmOutputFormat.Png, 2835, 5037, 2835, 5037, 2835, 5037);

            Assert.True(measurement.Measured);
            Assert.True(measurement.WithinTolerance, $"فرق {measurement.MaxErrorMm:0.000} مم");
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public void HalfMillimetreErrorIsFlagged()
    {
        var dir = Directory.CreateTempSubdirectory("allam-fm-bad");
        try
        {
            var layout = Layout(240, 426.5);
            // نفس الـDPI بس ٢٨٤٠ بكسل → ٢٤٠٫٤ مم، يعني فرق أكبر من ٠٫١ مم.
            var path = WriteFilm(dir.FullName, 2840, 5037, 300);
            var measurement = FilmMeasure.MeasureFile("أسود", layout, path,
                SeparationPipeline.FilmOutputFormat.Png, 2840, 5037, 2840, 5037, 2840, 5037);

            Assert.True(measurement.Measured);
            Assert.False(measurement.WithinTolerance);
            Assert.True(measurement.MaxErrorMm > 0.1);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public void ReportCountsOutOfToleranceFilms()
    {
        var dir = Directory.CreateTempSubdirectory("allam-fm-report");
        try
        {
            var layout = Layout(240, 426.5);
            var goodPath = WriteFilm(dir.FullName, 2835, 5037, 300);
            var badPath = WriteFilm(dir.FullName, 2840, 5037, 300);
            var good = FilmMeasure.MeasureFile("أسود", layout, goodPath,
                SeparationPipeline.FilmOutputFormat.Png, 2835, 5037, 2835, 5037, 2835, 5037);
            var bad = FilmMeasure.MeasureFile("أحمر", layout, badPath,
                SeparationPipeline.FilmOutputFormat.Png, 2840, 5037, 2840, 5037, 2840, 5037);

            var report = new FilmMeasure.MeasureReport(new[] { good, bad }, 300);
            Assert.Equal(1, report.OutOfTolerance);
            Assert.False(report.AllWithinTolerance);
            Assert.Contains("خارج المسموح", report.Summary);
            Assert.True(report.ToLines().Count >= 4);
        }
        finally
        {
            dir.Delete(true);
        }
    }
}
