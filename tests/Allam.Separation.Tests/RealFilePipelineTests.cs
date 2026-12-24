using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Import;
using Allam.Separation.Output;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

public class RealFilePipelineTests
{
    private static SeparationOptions DarkGarmentOptions(double dpi = 150) => new()
    {
        Dpi = dpi,
        TargetChannelCount = 7,
        Garment = { Color = new Rgb(18, 18, 28) },
        Underbase = { Enabled = true, AmountMm = 1.0 },
    };

    [Fact]
    public void Png_file_loads_with_its_own_dpi_and_separates()
    {
        var path = Designs.WritePngFixture();
        var image = RasterImporter.Load(path);
        Assert.Equal(300, image.Dpi, 0);
        Assert.Equal(1200, image.Width);

        var result = new SeparationEngine().Separate(image, DarkGarmentOptions());
        Assert.True(result.Channels.Count >= 4, $"طلع {result.Channels.Count} قناة بس");
        Assert.NotNull(result.Underbase);
        Assert.DoesNotContain(result.Warnings, w => w.Severity == WarningSeverity.Error);
        Assert.True(result.Ink.TotalInkGrams > 0);
    }

    [Fact]
    public void Jpg_file_loads_and_separates()
    {
        var path = Designs.WriteJpgFixture();
        var image = RasterImporter.Load(path);
        Assert.Equal(900, image.Width);

        var result = new SeparationEngine().Separate(image, DarkGarmentOptions());
        Assert.True(result.Channels.Count >= 3);
    }

    [Fact]
    public void Svg_file_is_rendered_at_the_requested_dpi()
    {
        var path = Designs.WriteSvgFixture();
        var image = SvgImporter.Load(path, 300);
        Assert.InRange(image.Width, 2300, 2400); // 200 mm at 300 dpi

        var result = new SeparationEngine().Separate(image, DarkGarmentOptions());
        Assert.True(result.Channels.Count >= 3);
    }

    [Fact]
    public void Vector_pdf_is_rasterised_from_its_paths()
    {
        var path = PdfFixtures.WriteVectorPdf();
        var image = PdfImporter.Load(path, 300);

        double widthPt = 595.28, heightPt = 419.53;
        Assert.InRange(image.Width, (int)(widthPt / 72.0 * 300) - 2, (int)(widthPt / 72.0 * 300) + 2);

        Rgb Sample(double xPt, double yPt)
        {
            int px = (int)Math.Round(xPt / widthPt * image.Width);
            int py = (int)Math.Round((heightPt - yPt) / heightPt * image.Height);
            return image.GetRgb(px, py);
        }

        Assert.True(Sample(150, 100).R > 200 && Sample(150, 100).G < 60, "المستطيل الأحمر مش أحمر");
        Assert.True(Sample(400, 100).B > 200 && Sample(400, 100).R < 60, "المستطيل الأزرق مش أزرق");
        Assert.True(Sample(300, 290).R < 60 && Sample(300, 290).G < 60, "المستطيل الأسود مش أسود");
        Assert.True(Sample(280, 200).R > 200, "الخلفية لازم تفضل بيضا");

        var result = new SeparationEngine().Separate(image, DarkGarmentOptions());
        Assert.True(result.Channels.Count >= 3);
    }

    [Fact]
    public void Press_order_is_underbase_then_colours_then_black_last()
    {
        var image = RasterImporter.Load(Designs.WritePngFixture());
        var result = new SeparationEngine().Separate(image, DarkGarmentOptions());

        Assert.Equal(ChannelKind.Underbase, result.Channels[0].Kind);
        Assert.Equal(ChannelKind.Black, result.Channels[^1].Kind);

        var colours = result.Channels.Where(c => c.Kind == ChannelKind.Color).ToList();
        Assert.True(colours.Count >= 2);
        for (int i = 1; i < colours.Count; i++)
            Assert.True(colours[i - 1].InkColor.Luminance <= colours[i].InkColor.Luminance + 1e-6,
                "الترتيب لازم يكون من الغامق للفاتح");
        Assert.Contains(result.Warnings, w => w.Code == "BLACK_LAST");
    }

    [Fact]
    public void Black_early_puts_the_black_right_after_the_underbase()
    {
        var image = RasterImporter.Load(Designs.WritePngFixture());
        var options = DarkGarmentOptions();
        options.BlackEarly = true;

        var result = new SeparationEngine().Separate(image, options);
        Assert.Equal(ChannelKind.Underbase, result.Channels[0].Kind);
        Assert.Equal(ChannelKind.Black, result.Channels[1].Kind);
        Assert.Contains(result.Warnings, w => w.Code == "BLACK_EARLY");
    }

    [Fact]
    public void Full_artifact_bundle_is_written_for_a_real_design()
    {
        var image = RasterImporter.Load(Designs.WritePngFixture());
        var options = DarkGarmentOptions(100);
        options.GenerateBlack = true;
        var result = new SeparationEngine().Separate(image, options);

        var outDir = Path.Combine(Designs.FixtureDir, "out");
        Directory.CreateDirectory(outDir);
        foreach (var channel in result.Channels)
        {
            var page = FilmRenderer.Render(channel, result.Layout, result.Options);
            PngExporter.Save(page, Path.Combine(outDir, $"film-{channel.PressOrder:00}-{Sanitize(channel.Name)}.png"));
        }
        PdfExporter.Save(PdfExporter.BuildFilmsPdf(result), Path.Combine(outDir, "films.pdf"));
        File.WriteAllBytes(Path.Combine(outDir, "layers.pdf"), LayeredPdfWriter.Build(result));
        PngExporter.Save(PreviewRenderer.Composite(result), Path.Combine(outDir, "preview.png"));
        var lines = new List<string>();
        lines.Add($"channels={result.Channels.Count} ink={result.Ink.TotalInkGrams}g page={result.Layout.PageWidthMm}x{result.Layout.PageHeightMm}mm");
        foreach (var ch in result.Channels)
            lines.Add($"{ch.PressOrder:00} {ch.Name} {ch.InkColor.ToHex()} angle={ch.AngleDegrees} lpi={ch.Lpi} style={ch.Style} px={ch.InkedPixels}");
        lines.AddRange(result.Warnings.Select(w => w.ToString()));
        File.WriteAllText(Path.Combine(outDir, "report.txt"), string.Join(Environment.NewLine, lines));

        Assert.True(File.Exists(Path.Combine(outDir, "films.pdf")));
        Assert.True(new FileInfo(Path.Combine(outDir, "films.pdf")).Length > 1000);
    }

    private static string Sanitize(string name) =>
        string.Concat(name.Select(c => char.IsLetterOrDigit(c) ? c : '-'));
}
