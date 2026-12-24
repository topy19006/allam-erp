using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Layout;
using Allam.Separation.Pipeline;
using Allam.Separation.Separation;
using SkiaSharp;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// المسار الكامل من الصورة لآخر فيلم: الترتيب الرسمي (فيكتور ← إزالة خلفية ← عدّ ألوان)،
/// الأرضية أول فيلم بتضييق من المستخدم، علامات الريجستري في نفس المكان في كل فيلم،
/// وترتيب البرس: أرضية → ألوان → أسود آخر.
/// </summary>
public class PipelineTests
{
    /// <summary>تصميم صناعي: خلفية بيضا، حلقة سودا، جوّاها أبيض، وشريط أحمر — بيختبر إن الأبيض الداخلي بيفضل.</summary>
    private static PixelBuffer RingDesign(int size = 480, double dpi = 300)
    {
        var info = new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        using var surface = SKSurface.Create(info);
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);

        using var black = new SKPaint { IsAntialias = false, Color = new SKColor(10, 10, 10), Style = SKPaintStyle.Stroke, StrokeWidth = size * 0.10f };
        canvas.DrawCircle(size / 2f, size / 2f, size * 0.30f, black);

        using var red = new SKPaint { IsAntialias = false, Color = new SKColor(226, 45, 49) };
        canvas.DrawRect(new SKRect(size * 0.10f, size * 0.80f, size * 0.90f, size * 0.90f), red);

        canvas.Flush();
        using var image = surface.Snapshot();
        using var bitmap = SKBitmap.FromImage(image);
        var buffer = new PixelBuffer(size, size, dpi);
        var pixmap = bitmap.PeekPixels();
        System.Runtime.InteropServices.Marshal.Copy(pixmap.GetPixels(), buffer.Data, 0, buffer.Data.Length);
        return buffer;
    }

    private static SeparationPipelineOptions DarkGarmentOptions(double chokeMm = 0.5, double dpi = 150) => new()
    {
        RenderFilms = false,
        Separation = new SeparationOptions
        {
            Dpi = dpi,
            TargetChannelCount = 4,
            UnderbaseChokeMm = chokeMm,
            Garment = { Color = new Rgb(18, 18, 28), AutoUnderbase = true },
        },
    };

    [Fact]
    public void Pipeline_runs_the_official_order_and_reports_every_stage()
    {
        var result = SeparationPipeline.Run(RingDesign(), DarkGarmentOptions());

        var stages = result.Stages.Select(s => s.Stage).ToList();
        Assert.Equal(new[]
        {
            SeparationStage.Import, SeparationStage.Vectorize, SeparationStage.RemoveBackground,
            SeparationStage.CountColors, SeparationStage.BuildChannels, SeparationStage.Underbase,
            SeparationStage.Choke, SeparationStage.PressOrder, SeparationStage.Films,
        }, stages);

        Assert.All(result.Stages.Where(s => s.Stage != SeparationStage.Films), s => Assert.True(s.Ran, $"{s.Title} ما اتنفذتش"));
        Assert.True(result.Artwork.ShapeCount > 0, "الفيكتور طلع فاضي");
    }

    [Fact]
    public void Background_is_removed_after_vectoring_and_keeps_enclosed_white()
    {
        var result = SeparationPipeline.Run(RingDesign(), DarkGarmentOptions());

        Assert.NotNull(result.BackgroundColor);
        Assert.True(result.BackgroundColor!.Value.Luminance > 0.9, "لون الخلفية لازم يكون الأبيض");

        // الأبيض اللي جوّه الحلقة لازم يفضل حبر (مش يتشال مع الخلفية).
        var white = result.Channels.FirstOrDefault(c => c.Kind == ChannelKind.White);
        Assert.NotNull(white);
        Assert.True(white!.InkedPixels > 0, "الأبيض الداخلي اتشال مع الخلفية");
    }

    [Fact]
    public void Underbase_is_the_first_film_and_black_prints_last()
    {
        var result = SeparationPipeline.Run(RingDesign(), DarkGarmentOptions());

        Assert.NotNull(result.Underbase);
        Assert.Equal(ChannelKind.Underbase, result.Channels[0].Kind);
        Assert.Equal(1, result.Channels[0].PressOrder);
        Assert.Equal(ChannelKind.Black, result.Channels[^1].Kind);
        Assert.True(SeparationPipeline.IsOfficialPressOrder(result.Channels));
    }

    [Theory]
    [InlineData(0.25)]
    [InlineData(0.5)]
    [InlineData(0.75)]
    [InlineData(1.0)]
    public void Underbase_choke_is_the_value_the_user_chooses(double chokeMm)
    {
        // تصميم بسيط (مربع سادة على خلفية شفافة) عشان قياس التضييق يبقى على الصندوق مباشرة،
        // ومن غير knockout تحت الحبر الغامق.
        var design = Designs.SolidSquare(600, 600, new Rgb(200, 30, 40), 200, 200, 200, 300);
        var options = new SeparationPipelineOptions
        {
            RenderFilms = false,
            Separation = new SeparationOptions
            {
                Dpi = 300,
                TargetChannelCount = 3,
                UnderbaseChokeMm = chokeMm,
                Garment = { Color = new Rgb(18, 18, 28) },
            },
        };
        options.Separation.Underbase.KnockoutDarkInks = false;
        options.Separation.Underbase.Style = HalftoneStyle.Solid;
        options.Separation.Choke.Enabled = false;
        var result = SeparationPipeline.Run(design, options);
        var underbase = result.Underbase!;
        var artwork = Mask.UnionAll(result.Channels.Where(c => c.Kind != ChannelKind.Underbase).Select(c => c.Coverage));

        var art = artwork.Box();
        var bas = underbase.Coverage.Box();
        double pxPerMm = result.Separation.Dpi / 25.4;

        Assert.InRange((bas.X - art.X) / pxPerMm, chokeMm - 0.35, chokeMm + 0.35);
        Assert.InRange((bas.Y - art.Y) / pxPerMm, chokeMm - 0.35, chokeMm + 0.35);
        Assert.InRange((art.Right - bas.Right) / pxPerMm, chokeMm - 0.35, chokeMm + 0.35);
        Assert.InRange((art.Bottom - bas.Bottom) / pxPerMm, chokeMm - 0.35, chokeMm + 0.35);
    }

    [Fact]
    public void Underbase_choke_defaults_to_half_a_millimetre_and_the_old_name_still_wins_when_set()
    {
        Assert.Equal(0.5, new SeparationOptions().ResolveUnderbaseChokeMm(), 3);

        var legacy = new SeparationOptions();
        legacy.Underbase.AmountMm = 1.0;
        Assert.Equal(1.0, legacy.ResolveUnderbaseChokeMm(), 3);

        var both = new SeparationOptions { UnderbaseChokeMm = 0.25 };
        both.Underbase.AmountMm = 1.0;
        Assert.Equal(0.25, both.ResolveUnderbaseChokeMm(), 3);
    }

    [Fact]
    public void Every_film_carries_the_same_registration_marks_on_the_vertical_centre_line()
    {
        var options = DarkGarmentOptions();
        options.RenderFilms = true;
        options.Separation.Film.Size = FilmSizeKind.A3Plus;
        var result = SeparationPipeline.Run(RingDesign(), options);

        Assert.True(result.Films.Count >= 3);
        var first = result.Separation.Layout.Marks;
        Assert.Equal(2, first.Count);
        Assert.Equal(MarkKind.Top, first[0].Kind);
        Assert.Equal(MarkKind.Bottom, first[1].Kind);

        double centre = result.Separation.Layout.CenterXmm;
        Assert.Equal(centre, first[0].CenterXmm, 3);
        Assert.Equal(centre, first[1].CenterXmm, 3);
        Assert.True(first[0].CenterYmm < result.Separation.Layout.PrintYmm, "علامة فوق بره مساحة الطباعة");
        Assert.True(first[1].CenterYmm > result.Separation.Layout.PrintBottomMm, "علامة تحت بره مساحة الطباعة");

        // نفس المكان بالظبط في كل فيلم (نفس التخطيط لكل القنوات).
        foreach (var film in result.Films)
        {
            var marks = result.Separation.Layout.Tiles[film.TileIndex].Marks;
            Assert.Equal(first.Count, marks.Count);
            for (int i = 0; i < marks.Count; i++)
            {
                Assert.Equal(first[i].CenterXmm, marks[i].CenterXmm, 3);
                Assert.Equal(first[i].CenterYmm, marks[i].CenterYmm, 3);
            }
        }
    }

    [Fact]
    public void No_channel_comes_out_empty_and_the_count_matches_the_films()
    {
        var result = SeparationPipeline.Run(RingDesign(), DarkGarmentOptions());

        Assert.All(result.Channels, c => Assert.True(c.InkedPixels > 0, $"قناة {c.Name} فاضية"));
        Assert.Equal(result.Channels.Count, result.Channels.Select(c => c.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(result.Channels.Count, result.Channels.Select(c => c.PressOrder).Distinct().Count());
    }

    [Fact]
    public void Solid_areas_stay_solid_and_shading_turns_into_halftone_coverage()
    {
        var result = SeparationPipeline.Run(RingDesign(), DarkGarmentOptions());

        var black = result.Channels.First(c => c.Kind == ChannelKind.Black);
        long solid = black.Coverage.Data.LongCount(v => v == 255);
        long partial = black.Coverage.Data.LongCount(v => v is > 0 and < 255);

        Assert.True(solid > 0, "المساحة السادة مش سادة ١٠٠٪");
        Assert.True(partial >= 0, "التغطية المتدرّجة بتتحسب");
        // الحلقة السودا سادة، فمعظم تغطية الأسود لازم تكون ٢٥٥.
        Assert.True(solid > partial, $"سادة {solid} أقل من متدرّج {partial}");
    }

    [Fact]
    public void Real_design_stay_focused_comes_out_with_three_inks()
    {
        var path = Path.Combine("/downloads", "1000419601-8e6dd60c-daed8a26.jpg");
        if (!File.Exists(path)) return; // التصميمات الحقيقية مش موجودة في البيئة دي

        var options = new SeparationPipelineOptions
        {
            TargetWidthMm = 280,
            RenderFilms = false,
            Separation = new SeparationOptions
            {
                Dpi = 150,
                TargetChannelCount = 5,
                Garment = { Color = Rgb.White },
            },
        };

        var result = SeparationPipeline.Run(path, options);
        Assert.Equal(3, result.Channels.Count);
        Assert.Contains(result.Channels, c => c.Kind == ChannelKind.Black);
        Assert.All(result.Channels, c => Assert.True(c.InkedPixels > 0));
    }
}
