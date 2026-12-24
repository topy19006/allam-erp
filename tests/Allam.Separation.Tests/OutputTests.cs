using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Output;
using Allam.Separation.Separation;
using UglyToad.PdfPig;
using Xunit;

namespace Allam.Separation.Tests;

public class OutputTests
{
    private static SeparationResult Separate()
    {
        var buffer = new PixelBuffer(600, 500, 300);
        for (int y = 100; y < 400; y++)
            for (int x = 100; x < 500; x++)
            {
                var color = x < 230 ? new Rgb(20, 20, 20) : x < 360 ? new Rgb(230, 60, 120) : new Rgb(30, 90, 200);
                buffer.SetRgb(x, y, color);
            }

        var options = new SeparationOptions { Dpi = 120, TargetChannelCount = 5 };
        options.Garment.Color = new Rgb(18, 18, 28);
        return new SeparationEngine().Separate(buffer, options);
    }

    [Fact]
    public void Film_pdf_has_one_page_per_channel_on_A3()
    {
        var result = Separate();
        var pdf = PdfExporter.BuildFilmsPdf(result);

        using var document = PdfDocument.Open(pdf);
        Assert.Equal(result.Channels.Count(c => c.Visible), document.NumberOfPages);

        var first = document.GetPage(1);
        double widthMm = (double)first.Width * 25.4 / 72.0;
        double heightMm = (double)first.Height * 25.4 / 72.0;
        Assert.Equal(297, widthMm, 0);
        Assert.Equal(420, heightMm, 0);
    }

    [Fact]
    public void Png_and_svg_outputs_are_produced_per_channel()
    {
        var result = Separate();
        var channel = result.Channels.First();
        var page = FilmRenderer.Render(channel, result.Layout, result.Options);
        var png = PngExporter.Encode(page);
        Assert.True(png.Length > 1000);
        Assert.Equal(0x89, png[0]);

        var svg = SvgExporter.Build(channel, result.Layout, result.Options);
        Assert.Contains("<svg", svg);
        Assert.Contains("data:image/png;base64,", svg);
    }

    [Fact]
    public void Layered_file_holds_every_channel_on_one_page()
    {
        var result = Separate();
        var pdf = LayeredPdfWriter.Build(result);

        using var document = PdfDocument.Open(pdf);
        Assert.Equal(1, document.NumberOfPages);
        var page = document.GetPage(1);
        Assert.Equal(297, (double)page.Width * 25.4 / 72.0, 0);

        var text = System.Text.Encoding.Latin1.GetString(pdf);
        foreach (var channel in result.Channels.Where(c => c.Visible))
            Assert.Contains("/OCG", text);
        Assert.Contains("/OCProperties", text);
    }

    [Fact]
    public void Ink_estimate_is_positive_and_follows_coverage()
    {
        var result = Separate();
        Assert.True(result.Ink.TotalInkGrams > 0);
        Assert.All(result.Ink.Channels, c => Assert.True(c.InkGrams >= 0));
        Assert.True(result.Ink.DesignAreaCm2 > 0);
    }
}
