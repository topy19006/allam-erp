using Allam.Separation.Analysis;
using Allam.Separation.Colors;
using Allam.Separation.Import;
using Xunit;

namespace Allam.Separation.Tests;

public class PaletteDiagnosticsTests
{
    [Fact]
    public void Quantizer_keeps_the_design_colours_apart()
    {
        var image = RasterImporter.Load(Designs.WritePngFixture());
        var buckets = MedianCut.Quantize(image, 7);
        var quantized = ColorQuantizer.Quantize(image, 7);

        var lines = new List<string> { "median cut:" };
        lines.AddRange(buckets.Select(b => $"  {b.Color.ToHex()} {b.Name} px={b.PixelCount}"));
        lines.Add("quantized palette:");
        lines.AddRange(quantized.Palette.Select((c, i) => $"  {c.ToHex()} {ColorMath.NameOf(c)} px={quantized.Counts[i]}"));
        File.WriteAllLines(Path.Combine(Designs.FixtureDir, "palette.txt"), lines);

        var expected = new[]
        {
            new Rgb(0, 0, 0), new Rgb(240, 210, 120), new Rgb(250, 200, 30), new Rgb(230, 60, 120), new Rgb(30, 90, 200),
        };
        foreach (var ink in expected)
            Assert.True(quantized.Palette.Any(c => ColorMath.DeltaE(c, ink) < 4),
                $"اللون {ink.ToHex()} مش موجود في البالِت: {string.Join(", ", quantized.Palette.Select(c => c.ToHex()))}");
    }
}
