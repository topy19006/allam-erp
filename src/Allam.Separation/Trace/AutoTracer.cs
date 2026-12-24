using Allam.Separation.Analysis;
using Allam.Separation.Colors;
using Allam.Separation.Core;

namespace Allam.Separation.Trace;

public sealed class AutoTraceOptions
{
    /// <summary>أقصى عدد ألوان (شبلونات) في نتيجة التتبع.</summary>
    public int MaxColors { get; set; } = 8;
    public byte AlphaThreshold { get; set; } = 128;
    /// <summary>أي لون أقل من النسبة دي من التصميم بيتحسب حافة وبيتدمج.</summary>
    public double MinColorShare { get; set; } = 0.002;

    public bool RemoveBackground { get; set; } = true;
    public BackgroundOptions Background { get; set; } = new();

    /// <summary>حذف النقط والخطوط الرفيعة الأقل من المقاس ده (مم).</summary>
    public double DespeckleMm { get; set; } = 0.08;
    /// <summary>سد الفتحات الأصغر من المساحة دي (مم²). 0 = ما تسدّش.</summary>
    public double FillHoleMaxMm2 { get; set; } = 2.0;
    /// <summary>أي شكل أصغر من المساحة دي بيتشال (مم²).</summary>
    public double MinShapeAreaMm2 { get; set; } = 0.3;
    /// <summary>دمج الأشكال اللي بينها فراغ أقل من كده (مم) — 0 = من غير دمج.</summary>
    public double MergeGapMm { get; set; } = 0;

    /// <summary>تسامح تبسيط المسار (مم). أكبر = مسارات أقل وأنضف، أصغر = تفاصيل أكتر.</summary>
    public double SimplifyToleranceMm { get; set; } = 0.1;
    public int SmoothIterations { get; set; } = 2;
    /// <summary>الزاوية اللي تحتها النقطة بتتحسب ركن حاد وبيتحفظ زي ما هو.</summary>
    public double CornerAngleDeg { get; set; } = 75;
}

public sealed class TraceResult
{
    public required VectorDocument Document { get; init; }
    /// <summary>الصورة اللي اتتبعت للتتبع بعد إزالة الخلفية.</summary>
    public required PixelBuffer WorkingImage { get; init; }
    public BackgroundRemovalResult? Background { get; init; }
    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();
    public IReadOnlyList<Rgb> Colors => Document.Colors;
    public int ColorCount => Document.Colors.Count;
    public int ShapeCount => Document.ShapeCount;
    public int PathCount => Document.PathCount;
    public double InkAreaMm2 => Document.InkAreaMm2;
}

/// <summary>
/// التتبع التلقائي: صورة ← مسارات فيكتور بلون واحد لكل حبر. الطريق كله:
/// إزالة الخلفية ← تقليل الألوان ← مسك لكل لون ← تنضيف (نقط/فتحات) ← تتبع الحدود ←
/// تبسيط وتنعيم ← مستند فيكتور يقدر محرك الفصل ياخده على طول.
/// </summary>
public static class AutoTracer
{
    public static TraceResult Trace(PixelBuffer image, AutoTraceOptions? options = null)
    {
        options ??= new AutoTraceOptions();
        var notes = new List<string>();

        BackgroundRemovalResult? background = null;
        var working = image;
        if (options.RemoveBackground)
        {
            background = BackgroundRemover.Remove(image, options.Background);
            working = background.Output;
            notes.AddRange(background.Notes);
        }

        var quantized = ColorQuantizer.Quantize(working, options.MaxColors, options.AlphaThreshold, options.MinColorShare);
        if (quantized.Palette.Count == 0)
        {
            notes.Add("مفيش ألوان اتلقطت من الصورة.");
            return new TraceResult
            {
                Document = VectorDocument.Empty(working.WidthMm, working.HeightMm),
                WorkingImage = working,
                Background = background,
                Notes = notes,
            };
        }

        double pxPerMm = working.Dpi / 25.4;
        double mmPerPx = 1.0 / pxPerMm;
        double speckAreaPx = Math.Pow(options.DespeckleMm * pxPerMm, 2);
        double mergePx = options.MergeGapMm * pxPerMm / 2.0;
        double minAreaPx = Math.Max(1, options.MinShapeAreaMm2 * pxPerMm * pxPerMm);
        double holeLimitPx = Math.Max(0, options.FillHoleMaxMm2 * pxPerMm * pxPerMm);

        var shapes = new List<VectorShape>();
        for (int i = 0; i < quantized.Palette.Count; i++)
        {
            var mask = ColorQuantizer.MaskFor(quantized, i);
            if (mergePx > 0) mask = MaskTools.Close(mask, mergePx);
            if (speckAreaPx > 0) MaskTools.RemoveSmallComponents(mask, speckAreaPx);

            var contours = ContourTracer.Trace(mask, minAreaPx);
            if (contours.Count == 0) continue;

            var current = new List<VectorSubPath>();
            foreach (var contour in contours)
            {
                if (!contour.IsHole)
                {
                    if (current.Count > 0) AddShape(shapes, quantized.Palette[i], current, options);
                    current = new List<VectorSubPath>();
                    current.Add(BuildPath(contour, false, mmPerPx, options, minAreaPx));
                }
                else
                {
                    if (current.Count == 0) continue;
                    if (holeLimitPx > 0 && contour.AreaPx2 <= holeLimitPx) continue;
                    current.Add(BuildPath(contour, true, mmPerPx, options, 1));
                }
            }
            if (current.Count > 0) AddShape(shapes, quantized.Palette[i], current, options);
        }

        var document = new VectorDocument
        {
            WidthMm = working.WidthMm,
            HeightMm = working.HeightMm,
            Shapes = shapes,
        };

        notes.Add($"{document.Colors.Count} لون، {document.ShapeCount} شكل، {document.PathCount} مسار، مساحة الحبر {document.InkAreaMm2:0.#} مم².");
        return new TraceResult
        {
            Document = document,
            WorkingImage = working,
            Background = background,
            Notes = notes,
        };
    }

    private static void AddShape(List<VectorShape> shapes, Rgb fill, List<VectorSubPath> contours, AutoTraceOptions options)
    {
        var outer = contours[0];
        if (outer.AreaMm2 < options.MinShapeAreaMm2) return;
        shapes.Add(new VectorShape { Fill = fill, Contours = contours.ToArray() });
    }

    private static VectorSubPath BuildPath(TracedContour contour, bool isHole, double mmPerPx, AutoTraceOptions options, double minAreaPx)
    {
        var scaled = contour.Points.Select(p => new VectorPoint(p.X * mmPerPx, p.Y * mmPerPx)).ToList();
        var simplified = PathSimplifier.Simplify(scaled, options.SimplifyToleranceMm);
        var smoothed = PathSimplifier.Smooth(simplified, options.SmoothIterations, options.CornerAngleDeg);
        return new VectorSubPath
        {
            Points = smoothed,
            IsHole = isHole,
            AreaMm2 = PathSimplifier.Area(smoothed),
        };
    }
}
