using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Masks;
using Allam.Separation.Trace;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// تقنيات التحضير: إعادة بناء شكلية، حد أدنى لعرض الخط، ومنحنيات بيزيه.
/// </summary>
public class ReconstructionAndCurvesTests
{
    [Fact]
    public void Fill_holes_fills_what_is_inside_and_leaves_the_outside_alone()
    {
        var mask = new Mask(40, 40);
        for (int y = 10; y < 30; y++)
            for (int x = 10; x < 30; x++)
                mask[x, y] = 255;
        // فتحة جوّه الشكل
        for (int y = 16; y < 22; y++)
            for (int x = 16; x < 22; x++)
                mask[x, y] = 0;

        var filled = Reconstruction.FillHoles(mask);

        Assert.Equal(255, filled[18, 18]);      // الفتحة اتسدت
        Assert.Equal(0, filled[2, 2]);          // برّه الشكل زي ما هو
        Assert.Equal(400, filled.CountNonZero()); // ٢٠×٢٠ بالكامل
    }

    [Fact]
    public void Close_by_reconstruction_closes_a_one_pixel_gap()
    {
        var mask = new Mask(60, 40);
        for (int x = 5; x < 55; x++)
            for (int y = 18; y < 22; y++)
                mask[x, y] = 255;
        // قطع بعرض بكسل واحد
        for (int y = 18; y < 22; y++) mask[30, y] = 0;
        Assert.Equal(0, mask[30, 20]);

        var closed = Reconstruction.CloseByReconstruction(mask, 1.5);

        Assert.Equal(255, closed[30, 20]);   // القطع اتقفل
    }

    [Fact]
    public void Close_by_reconstruction_keeps_a_sharp_corner_that_plain_closing_rounds()
    {
        // مثلث قائم الزاوية: ركنه الحاد هو اللي الـclosing العادي بيدوّره.
        var mask = new Mask(80, 80);
        for (int y = 10; y < 60; y++)
            for (int x = 10; x <= y; x++)
                mask[x, y] = 255;

        var reconstruction = Reconstruction.CloseByReconstruction(mask, 3);
        var plain = Morphology.Close(mask, 3);

        // إعادة البناء ما بتشيلش أي حبر (الشكل الأصلي جزء من الناتج) والركن الحاد بيفضل،
        // والـclosing العادي بيغيّر الشكل (بيدوّر أو بياكل من الحد).
        Assert.Equal(255, reconstruction[10, 10]);
        Assert.True(reconstruction.CountNonZero() >= mask.CountNonZero());
        Assert.True(plain.CountNonZero() != reconstruction.CountNonZero() || !SameData(plain, reconstruction));
    }

    [Fact]
    public void Minimum_stroke_thickens_a_thin_line_and_leaves_a_thick_block()
    {
        var mask = new Mask(60, 60);
        for (int x = 5; x < 55; x++) mask[x, 30] = 255;        // خط بعرض بكسل
        for (int y = 5; y < 20; y++)
            for (int x = 5; x < 20; x++)
                mask[x, y] = 255;                              // بلوك تخين

        var thick = Reconstruction.EnforceMinimumStroke(mask, minStrokeMm: 1.0, dpi: 254);  // ١ مم = ١٠ بكسل

        // الخط بقى أعرض من بكسل واحد
        int width = 0;
        for (int y = 0; y < 60; y++) if (thick[30, y] != 0) width++;
        Assert.True(width >= 8, $"عرض الخط بعد التخين {width} بكسل");
        Assert.Equal(255, thick[10, 10]);   // البلوك التخين زي ما هو
    }

    [Fact]
    public void Bezier_fit_follows_a_circle_within_the_tolerance()
    {
        // دايرة نصف قطرها ٢٠ مم، ٧٢ نقطة
        var points = new List<VectorPoint>();
        for (int i = 0; i < 72; i++)
        {
            double a = i * 2 * Math.PI / 72;
            points.Add(new VectorPoint(50 + 20 * Math.Cos(a), 50 + 20 * Math.Sin(a)));
        }

        var fitted = BezierFitter.FitToPolyline(points, tolerance: 0.05, flattenStepMm: 0.5);

        Assert.True(fitted.Count > 8);
        double worst = 0;
        foreach (var p in fitted)
            worst = Math.Max(worst, Math.Abs(Math.Sqrt(Math.Pow(p.X - 50, 2) + Math.Pow(p.Y - 50, 2)) - 20));
        Assert.True(worst < 0.1, $"أقصى خروج عن الدايرة {worst:0.###} مم");
    }

    private static bool SameData(Mask a, Mask b)
    {
        if (a.Width != b.Width || a.Height != b.Height) return false;
        for (int i = 0; i < a.Data.Length; i++) if (a.Data[i] != b.Data[i]) return false;
        return true;
    }

    [Fact]
    public void Text_design_keeps_letters_whole_with_the_new_options()
    {
        var design = TextDesigns.WriteStayFocused(736);
        if (design is null) return;   // مفيش خط في البيئة دي

        var plain = AutoTracer.Trace(design, new AutoTraceOptions { DetectGradient = false });
        var modern = AutoTracer.Trace(design, new AutoTraceOptions
        {
            DetectGradient = false,
            CloseGapsByReconstruction = true,
            CloseGapMm = 0.15,
            MinStrokeMm = 0.3,
            CurveFitToleranceMm = 0.05,
        });

        Assert.True(modern.Document.ShapeCount > 0);
        // الحروف متصلة: مفيش شظايا صغيرة (أقل من ٠.٥ مم²)، وعدد الأشكال قريب من عدد الحروف.
        var fragments = modern.Document.Shapes.Where(s => s.AreaMm2 < 0.5).ToList();
        Assert.True(fragments.Count == 0, $"في {fragments.Count} شظية صغيرة");
        Assert.InRange(modern.Document.ShapeCount, plain.Document.ShapeCount - 2, plain.Document.ShapeCount + 2);
    }
}

/// <summary>تصميم نصي للاختبار — بيترسم بـSkia لو الخط متاح.</summary>
internal static class TextDesigns
{
    public static PixelBuffer? WriteStayFocused(int widthPx)
    {
        var typeface = SkiaSharp.SKTypeface.Default;
        if (typeface is null) return null;

        var info = new SkiaSharp.SKImageInfo(widthPx, widthPx / 3, SkiaSharp.SKColorType.Bgra8888, SkiaSharp.SKAlphaType.Unpremul);
        using var surface = SkiaSharp.SKSurface.Create(info);
        var canvas = surface.Canvas;
        canvas.Clear(SkiaSharp.SKColors.Transparent);

        using var paint = new SkiaSharp.SKPaint { IsAntialias = true, Color = SkiaSharp.SKColors.Black };
        using var font = new SkiaSharp.SKFont(typeface, widthPx / 12f);
        canvas.DrawText("STAY", 30, widthPx / 10f, font, paint);
        canvas.DrawText("FOCUSED", 30, widthPx / 5f, font, paint);
        canvas.Flush();

        using var image = surface.Snapshot();
        using var bitmap = SkiaSharp.SKBitmap.FromImage(image);
        var buffer = new PixelBuffer(bitmap.Width, bitmap.Height, 300);
        var pixels = bitmap.Bytes;
        Buffer.BlockCopy(pixels, 0, buffer.Data, 0, Math.Min(pixels.Length, buffer.Data.Length));
        return buffer;
    }
}
