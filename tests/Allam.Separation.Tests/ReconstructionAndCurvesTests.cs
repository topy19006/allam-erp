using Allam.Separation.Core;
using Allam.Separation.Masks;
using Allam.Separation.Trace;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// تقنيات التحضير اللي جاية من فرع الـfringe trap القديم: إعادة بناء شكلية،
/// حد أدنى لعرض الخط، ومنحنيات بيزيه — على واجهة المحرك الحالية.
/// </summary>
public class ReconstructionAndCurvesTests
{
    [Fact]
    public void Fill_holes_fills_what_is_inside_and_leaves_the_outside_alone()
    {
        var mask = new Mask(40, 40);
        for (var y = 10; y < 30; y++)
        for (var x = 10; x < 30; x++)
            mask[x, y] = 255;
        for (var y = 16; y < 22; y++)
        for (var x = 16; x < 22; x++)
            mask[x, y] = 0;

        var filled = Reconstruction.FillHoles(mask);

        Assert.Equal(255, filled[18, 18]);
        Assert.Equal(0, filled[2, 2]);
        Assert.Equal(400, filled.CountNonZero());
    }

    [Fact]
    public void Close_by_reconstruction_closes_a_one_pixel_gap()
    {
        var mask = new Mask(60, 40);
        for (var x = 5; x < 55; x++)
        for (var y = 18; y < 22; y++)
            mask[x, y] = 255;
        for (var y = 18; y < 22; y++) mask[30, y] = 0;
        Assert.Equal(0, mask[30, 20]);

        var closed = Reconstruction.CloseByReconstruction(mask, 1.5);

        Assert.Equal(255, closed[30, 20]);
    }

    [Fact]
    public void Close_by_reconstruction_keeps_a_sharp_corner_that_plain_closing_rounds()
    {
        var mask = new Mask(80, 80);
        for (var y = 10; y < 60; y++)
        for (var x = 10; x <= y; x++)
            mask[x, y] = 255;

        var reconstruction = Reconstruction.CloseByReconstruction(mask, 3);
        var plain = Morphology.Close(mask, 3);

        Assert.Equal(255, reconstruction[10, 10]);
        Assert.True(reconstruction.CountNonZero() >= mask.CountNonZero());
        Assert.True(plain.CountNonZero() != reconstruction.CountNonZero());
    }

    [Fact]
    public void Minimum_stroke_thickens_a_thin_line_and_leaves_a_thick_block()
    {
        var mask = new Mask(60, 60);
        for (var x = 5; x < 55; x++) mask[x, 30] = 255;
        for (var y = 5; y < 20; y++)
        for (var x = 5; x < 20; x++)
            mask[x, y] = 255;

        var thick = Reconstruction.EnforceMinimumStroke(mask, minStrokeMm: 1.0, dpi: 254);

        var width = 0;
        for (var y = 0; y < 60; y++) if (thick[30, y] != 0) width++;
        Assert.True(width >= 8, $"عرض الخط بعد التخين {width} بكسل");
        Assert.Equal(255, thick[10, 10]);
    }

    [Fact]
    public void Bezier_fit_follows_a_circle_within_the_tolerance()
    {
        var points = new List<VectorPoint>();
        for (var i = 0; i < 72; i++)
        {
            var a = i * 2 * Math.PI / 72;
            points.Add(new VectorPoint(50 + 20 * Math.Cos(a), 50 + 20 * Math.Sin(a)));
        }

        var fitted = BezierFitter.FitToPolyline(points, tolerance: 0.05, flattenStepMm: 0.5);

        Assert.True(fitted.Count > 8);
        var worst = 0.0;
        foreach (var p in fitted)
            worst = Math.Max(worst, Math.Abs(Math.Sqrt(Math.Pow(p.X - 50, 2) + Math.Pow(p.Y - 50, 2)) - 20));
        Assert.True(worst < 0.1, $"أقصى خروج عن الدايرة {worst:0.###} مم");
    }
}
