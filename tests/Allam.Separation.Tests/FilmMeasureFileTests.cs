using Allam.Separation.Output;
using Xunit;
using Allam.Separation.Separation;

namespace Allam.Separation.Tests;

/// <summary>
/// القياس لازم يقرا الملف المكتوب فعلًا. الاختبارات دي بتكتب فيلم غلط بالقصد
/// (DPI ٩٦ بدل ٣٠٠، PNG من غير pHYs، PDF بمقاس صفحة غلط) وبتتأكد إن القياس بيفشل —
/// لو عدّت يبقى الفحص مش بيثبت حاجة.
/// </summary>
public class FilmMeasureFileTests
{
    private static FilmLayout LayoutFor(int platePx, double dpi, double printWidthMm)
    {
        var options = new SeparationOptions { Dpi = dpi, PrintWidthMm = printWidthMm };
        return FilmLayout.Compute(options, platePx, platePx);
    }

    private static byte[] Rows(int width, int height)
    {
        var row = new byte[width];
        Array.Fill(row, (byte)255);
        var rows = new List<byte[]>(height);
        for (var y = 0; y < height; y++) rows.Add(row);
        return rows.SelectMany(r => r).ToArray();
    }

    private static string WritePng(string dir, int width, int height, double dpi)
    {
        var path = Path.Combine(dir, $"film-{dpi:0}-{Guid.NewGuid():N}.png");
        var row = new byte[width];
        Array.Fill(row, (byte)255);
        var rows = new List<byte[]>(height);
        for (var y = 0; y < height; y++) rows.Add(row);
        PngGrayWriter.Write(path, width, height, dpi, rows);
        return path;
    }

    [Fact]
    public void Png_written_at_96_dpi_is_out_of_tolerance()
    {
        var dir = Directory.CreateTempSubdirectory("allam-measure-test");
        try
        {
            // الشبلونة ١٢٠٠ بكسل على ٣٠٠ DPI = ١٠١٫٦ مم. الملف اللي بيتقاس اتكتب بـ٩٦ DPI،
            // فمقاسه الحقيقي ٣١٧٫٥ مم — يعني القياس لازم يرفضه.
            var layout = LayoutFor(1200, 300, 101.6);
            var path = WritePng(dir.FullName, 1200, 1200, 96);

            var measurement = FilmMeasure.MeasureFile("أسود", layout, path,
                SeparationPipeline.FilmOutputFormat.Png, 1200, 1200, 1200, 1200, 1200, 1200);

            Assert.True(measurement.Measured);
            Assert.Equal(96, measurement.Dpi, 1);
            Assert.False(measurement.WithinTolerance);
            Assert.True(measurement.MaxErrorMm > 100);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public void Png_written_at_the_right_dpi_passes()
    {
        var dir = Directory.CreateTempSubdirectory("allam-measure-ok");
        try
        {
            var layout = LayoutFor(1200, 300, 101.6);
            var path = WritePng(dir.FullName, 1200, 1200, 300);

            var measurement = FilmMeasure.MeasureFile("أسود", layout, path,
                SeparationPipeline.FilmOutputFormat.Png, 1200, 1200, 1200, 1200, 1200, 1200);

            Assert.True(measurement.Measured);
            Assert.True(measurement.WithinTolerance);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public void Png_without_phys_is_not_measured()
    {
        var dir = Directory.CreateTempSubdirectory("allam-measure-nophys");
        try
        {
            var layout = LayoutFor(600, 300, 50.8);
            var path = WritePng(dir.FullName, 600, 600, 300);

            // بنشيل الـpHYs من الملف: مفيش DPI مكتوب، فالقياس مش ممكن.
            var bytes = File.ReadAllBytes(path);
            var stripped = new List<byte>(bytes.Take(8));
            var offset = 8;
            while (offset + 8 <= bytes.Length)
            {
                var length = (bytes[offset] << 24) | (bytes[offset + 1] << 16) | (bytes[offset + 2] << 8) | bytes[offset + 3];
                var type = System.Text.Encoding.ASCII.GetString(bytes, offset + 4, 4);
                if (type != "pHYs")
                    stripped.AddRange(bytes.Skip(offset).Take(length + 12));
                offset += length + 12;
                if (type == "IEND") break;
            }

            File.WriteAllBytes(path, stripped.ToArray());
            var measurement = FilmMeasure.MeasureFile("أسود", layout, path,
                SeparationPipeline.FilmOutputFormat.Png, 600, 600, 600, 600, 600, 600);

            Assert.False(measurement.Measured);
            Assert.False(measurement.WithinTolerance);
            Assert.Contains("pHYs", measurement.Source);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public void Pdf_with_wrong_page_size_is_out_of_tolerance()
    {
        var dir = Directory.CreateTempSubdirectory("allam-measure-pdf");
        try
        {
            var layout = LayoutFor(1200, 300, 101.6);
            var path = Path.Combine(dir.FullName, "film.pdf");
            var row = new byte[100];
            Array.Fill(row, (byte)255);
            using (var pdf = new FilmPdfWriter(path))
            {
                // بنكتب الصفحة بوحدة غلط: ١٠٠ مم بدل مقاس الورقة المطلوب.
                pdf.AddPage(100, 100, 100, 100, Enumerable.Repeat(row, 100));
            }

            var measurement = FilmMeasure.MeasureFile("أسود", layout, path,
                SeparationPipeline.FilmOutputFormat.Pdf, 1200, 1200, 1200, 1200, 1200, 1200);

            Assert.True(measurement.Measured);
            Assert.False(measurement.WithinTolerance);
            Assert.Contains("MediaBox", measurement.Source);
        }
        finally
        {
            dir.Delete(true);
        }
    }
}
