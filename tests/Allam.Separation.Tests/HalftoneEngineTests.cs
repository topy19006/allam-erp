using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Halftone;
using Allam.Separation.Layout;
using Allam.Separation.Output;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// محرك الهافتون: دقة الدرجات لكل شكل نقطة، تعويض انتشار الحبر، قوة النقطة، أقل/أكبر نقطة،
/// الشبلونة وعدد الخطوط، والزوايا — وكلها مربوطة بالفيلم والمعاينة.
/// </summary>
public sealed class HalftoneEngineTests
{
    private static double InkShare(HalftoneScreen screen, byte coverage, int size = 240)
    {
        int inked = 0;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                if (screen.IsInk(x, y, coverage)) inked++;
        return (double)inked / (size * size);
    }

    [Theory]
    [InlineData(DotShape.Round)]
    [InlineData(DotShape.Ellipse)]
    [InlineData(DotShape.Square)]
    [InlineData(DotShape.Diamond)]
    [InlineData(DotShape.Line)]
    public void Every_dot_shape_prints_the_requested_tone(DotShape shape)
    {
        var screen = new HalftoneScreen(1200, 45, 45, shape);
        // الخطوط: عرض الخط لازم يبقى متصل، فبيتحسب هندسيًا وده بيخلي الدرجة تتقيس بخطوات
        // بعرض بكسل واحد داخل الخلية (٢٦٫٧ بكسل عند ٤٥ LPI) — تسامح أوسع شوية.
        double tolerance = shape == DotShape.Line ? 2.5 : 1.0;
        foreach (int percent in new[] { 10, 25, 50, 75, 90 })
        {
            byte coverage = (byte)Math.Round(percent / 100.0 * 255);
            double measured = InkShare(screen, coverage) * 100.0;
            Assert.InRange(measured, percent - tolerance, percent + tolerance);
        }
    }

    [Fact]
    public void Fast_screen_tile_matches_the_direct_threshold()
    {
        var screen = new HalftoneScreen(600, 45, 15, DotShape.Ellipse);
        var random = new Random(7);
        for (int i = 0; i < 500; i++)
        {
            int x = random.Next(-500, 500);
            int y = random.Next(-500, 500);
            byte coverage = (byte)random.Next(0, 256);
            byte threshold = screen.ThresholdByte(x, y);
            Assert.Equal(threshold <= screen.Transfer(coverage), screen.IsInk(x, y, coverage));
        }
    }

    [Fact]
    public void Gain_compensation_prints_the_requested_tone_on_fabric()
    {
        // ٢٠٪ تضخيم: ٥٠٪ على الفيلم بتطبع ٧٠٪ — فالمحرك لازم يحسب فيلم أقل عشان يطلع ٥٠٪.
        var plan = HalftonePlan.Build(600, 45, 45, DotShape.Round, 0, 100, 20, 100);

        for (int percent = 10; percent <= 90; percent += 10)
        {
            byte coverage = (byte)Math.Round(percent / 100.0 * 255);
            double printed = plan.PredictedPrinted(coverage) * 100.0;
            Assert.InRange(printed, percent - 1.0, percent + 1.0);
        }

        byte half = 128;
        Assert.True(plan.FilmCoverage(half) < half, "الفيلم لازم يكون أفتح من التصميم عشان يعوّض الانتشار");
        Assert.True(plan.PredictedPrinted(half) > 0.45);
    }

    [Fact]
    public void No_gain_prints_the_tone_as_it_is()
    {
        var plan = HalftonePlan.Build(600, 45, 45, DotShape.Round, 0, 100, 0, 100);
        Assert.Equal(128, plan.FilmCoverage(128));
        Assert.InRange(plan.PredictedPrinted(128), 0.49, 0.51);
    }

    [Fact]
    public void Dot_strength_makes_dots_bigger_without_touching_flats()
    {
        var normal = HalftonePlan.Build(600, 45, 45, DotShape.Round, 0, 100, 20, 100);
        var strong = HalftonePlan.Build(600, 45, 45, DotShape.Round, 0, 100, 20, 130);
        var fine = HalftonePlan.Build(600, 45, 45, DotShape.Round, 0, 100, 20, 70);

        Assert.True(strong.FilmCoverage(128) > normal.FilmCoverage(128));
        Assert.True(fine.FilmCoverage(128) < normal.FilmCoverage(128));
        Assert.Equal(0, strong.FilmCoverage(0));
        Assert.Equal(255, strong.FilmCoverage(255));
        Assert.True(strong.PredictedPrinted(128) > normal.PredictedPrinted(128));
    }

    [Fact]
    public void Smallest_and_largest_dot_cut_the_ends_off_the_ramp()
    {
        var plan = HalftonePlan.Build(600, 45, 45, DotShape.Round, 3, 95, 20, 100);

        byte onePercent = (byte)Math.Round(0.01 * 255);
        byte ninetyNine = (byte)Math.Round(0.99 * 255);
        Assert.Equal(0, plan.FilmCoverage(onePercent));
        Assert.Equal(255, plan.FilmCoverage(ninetyNine));

        // الدرجات اللي بتتحمل لازم تفضل فوق الحد الأدنى على الفيلم.
        byte forty = (byte)Math.Round(0.40 * 255);
        Assert.True(plan.FilmCoverage(forty) * 100.0 / 255.0 >= 3.0 - 0.5);
        Assert.InRange(plan.CutoffTonePercent, 2.5, 6.0);
        Assert.InRange(plan.SolidTonePercent, 93.0, 100.0);
    }

    [Fact]
    public void Tone_curve_reads_backwards_for_measured_presses()
    {
        // قياس من طبوعة تجريبية: ٢٥٪ فيلم طلعت ٣٥٪، ٥٠٪ طلعت ٦٨٪، ٧٥٪ طلعت ٨٨٪.
        var curve = ToneCurve.FromPoints(new[] { (0.0, 0.0), (25.0, 35.0), (50.0, 68.0), (75.0, 88.0), (100.0, 100.0) });

        Assert.InRange(curve.Printed(0.50), 0.665, 0.695);
        Assert.InRange(curve.Film(0.68), 0.48, 0.52);
        Assert.InRange(curve.Film(0.35), 0.23, 0.27);
        Assert.True(curve.PeakGainPercent > 15);

        var plan = HalftonePlan.Build(600, 45, 45, DotShape.Round, 0, 100, 20, 100, curve);
        byte half = 128;
        Assert.InRange(plan.PredictedPrinted(half) * 100.0, 49.0, 51.0);
    }

    [Fact]
    public void Tone_curve_is_monotone_even_with_messy_measurements()
    {
        var curve = ToneCurve.FromPoints(new[] { (0.0, 0.0), (20.0, 30.0), (40.0, 28.0), (70.0, 80.0), (100.0, 100.0) });
        double previous = -1;
        for (double f = 0; f <= 1.0001; f += 0.01)
        {
            double printed = curve.Printed(f);
            Assert.True(printed >= previous - 1e-9, "المنحنى نزل — مش ممكن");
            previous = printed;
        }
    }

    [Theory]
    [InlineData(43, 35)]
    [InlineData(62, 45)]
    [InlineData(77, 56)]
    [InlineData(90, 65)]
    public void Mesh_decides_the_highest_safe_line_count(double linesPerCm, double expectedLpi)
        => Assert.Equal(expectedLpi, MeshScreen.SafeLpi(linesPerCm));

    [Fact]
    public void Dot_pitch_and_smallest_dot_are_real_millimetres()
    {
        Assert.InRange(MeshScreen.DotPitchMm(45), 0.56, 0.57);
        Assert.InRange(MeshScreen.DotDiameterMm(45, 2), 0.08, 0.12);
        Assert.InRange(MeshScreen.MinHoldablePercent(45, 62), 1.0, 6.0);
    }

    [Fact]
    public void Angle_set_keeps_thirty_degrees_for_five_screens()
    {
        var set = AngleAssigner.SafeSet(5);
        Assert.Equal(45, set[0]);
        Assert.True(AngleAssigner.MinimumGap(set) >= 30.0 - 1e-9);

        var three = AngleAssigner.SafeSet(3);
        Assert.Contains(15.0, three);
        Assert.Contains(75.0, three);
    }

    /// <summary>مربع بلون واحد بيبهت تدريجيًا — عشان القناة تبقى فيها مساحة متدرجة (هافتون حقيقي).</summary>
    private static PixelBuffer GradientSquare(int size = 400)
    {
        var design = new PixelBuffer(size, size, 300);
        for (int y = 100; y < 300; y++)
            for (int x = 100; x < 300; x++)
            {
                byte alpha = (byte)Math.Clamp((x - 100) * 255 / 199, 0, 255);
                int offset = design.Offset(x, y);
                design.Data[offset] = 50;
                design.Data[offset + 1] = 40;
                design.Data[offset + 2] = 210;
                design.Data[offset + 3] = alpha;
            }
        return design;
    }

    [Fact]
    public void Engine_puts_the_plan_on_every_screen_and_reports_the_ramp()
    {
        var design = GradientSquare();
        var options = new SeparationOptions { TargetChannelCount = 3, Dpi = 600 };
        options.Garment.Color = new Rgb(20, 20, 20);
        options.Halftone.Lpi = 45;
        options.Halftone.DotGainPercent = 20;
        options.Halftone.AutoStyle = false;
        options.Halftone.Style = HalftoneStyle.Halftone;

        var result = new SeparationEngine().Separate(design, options);

        Assert.NotEmpty(result.Halftone);
        foreach (var channel in result.Channels.Where(c => c.Kind != ChannelKind.Underbase))
        {
            Assert.NotNull(channel.Plan);
            Assert.Equal(45, channel.Plan!.Lpi);
        }

        var screened = result.Halftone.First(r => r.Halftone);
        Assert.InRange(screened.CutoffTonePercent, 2.0, 6.0);
        Assert.InRange(screened.SolidTonePercent, 93.0, 100.0);
        Assert.True(screened.Ramp.Count >= 20);
        Assert.Contains(result.Warnings, w => w.Code == "HALFTONE_PLAN");
    }

    [Fact]
    public void Engine_lowers_the_line_count_to_what_the_mesh_can_hold()
    {
        var design = Designs.SolidSquare(400, 400, new Rgb(30, 40, 200), 100, 100, 200, 300);
        var options = new SeparationOptions { TargetChannelCount = 3, Dpi = 600 };
        options.Garment.Color = new Rgb(240, 240, 240);
        options.Halftone.Lpi = 45;
        options.MeshLinesPerCm = 43; // ١١٠ شبكة

        var result = new SeparationEngine().Separate(design, options);

        foreach (var channel in result.Channels.Where(c => c.Kind != ChannelKind.Underbase))
            Assert.Equal(35, channel.Lpi);
        Assert.Contains(result.Warnings, w => w.Code == "LPI_FROM_MESH");
    }

    [Fact]
    public void Film_renders_the_plan_not_the_raw_coverage()
    {
        var coverage = new Mask(300, 300);
        for (int i = 0; i < coverage.Data.Length; i++) coverage.Data[i] = 128;

        var layout = FilmLayout.Create(20, 20, new SeparationOptions { Dpi = 600 }, new List<SeparationWarning>());
        var plan = HalftonePlan.Build(600, 45, 45, DotShape.Round, 2, 95, 20, 100);
        var channel = new SeparationChannel
        {
            Name = "Half",
            InkColor = Rgb.Black,
            Coverage = coverage,
            Style = HalftoneStyle.Halftone,
            Lpi = 45,
            AngleDegrees = 45,
            MinDotPercent = 2,
            MaxDotPercent = 95,
            Plan = plan,
        };

        var page = FilmRenderer.Render(channel, layout, new SeparationOptions { Dpi = 600 });
        int ink = 0;
        int px0 = layout.PrintXPx, py0 = layout.PrintYPx;
        for (int y = 0; y < layout.PrintHeightPx; y++)
            for (int x = 0; x < layout.PrintWidthPx; x++)
                if (page.GetRgb(px0 + x, py0 + y).R < 128) ink++;

        // الفيلم بياخد التغطية بعد التعويض (٣٣٪) مش الدرجة المطبوعة (٥٠٪) — دي شغلته.
        double share = ink / (double)(layout.PrintWidthPx * layout.PrintHeightPx);
        double filmShare = plan.FilmCoverage(128) / 255.0;
        Assert.InRange(share, filmShare - 0.03, filmShare + 0.03);
    }

    [Fact]
    public void Preview_shows_the_same_dots_as_the_film()
    {
        var coverage = new Mask(240, 240);
        for (int i = 0; i < coverage.Data.Length; i++) coverage.Data[i] = 100;

        var plan = HalftonePlan.Build(600, 45, 45, DotShape.Round, 2, 95, 20, 100);
        var preview = HalftonePreview.Render(coverage, plan, background: Rgb.White);
        var screen = plan.Screen!;

        int inked = 0;
        for (int y = 0; y < 240; y++)
            for (int x = 0; x < 240; x++)
                if (preview.GetRgb(x, y).R < 128) inked++;

        int expected = 0;
        for (int y = 0; y < 240; y++)
            for (int x = 0; x < 240; x++)
                if (screen.IsInk(x, y, plan.FilmCoverage(100))) expected++;

        Assert.Equal(expected, inked);
    }

    [Fact]
    public void Proof_sheet_renders_a_swatch_for_every_tone()
    {
        var plan = HalftonePlan.Build(600, 45, 45, DotShape.Round, 2, 95, 20, 100);
        var sheet = HalftoneProofSheet.Render(new[] { ("BLACK", plan) }, new HalftoneProofOptions { Dpi = 300 });

        Assert.True(sheet.Width > 1000);
        int ink = 0;
        foreach (byte b in sheet.Data) if (b < 100) ink++;
        Assert.True(ink > 5000, "ورقة البروفة فاضية");
    }

    [Fact]
    public void Report_describes_the_channel_for_the_operator()
    {
        var coverage = new Mask(200, 200);
        for (int i = 0; i < coverage.Data.Length; i++) coverage.Data[i] = 64;
        var plan = HalftonePlan.Build(600, 45, 15, DotShape.Ellipse, 2, 95, 20, 100);
        var report = HalftoneQuality.Analyse("Pink", plan, coverage, coverage.Data.Length);

        Assert.InRange(report.RequestedInkShare, 0.24, 0.26);
        Assert.True(report.FilmInkShare < report.RequestedInkShare);
        Assert.InRange(report.PredictedPrintedShare, 0.24, 0.26);
        Assert.Contains("Pink", HalftoneQuality.Describe(report));
    }
}
