using Allam.Separation.Core;
using Allam.Separation.Trace;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// لحام الكونتورات بين شرائح المعالجة. كل اختبار بيقارن نتيجة التتبع بالشرائح بنتيجة التتبع
/// على الصورة كاملة (أو بتصميم نفس الشكل بمقاس تاني) — عدد المسارات لازم يفضل هو هو.
/// </summary>
public sealed class SliceStitchTests
{
    private static void Rect(Mask mask, int x0, int y0, int w, int h)
    {
        for (int y = Math.Max(0, y0); y < Math.Min(mask.Height, y0 + h); y++)
            for (int x = Math.Max(0, x0); x < Math.Min(mask.Width, x0 + w); x++)
                mask[x, y] = 255;
    }

    private static void Circle(Mask mask, double cx, double cy, double r)
    {
        for (int y = 0; y < mask.Height; y++)
            for (int x = 0; x < mask.Width; x++)
            {
                double dx = x + 0.5 - cx, dy = y + 0.5 - cy;
                if (dx * dx + dy * dy <= r * r) mask[x, y] = 255;
            }
    }

    /// <summary>التصميم المعروف: دايرة كبيرة + مربع + خط طويل رفيع. كله بنسب من المقاس.</summary>
    private static Mask KnownDesign(int w, int h)
    {
        var mask = new Mask(w, h);
        Circle(mask, w * 0.28, h * 0.40, Math.Min(w, h) * 0.20);
        Rect(mask, (int)(w * 0.60), (int)(h * 0.10), (int)(w * 0.28), (int)(h * 0.26));
        Rect(mask, (int)(w * 0.02), (int)(h * 0.70), (int)(w * 0.96), Math.Max(3, (int)(h * 0.025)));
        return mask;
    }

    private static double SignedArea(IReadOnlyList<TracedContour> contours)
        => contours.Sum(c => c.IsHole ? -c.AreaPx2 : c.AreaPx2);

    [Fact]
    public void Sliced_trace_of_a_known_design_matches_the_whole_image_trace()
    {
        var mask = KnownDesign(4000, 3000);
        var full = ContourTracer.Trace(mask, 4);
        var sliced = SlicedContourTracer.Trace(mask, new SliceTraceOptions { SliceHeight = 512, Overlap = 32 });

        Assert.Equal(full.Count, sliced.PathCount);
        Assert.Equal(3, sliced.PathCount);                       // دايرة + مربع + خط
        Assert.Equal(mask.CountNonZero(), SignedArea(full), 6);
        Assert.Equal(mask.CountNonZero(), sliced.InkAreaPx2, 6); // مفيش فقد ولا تكرار
        Assert.True(sliced.Stitch.WorstAgreement >= 0.95, $"تطابق شريط التراكب {sliced.Stitch.WorstAgreement:0.###}");
    }

    [Fact]
    public void Path_count_after_slicing_equals_the_same_design_at_a_small_size()
    {
        var large = SlicedContourTracer.Trace(KnownDesign(4000, 3000), new SliceTraceOptions { SliceHeight = 512, Overlap = 32 });
        var small = SlicedContourTracer.Trace(KnownDesign(800, 600), new SliceTraceOptions { SliceHeight = 600, Overlap = 32 });

        Assert.Equal(small.PathCount, large.PathCount);
        Assert.Equal(3, large.PathCount);
        Assert.Equal(3, small.PathCount);
        Assert.Equal(0, large.HoleCount);
    }

    [Fact]
    public void A_shape_that_enters_and_leaves_the_same_line_comes_back_as_one_path()
    {
        var mask = new Mask(400, 400);
        Circle(mask, 200, 200, 120);

        var sliced = SlicedContourTracer.Trace(mask, new SliceTraceOptions { SliceHeight = 200, Overlap = 32 });

        Assert.Single(sliced.Contours);
        Assert.Equal(mask.CountNonZero(), sliced.InkAreaPx2, 6);
        var seam = Assert.Single(sliced.Stitch.Seams);
        Assert.Equal(200, seam.CutY);
        Assert.Equal(2, seam.EndsFromAbove);   // الكونتور بيدخل ويخرج من نفس الخط
        Assert.Equal(2, seam.EndsFromBelow);
        Assert.Equal(2, seam.Joins);
    }

    [Fact]
    public void A_shape_that_wraps_around_the_whole_slice_stays_one_path()
    {
        var mask = new Mask(300, 600);
        Rect(mask, 0, 50, 300, 500);            // شريط بعرض الصورة كلها وأطول من ٣ شرائح

        var sliced = SlicedContourTracer.Trace(mask, new SliceTraceOptions { SliceHeight = 150, Overlap = 32 });

        Assert.Single(sliced.Contours);
        Assert.Equal(mask.CountNonZero(), sliced.InkAreaPx2, 6);
        Assert.True(sliced.Stitch.Seams.Count >= 3);
    }

    [Fact]
    public void A_shape_touching_the_line_at_a_single_point_is_not_split()
    {
        // معيّن طرفه تحت بالظبط على خط القطع، ومفيش أي حبر تحته
        var mask = new Mask(400, 400);
        for (int y = 0; y < 200; y++)
            for (int x = 0; x < 400; x++)
                if (Math.Abs(x + 0.5 - 200) + Math.Abs(y + 0.5 - 140) <= 60) mask[x, y] = 255;

        var sliced = SlicedContourTracer.Trace(mask, new SliceTraceOptions { SliceHeight = 200, Overlap = 32 });
        var full = ContourTracer.Trace(mask, 4);

        Assert.Equal(full.Count, sliced.PathCount);
        Assert.Single(sliced.Contours);
        Assert.Equal(mask.CountNonZero(), sliced.InkAreaPx2, 6);
    }

    [Fact]
    public void Two_shapes_meeting_at_one_point_on_the_line_are_joined_like_the_whole_image()
    {
        // معيّنين بيتقابلوا في نقطة واحدة على خط القطع (اتصال بكسل-بكسل) — التتبع الكامل بيطلعهم
        // مسار واحد، فلازم اللحام يطلع مسار واحد كمان.
        var mask = new Mask(400, 400);
        for (int y = 0; y < 200; y++)
            for (int x = 0; x < 400; x++)
                if (Math.Abs(x + 0.5 - 200) + Math.Abs(y + 0.5 - 140) <= 60) mask[x, y] = 255;
        for (int y = 200; y < 400; y++)
            for (int x = 0; x < 400; x++)
                if (Math.Abs(x + 0.5 - 200) + Math.Abs(y + 0.5 - 259) <= 60) mask[x, y] = 255;

        var full = ContourTracer.Trace(mask, 4);
        var sliced = SlicedContourTracer.Trace(mask, new SliceTraceOptions { SliceHeight = 200, Overlap = 32 });

        Assert.Equal(full.Count, sliced.PathCount);
        Assert.Equal(mask.CountNonZero(), sliced.InkAreaPx2, 6);
    }

    [Fact]
    public void Several_ends_on_the_same_x_are_matched_without_losing_or_duplicating_shapes()
    {
        // شكلين فوق الخط بنفس بداية الإكس + شكل تحت بيغطيهم — نفس الحبر المفروض يطلع مسار واحد
        var mask = new Mask(400, 400);
        Rect(mask, 100, 20, 100, 160);          // فوق: [100,200]
        Rect(mask, 210, 20, 90, 160);           // فوق: [210,300]
        Rect(mask, 100, 180, 200, 160);         // تحت: [100,300] — بيوصلهم

        var full = ContourTracer.Trace(mask, 4);
        var sliced = SlicedContourTracer.Trace(mask, new SliceTraceOptions { SliceHeight = 200, Overlap = 32 });

        Assert.Equal(full.Count, sliced.PathCount);
        Assert.Equal(mask.CountNonZero(), sliced.InkAreaPx2, 6);
        Assert.True(sliced.Stitch.Seams[0].AmbiguousX > 0);
    }

    [Fact]
    public void Ports_record_the_x_and_the_entry_exit_direction_on_the_cut_line()
    {
        var mask = new Mask(400, 400);
        Circle(mask, 200, 200, 120);

        var sliced = SlicedContourTracer.Trace(mask, new SliceTraceOptions { SliceHeight = 200, Overlap = 32 });

        var ports = sliced.Stitch.Ports;
        Assert.Equal(4, ports.Count);
        Assert.All(ports, p => Assert.Equal(200, p.CutY));
        Assert.Equal(2, ports.Count(p => p.Direction == SeamDirection.Up));
        Assert.Equal(2, ports.Count(p => p.Direction == SeamDirection.Down));

        // طرفي الدايرة على خط القطع على نفس الإكس من الناحيتين
        var xs = ports.Select(p => Math.Round(p.X)).Distinct().OrderBy(x => x).ToList();
        Assert.Equal(2, xs.Count);
        Assert.Equal(xs[0], ports.Where(p => p.Direction == SeamDirection.Up).Min(p => Math.Round(p.X)));
    }

    [Fact]
    public void Slicing_keeps_holes_and_their_owner_shape()
    {
        // إطار كبير بفتحة في النص، والفتحة بتتقطع بين شريحتين
        var mask = new Mask(600, 600);
        Rect(mask, 50, 50, 500, 500);
        for (int y = 180; y < 420; y++)
            for (int x = 180; x < 420; x++)
                mask[x, y] = 0;

        var full = ContourTracer.Trace(mask, 4);
        var sliced = SlicedContourTracer.Trace(mask, new SliceTraceOptions { SliceHeight = 200, Overlap = 32 });

        // الفتحة بتتقطع بين شريحتين، فبترجع من اللحام قطعة لوحدها — التصنيف بيتصحّح بالاحتواء.
        Assert.Equal(full.Count, sliced.PathCount);
        Assert.Equal(mask.CountNonZero(), sliced.InkAreaPx2, 6);
    }
}
