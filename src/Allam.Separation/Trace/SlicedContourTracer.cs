using Allam.Separation.Core;

namespace Allam.Separation.Trace;

/// <summary>إعدادات تتبع الشرائح.</summary>
public sealed class SliceTraceOptions
{
    /// <summary>أقصى ارتفاع للشريحة الواحدة بالبكسل.</summary>
    public int SliceHeight { get; set; } = 1024;

    /// <summary>تداخل بين كل شريحتين واللي بعدها — ده اللي بيتحقق بيه اللحام. الافتراضي ٣٢ بكسل.</summary>
    public int Overlap { get; set; } = 32;

    /// <summary>أصغر مساحة مقبولة للشكل بعد اللحام (بالبكسل²). بيتطبّق على النتيجة النهائية مش على قطع الشريحة.</summary>
    public double MinAreaPx { get; set; } = 4;
}

public sealed class SlicedTraceResult
{
    public required IReadOnlyList<TracedContour> Contours { get; init; }
    public required IReadOnlyList<SliceTrace> Slices { get; init; }
    public required StitchResult Stitch { get; init; }

    public int PathCount => Contours.Count;
    public int HoleCount => Contours.Count(c => c.IsHole);
    /// <summary>مساحة الحبر اللي غطّتها الكونتورات (الحدود الخارجية ناقص الفتحات).</summary>
    public double InkAreaPx2 => Contours.Sum(c => c.IsHole ? -c.AreaPx2 : c.AreaPx2);
}

/// <summary>
/// تتبع الماسك على شرائح أفقية ولحام الكونتورات اللي بتتقطع عند حدود الشرائح.
/// <para>
/// كل شريحة بتتتبع بنافذة فيها شريط التراكب من اللي فوقها، والكونتورات بترجع بإحداثيات الصورة
/// الكاملة، وبعدها <see cref="ContourStitcher"/> بيلحمها. منطق التتبع نفسه (<see cref="ContourTracer"/>)
/// وذاكرته ما اتلمسوش: ده غلاف حواليه.
/// </para>
/// </summary>
public static class SlicedContourTracer
{
    public static SlicedTraceResult Trace(Mask mask, SliceTraceOptions? options = null)
    {
        options ??= new SliceTraceOptions();
        int w = mask.Width, h = mask.Height;
        int sliceHeight = options.SliceHeight > 0 ? Math.Min(options.SliceHeight, h) : h;
        int overlap = Math.Clamp(options.Overlap, 0, Math.Max(0, sliceHeight / 2));

        var slices = new List<SliceTrace>();
        int index = 0;
        for (int start = 0; start < h; start += sliceHeight, index++)
        {
            int end = Math.Min(h, start + sliceHeight);
            int traceStart = Math.Max(0, start - overlap);
            var window = Crop(mask, traceStart, end);

            // ١ = من غير فلترة مساحة على مستوى الشريحة: القطعة الصغيرة ممكن تكون جزء من شكل كبير
            var traced = ContourTracer.Trace(window, 1);
            var shifted = new List<TracedContour>(traced.Count);
            foreach (var contour in traced)
            {
                var points = new List<VectorPoint>(contour.Points.Count);
                foreach (var p in contour.Points)
                    points.Add(new VectorPoint(p.X, p.Y + traceStart));
                shifted.Add(new TracedContour(points, contour.IsHole, contour.AreaPx2));
            }

            slices.Add(new SliceTrace
            {
                Index = index,
                OwnedStartY = start,
                OwnedEndY = end,
                Contours = shifted,
            });
        }

        var stitch = new ContourStitcher().Stitch(slices, overlap);
        return new SlicedTraceResult
        {
            Contours = FilterSmall(stitch.Contours, options.MinAreaPx),
            Slices = slices,
            Stitch = stitch,
        };
    }

    /// <summary>قص صفوف [y0, y1) في ماسك جديد بنفس العرض.</summary>
    private static Mask Crop(Mask mask, int y0, int y1)
    {
        int height = y1 - y0;
        var result = new Mask(mask.Width, height);
        for (int y = 0; y < height; y++)
            Buffer.BlockCopy(mask.Data, (y0 + y) * mask.Width, result.Data, y * mask.Width, mask.Width);
        return result;
    }

    /// <summary>فلترة المساحات الصغيرة بعد اللحام: الشكل الصغير بياخد معاه فتحاته.</summary>
    private static List<TracedContour> FilterSmall(IReadOnlyList<TracedContour> contours, double minAreaPx)
    {
        if (minAreaPx <= 0) return new List<TracedContour>(contours);
        var result = new List<TracedContour>(contours.Count);
        bool keep = true;
        foreach (var contour in contours)
        {
            if (!contour.IsHole) keep = contour.AreaPx2 >= minAreaPx;
            if (keep) result.Add(contour);
        }
        return result;
    }
}
