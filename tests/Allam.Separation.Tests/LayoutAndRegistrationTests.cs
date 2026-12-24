using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Layout;
using Allam.Separation.Output;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

public class LayoutAndRegistrationTests
{
    private static PixelBuffer ThreeBlockDesign(double dpi = 300)
    {
        var buffer = new PixelBuffer(600, 500, dpi);
        for (int y = 100; y < 400; y++)
            for (int x = 100; x < 500; x++)
            {
                var color = x < 230 ? new Rgb(20, 20, 20)
                    : x < 360 ? new Rgb(230, 60, 120)
                    : new Rgb(30, 90, 200);
                buffer.SetRgb(x, y, color);
            }
        return buffer;
    }

    private static SeparationResult Separate(double dpi)
    {
        var options = new SeparationOptions { Dpi = dpi, TargetChannelCount = 5 };
        options.Garment.Color = new Rgb(18, 18, 28);
        return new SeparationEngine().Separate(ThreeBlockDesign(), options);
    }

    [Fact]
    public void Marks_sit_top_and_bottom_on_the_design_centre_line_outside_the_print_area()
    {
        var result = Separate(120);
        var layout = result.Layout;
        Assert.Equal(2, layout.Marks.Count);

        var top = layout.Marks.First(m => m.Kind == MarkKind.Top);
        var bottom = layout.Marks.First(m => m.Kind == MarkKind.Bottom);

        Assert.Equal(layout.CenterXmm, top.CenterXmm, 3);
        Assert.Equal(layout.CenterXmm, bottom.CenterXmm, 3);
        Assert.True(top.CenterYmm < layout.PrintYmm, "علامة فوق خرجت جوه مساحة الطباعة");
        Assert.True(bottom.CenterYmm > layout.PrintBottomMm, "علامة تحت خرجت جوه مساحة الطباعة");
    }

    [Fact]
    public void Every_layer_carries_identical_registration_marks()
    {
        var result = Separate(120);
        var pages = result.Channels.Select(c => FilmRenderer.Render(c, result.Layout, result.Options)).ToList();
        Assert.True(pages.Count >= 3);

        foreach (var mark in result.Layout.Marks)
        {
            var first = ExtractRegion(pages[0], mark, result.Layout);
            Assert.True(first.Any(b => b != 255), "العلامة مش مرسومة");
            for (int i = 1; i < pages.Count; i++)
            {
                var other = ExtractRegion(pages[i], mark, result.Layout);
                Assert.Equal(first.Length, other.Length);
                for (int k = 0; k < first.Length; k++)
                    Assert.Equal(first[k], other[k]);
            }
        }
    }

    [Fact]
    public void No_ink_lands_outside_the_print_area()
    {
        var result = Separate(120);
        var layout = result.Layout;

        foreach (var channel in result.Channels)
        {
            var page = FilmRenderer.Render(channel, layout, result.Options);
            int px0 = layout.PrintXPx, py0 = layout.PrintYPx;
            int px1 = px0 + layout.PrintWidthPx, py1 = py0 + layout.PrintHeightPx;

            for (int y = 0; y < page.Height; y += 2)
                for (int x = 0; x < page.Width; x += 2)
                {
                    if (page.GetRgb(x, y).R > 200) continue; // white film
                    bool inside = x >= px0 && x < px1 && y >= py0 && y < py1;
                    if (inside) continue;
                    if (IsInsideAMark(x, y, layout)) continue;
                    if (IsInsideLabel(x, y, layout, channel.Label)) continue;
                    Assert.Fail($"{channel.Name}: حبر بره مساحة الطباعة عند {x},{y}");
                }
        }
    }

    [Fact]
    public void Design_bigger_than_A4_is_split_into_film_tiles_that_cover_it()
    {
        var design = new PixelBuffer(3000, 2800, 300); // 254 x 237 mm
        for (int y = 0; y < 2800; y++)
            for (int x = 0; x < 3000; x++)
                design.SetRgb(x, y, new Rgb(20, 100, 200));

        var options = new SeparationOptions { Dpi = 120 };
        options.Film.Size = FilmSizeKind.A4;
        options.Garment.Color = new Rgb(18, 18, 28);
        var result = new SeparationEngine().Separate(design, options);
        var layout = result.Layout;

        Assert.True(layout.IsTiled, "التصميم الأكبر من A4 لازم يتقسّم");
        Assert.Equal(210, layout.PageWidthMm, 1);
        Assert.Equal(297, layout.PageHeightMm, 1);
        Assert.Contains(result.Warnings, w => w.Code == "FILM_TILED");

        // كل جزء من التصميم لازم يظهر في ورقة واحدة على الأقل، ومفيش فراغ.
        var tiles = layout.Tiles.OrderBy(t => t.Column).ToList();
        Assert.Equal(0, tiles[0].SourceXmm, 3);
        for (int i = 1; i < tiles.Count; i++)
            Assert.True(tiles[i].SourceXmm <= tiles[i - 1].SourceXmm + tiles[i - 1].SourceWidthMm,
                "فيه فراغ بين الأجزاء");
        var last = tiles[^1];
        Assert.Equal(layout.DesignWidthMm, last.SourceXmm + last.SourceWidthMm, 1);

        // صفحة PDF لكل قناة × جزء.
        var pdf = Allam.Separation.Output.PdfExporter.BuildFilmsPdf(result);
        using var document = UglyToad.PdfPig.PdfDocument.Open(pdf);
        Assert.Equal(result.Channels.Count(c => c.Visible) * layout.Tiles.Count, document.NumberOfPages);
    }

    [Fact]
    public void Default_film_is_one_A3_page()
    {
        var result = Separate(120);
        Assert.Equal(297, result.Layout.PageWidthMm, 1);
        Assert.Equal(420, result.Layout.PageHeightMm, 1);
        Assert.Equal(297, result.Layout.PrintWidthMm > 0 ? result.Layout.PageWidthMm : 0, 1);
    }

    [Fact]
    public void Design_bigger_than_the_film_warns_and_grows_the_page()
    {
        var design = new PixelBuffer(3000, 2800, 300); // 254 x 237 mm
        for (int y = 0; y < 2800; y++)
            for (int x = 0; x < 3000; x++)
                design.SetRgb(x, y, new Rgb(20, 100, 200));

        var options = new SeparationOptions { Dpi = 120 };
        options.Film.Size = FilmSizeKind.A4;
        options.Film.Tile = false;
        options.Garment.Color = Rgb.White;
        var result = new SeparationEngine().Separate(design, options);

        Assert.Contains(result.Warnings, w => w.Code == "FILM_TOO_SMALL");
        Assert.True(result.Layout.PageWidthMm >= 254, "الصفحة اتقصّت");
    }

    private static byte[] ExtractRegion(PixelBuffer page, RegistrationMark mark, FilmLayout layout)
    {
        double dpi = layout.Dpi;
        int cx = (int)Math.Round(mark.CenterXmm * dpi / 25.4);
        int cy = (int)Math.Round(mark.CenterYmm * dpi / 25.4);
        int r = (int)Math.Ceiling(6 * dpi / 25.4);
        var bytes = new List<byte>();
        for (int y = cy - r; y <= cy + r; y++)
            for (int x = cx - r; x <= cx + r; x++)
            {
                if (x < 0 || y < 0 || x >= page.Width || y >= page.Height) { bytes.Add(0); continue; }
                bytes.Add(page.GetRgb(x, y).R);
            }
        return bytes.ToArray();
    }

    private static bool IsInsideLabel(int x, int y, FilmLayout layout, string label)
    {
        double dpi = layout.Dpi;
        double margin = 2.0 * dpi / 25.4;
        double charWidth = 4 * (3.0 / 5.0) * dpi / 25.4;
        double height = 3.0 * dpi / 25.4;
        return x >= 0 && y >= 0 && x <= margin + label.Length * charWidth + 2 && y <= margin + height + 2;
    }

    private static bool IsInsideAMark(int x, int y, FilmLayout layout)
    {
        double dpi = layout.Dpi;
        int r = (int)Math.Ceiling(6 * dpi / 25.4);
        foreach (var mark in layout.Marks)
        {
            int cx = (int)Math.Round(mark.CenterXmm * dpi / 25.4);
            int cy = (int)Math.Round(mark.CenterYmm * dpi / 25.4);
            if (x >= cx - r && x <= cx + r && y >= cy - r && y <= cy + r) return true;
        }
        return false;
    }
}
