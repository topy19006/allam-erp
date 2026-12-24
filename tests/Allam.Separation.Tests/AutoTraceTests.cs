using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Import;
using Allam.Separation.Separation;
using Allam.Separation.Trace;
using Xunit;

namespace Allam.Separation.Tests;

public sealed class AutoTraceTests
{
    private static PixelBuffer Canvas(int w, int h, Rgb? background = null, double dpi = 300)
    {
        var buffer = new PixelBuffer(w, h, dpi);
        if (background is { } bg) buffer.Fill(bg);
        return buffer;
    }

    private static void FillRect(PixelBuffer buffer, int x0, int y0, int w, int h, Rgb color)
    {
        for (int y = y0; y < y0 + h; y++)
            for (int x = x0; x < x0 + w; x++)
                if (buffer.InBounds(x, y)) buffer.SetRgb(x, y, color);
    }

    [Fact]
    public void Trace_of_two_squares_finds_two_shapes_and_two_colours()
    {
        var image = Canvas(400, 300);
        FillRect(image, 40, 40, 100, 100, new Rgb(220, 30, 40));
        FillRect(image, 200, 100, 120, 120, new Rgb(30, 80, 200));

        var result = AutoTracer.Trace(image, new AutoTraceOptions { RemoveBackground = false });

        Assert.Equal(2, result.ColorCount);
        Assert.Equal(2, result.ShapeCount);
        Assert.Equal(2, result.PathCount);

        double squareMm = image.PxToMm(100) * image.PxToMm(100);
        var red = result.Document.Shapes.First(s => s.Fill.R > s.Fill.B);
        Assert.InRange(red.AreaMm2, squareMm * 0.9, squareMm * 1.1);
    }

    [Fact]
    public void White_background_becomes_transparent_and_the_shape_stays()
    {
        var image = Canvas(300, 300, Rgb.White);
        FillRect(image, 100, 100, 100, 100, Rgb.Black);

        var removal = BackgroundRemover.Remove(image, new BackgroundOptions { Mode = BackgroundMode.Solid });

        Assert.True(removal.SolidDetected);
        Assert.Equal(0, removal.Output.GetAlpha(10, 10));
        Assert.Equal(255, removal.Output.GetAlpha(150, 150));
        Assert.Equal(255, removal.Output.GetAlpha(101, 101)); // أول بكسل جوه الشكل
        Assert.InRange(removal.RemovedPercent, 85, 92);
    }

    [Fact]
    public void White_inside_the_design_survives_the_removal()
    {
        var image = Canvas(300, 300, Rgb.White);
        // إطار أسود بسُمك 20 بكسل، جوّاه أبيض
        FillRect(image, 80, 80, 140, 140, Rgb.Black);
        FillRect(image, 100, 100, 100, 100, Rgb.White);

        var removal = BackgroundRemover.Remove(image, new BackgroundOptions { Mode = BackgroundMode.Solid });

        Assert.Equal(0, removal.Output.GetAlpha(5, 5));
        Assert.Equal(255, removal.Output.GetAlpha(150, 150)); // الأبيض اللي جوّه التصميم فضل
    }

    [Fact]
    public void Despeckle_drops_tiny_dots()
    {
        var image = Canvas(300, 300);
        FillRect(image, 40, 40, 100, 100, Rgb.Black);
        image.SetRgb(250, 250, Rgb.Black); // نقطة بكسل واحد

        var result = AutoTracer.Trace(image, new AutoTraceOptions
        {
            RemoveBackground = false,
            DespeckleMm = 0.3,
            MinShapeAreaMm2 = 0.05,
        });

        Assert.Equal(1, result.ShapeCount);
    }

    [Fact]
    public void Small_hole_is_filled_when_the_limit_allows_it()
    {
        var image = Canvas(300, 300);
        FillRect(image, 60, 60, 160, 160, Rgb.Black);
        FillRect(image, 130, 130, 8, 8, Rgb.White); // فتحة صغيرة

        var withHole = AutoTracer.Trace(image, new AutoTraceOptions
        {
            RemoveBackground = false,
            FillHoleMaxMm2 = 0,
            DespeckleMm = 0,
        });
        Assert.Equal(1, withHole.Document.HoleCount);

        var filled = AutoTracer.Trace(image, new AutoTraceOptions
        {
            RemoveBackground = false,
            FillHoleMaxMm2 = 5,
            DespeckleMm = 0,
        });
        Assert.Equal(0, filled.Document.HoleCount);
    }

    [Fact]
    public void Circle_traces_to_a_smooth_path_with_the_right_area()
    {
        var image = Canvas(400, 400);
        const int cx = 200, cy = 200, r = 120;
        for (int y = 0; y < 400; y++)
            for (int x = 0; x < 400; x++)
                if ((x - cx) * (x - cx) + (y - cy) * (y - cy) <= r * r)
                    image.SetRgb(x, y, new Rgb(10, 120, 60));

        var result = AutoTracer.Trace(image, new AutoTraceOptions { RemoveBackground = false, MaxColors = 4 });

        var shape = Assert.Single(result.Document.Shapes);
        double expected = Math.PI * image.PxToMm(r) * image.PxToMm(r);
        Assert.InRange(shape.AreaMm2, expected * 0.93, expected * 1.05);
        Assert.True(shape.Outer.Points.Count < 400, "المسار لازم يت بسّط، مش يفضل سلّم بكسل");
    }

    [Fact]
    public void Svg_export_round_trips_through_the_svg_importer()
    {
        var image = Canvas(200, 200);
        FillRect(image, 20, 20, 60, 60, new Rgb(200, 40, 40));
        FillRect(image, 110, 110, 60, 60, new Rgb(30, 60, 200));

        var result = AutoTracer.Trace(image, new AutoTraceOptions { RemoveBackground = false });
        var path = Path.Combine(Designs.FixtureDir, "traced-roundtrip.svg");
        VectorSvgExporter.Save(result.Document, path);

        Assert.True(File.Exists(path));
        var text = File.ReadAllText(path);
        Assert.Contains("#C82828", text);

        var reloaded = SvgImporter.Load(path, 300);
        var quantized = Allam.Separation.Analysis.ColorQuantizer.Quantize(reloaded, 6, 128, 0.002);
        Assert.True(quantized.Palette.Count >= 2);
    }

    [Fact]
    public void Vector_document_feeds_the_separation_engine_directly()
    {
        var image = Canvas(300, 300);
        FillRect(image, 30, 30, 90, 90, new Rgb(230, 200, 40));
        FillRect(image, 170, 170, 90, 90, new Rgb(30, 30, 30));

        var traced = AutoTracer.Trace(image, new AutoTraceOptions { RemoveBackground = false, MaxColors = 4 });
        var engine = new SeparationEngine();
        var separation = engine.Separate(traced.Document, new SeparationOptions { Dpi = 300 });

        Assert.True(separation.Channels.Count >= 2);
        Assert.Contains(separation.Channels, c => c.Kind == ChannelKind.Black);
        Assert.Contains(separation.Channels, c => c.Kind == ChannelKind.Color);
    }

    [Fact]
    public void Gradient_background_is_removed_in_auto_mode()
    {
        var image = Canvas(300, 300);
        for (int y = 0; y < 300; y++)
            for (int x = 0; x < 300; x++)
            {
                byte v = (byte)(215 + 40.0 * x / 299);
                image.SetRgb(x, y, new Rgb(v, v, v));
            }
        FillRect(image, 100, 100, 100, 100, new Rgb(20, 20, 20));

        var removal = BackgroundRemover.Remove(image, new BackgroundOptions { Mode = BackgroundMode.Auto });

        Assert.Equal(0, removal.Output.GetAlpha(3, 150));
        Assert.Equal(255, removal.Output.GetAlpha(150, 150));
    }

    [Fact]
    public void Auto_removal_is_cancelled_when_it_would_wipe_the_design()
    {
        // خلفية متدرّجة (زي صورة) وشكل صغير جوّاها: التفشي التلقائي هيعدّي كل حاجة
        var image = Canvas(400, 400);
        for (int y = 0; y < 400; y++)
            for (int x = 0; x < 400; x++)
            {
                byte v = (byte)(120 + 120.0 * y / 399);
                image.SetRgb(x, y, new Rgb(v, (byte)(v * 0.9), (byte)(v * 0.8)));
            }
        FillRect(image, 190, 190, 20, 20, new Rgb(10, 10, 10));

        var removal = BackgroundRemover.Remove(image, new BackgroundOptions { Mode = BackgroundMode.Auto });

        Assert.True(removal.OverRemovalDetected);
        Assert.Equal("skipped", removal.ModeUsed);
        Assert.Equal(255, removal.Output.GetAlpha(200, 200));
        Assert.Equal(255, removal.Output.GetAlpha(5, 5)); // رجعنا الأصل، مفيش إزالة
        Assert.Contains(removal.Notes, n => n.Contains("مش سادة"));
    }

    [Fact]
    public void Thin_strokes_on_white_survive_even_though_most_of_the_image_is_background()
    {
        var image = Canvas(1000, 1000, Rgb.White);
        // خطوط رفيعة (٢ بكسل) زي حروف صغيرة: ~٢% من الصورة
        for (int i = 0; i < 10; i++)
            FillRect(image, 100 + i * 80, 400, 3, 200, Rgb.Black);

        var removal = BackgroundRemover.Remove(image, new BackgroundOptions { Mode = BackgroundMode.Auto });

        Assert.False(removal.OverRemovalDetected);
        Assert.Equal("solid", removal.ModeUsed);
        Assert.True(removal.RemovedPercent > 95);
        Assert.Equal(0, removal.Output.GetAlpha(10, 10));
        Assert.Equal(255, removal.Output.GetAlpha(101, 500)); // الخط فضل
    }

    [Fact]
    public void Auto_mode_takes_a_light_background_as_solid_before_trying_the_gradient()
    {
        var image = Canvas(300, 300);
        for (int y = 0; y < 300; y++)
            for (int x = 0; x < 300; x++)
                image.SetRgb(x, y, y < 150 ? new Rgb(245, 245, 245) : Rgb.White);
        FillRect(image, 120, 120, 60, 60, new Rgb(20, 20, 20));

        var removal = BackgroundRemover.Remove(image, new BackgroundOptions { Mode = BackgroundMode.Auto });

        Assert.Equal("solid", removal.ModeUsed);
        Assert.False(removal.OverRemovalDetected);
        Assert.Equal(255, removal.Output.GetAlpha(150, 150));
    }

    private static PixelBuffer LineArtDesign(out double inkMm2)
    {
        var image = Canvas(600, 600, Rgb.White);
        // خطوط رفيعة ٢ بكسل (زي حروف/رسم خطي) + نقط صغيرة
        for (int i = 0; i < 12; i++)
            FillRect(image, 60 + i * 40, 120, 2, 300, Rgb.Black);
        FillRect(image, 60, 460, 460, 2, Rgb.Black);
        FillRect(image, 60, 480, 460, 2, Rgb.Black);
        FillRect(image, 300, 300, 2, 2, Rgb.Black);
        FillRect(image, 500, 500, 2, 2, Rgb.Black);

        long ink = 0;
        for (int y = 0; y < image.Height; y++)
            for (int x = 0; x < image.Width; x++)
                if (image.GetRgb(x, y).R < 128) ink++;
        inkMm2 = ink / Math.Pow(image.Dpi / 25.4, 2);
        return image;
    }

    [Fact]
    public void Line_art_is_detected_and_turns_off_island_removal()
    {
        var image = LineArtDesign(out double inkMm2);

        var trace = AutoTracer.Trace(image, new AutoTraceOptions { MaxColors = 8 });

        Assert.True(trace.LineArtDetected);
        Assert.True(trace.IslandRemovalSuppressed);
        Assert.True(trace.ColorCount <= 3);
        Assert.True(trace.PathCount >= 10, $"المسارات {trace.PathCount} — الخطوط ضاعت");
        Assert.True(trace.InkAreaMm2 >= inkMm2 * 0.5,
            $"مساحة الحبر {trace.InkAreaMm2:0.##} مم² من أصل {inkMm2:0.##} مم²");
    }

    [Fact]
    public void Turning_line_art_off_brings_island_removal_back()
    {
        var image = LineArtDesign(out _);

        var trace = AutoTracer.Trace(image, new AutoTraceOptions { MaxColors = 8, LineArt = LineArtMode.Off });

        Assert.False(trace.LineArtDetected);
        Assert.False(trace.IslandRemovalSuppressed);
        // النقط الصغيرة بتتشال مع فلترة الجزر، فالمسارات أقل
        var withLineArt = AutoTracer.Trace(image, new AutoTraceOptions { MaxColors = 8, LineArt = LineArtMode.On });
        Assert.True(trace.PathCount < withLineArt.PathCount);
    }

    [Fact]
    public void Solid_logo_is_not_treated_as_line_art()
    {
        var image = Canvas(400, 400, Rgb.White);
        FillRect(image, 60, 60, 120, 120, new Rgb(200, 40, 40));
        FillRect(image, 220, 220, 120, 120, new Rgb(30, 60, 200));

        var trace = AutoTracer.Trace(image, new AutoTraceOptions { MaxColors = 8 });

        Assert.False(trace.LineArtDetected);
        Assert.False(trace.IslandRemovalSuppressed);
    }

    [Fact]
    public void Already_transparent_background_needs_no_removal()
    {
        var image = Canvas(300, 300); // شفافة أصلاً
        FillRect(image, 100, 100, 100, 100, Rgb.Black);

        var removal = BackgroundRemover.Remove(image, new BackgroundOptions());

        Assert.Equal("transparent", removal.ModeUsed);
        Assert.Equal(255, removal.Output.GetAlpha(150, 150));
        Assert.Equal(0, removal.Output.GetAlpha(10, 10));
    }

    [Fact]
    public void Gradient_design_is_flagged_as_needing_sim_process()
    {
        var image = Canvas(300, 300);
        for (int y = 0; y < 300; y++)
            for (int x = 0; x < 300; x++)
                image.SetRgb(x, y, new Rgb((byte)(20 + 200.0 * x / 299), (byte)(40 + 150.0 * y / 299), (byte)(180 - 120.0 * x / 299)));

        var report = Allam.Separation.Analysis.GradientDetector.Analyze(image);
        Assert.True(report.HasGradient);
        Assert.Contains("سيم بروسيس", report.Message);

        var separation = new SeparationEngine().Separate(image, new SeparationOptions { Dpi = 300 });
        Assert.Contains(separation.Warnings, w => w.Code == "GRADIENT_DESIGN");
    }

    [Fact]
    public void Flat_design_is_not_flagged_as_gradient()
    {
        var image = Canvas(300, 300);
        FillRect(image, 40, 40, 100, 100, new Rgb(220, 40, 40));
        FillRect(image, 160, 160, 100, 100, new Rgb(30, 60, 200));

        var report = Allam.Separation.Analysis.GradientDetector.Analyze(image);
        Assert.False(report.HasGradient);

        var separation = new SeparationEngine().Separate(image, new SeparationOptions { Dpi = 300 });
        Assert.DoesNotContain(separation.Warnings, w => w.Code == "GRADIENT_DESIGN");
    }

    [Fact]
    public void Vector_first_removes_the_background_after_tracing()
    {
        // خلفية سادة + شكلين: الترتيب بيحوّل كله لفيكتور الأول وبعدها يشيل شكل الخلفية
        var image = Canvas(400, 400, Rgb.White);
        FillRect(image, 60, 60, 100, 100, new Rgb(210, 40, 40));
        FillRect(image, 220, 220, 100, 100, Rgb.Black);

        var vectorFirst = AutoTracer.Trace(image, new AutoTraceOptions { VectorFirst = true });
        var rasterFirst = AutoTracer.Trace(image, new AutoTraceOptions { VectorFirst = false });

        // الاتنين لازم يوصلوا لنفس عدد الأشكال الظاهرة (شكلين) بعد إزالة الخلفية
        Assert.Equal(2, vectorFirst.ShapeCount);
        Assert.Equal(2, rasterFirst.ShapeCount);
        Assert.DoesNotContain(vectorFirst.Document.Shapes, s => s.Fill.R > 240 && s.Fill.G > 240 && s.Fill.B > 240);
        Assert.Contains(vectorFirst.Notes, n => n.Contains("شكل خلفية"));
    }
}
