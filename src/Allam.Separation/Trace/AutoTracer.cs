using Allam.Separation.Analysis;
using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Masks;

namespace Allam.Separation.Trace;

public sealed class AutoTraceOptions
{
    /// <summary>أقصى عدد ألوان (شبلونات) في نتيجة التتبع.</summary>
    public int MaxColors { get; set; } = 8;
    public byte AlphaThreshold { get; set; } = 128;
    /// <summary>أي لون أقل من النسبة دي من التصميم بيتحسب حافة وبيتدمج.</summary>
    public double MinColorShare { get; set; } = 0.002;

    /// <summary>يكشف التدرّج اللوني ويحذّر إن التصميم محتاج سيم بروسيس.</summary>
    public bool DetectGradient { get; set; } = true;

    /// <summary>وضع الخطوط الرفيعة: Auto يكتشفه لوحده من سُمك الخطوط.</summary>
    public LineArtMode LineArt { get; set; } = LineArtMode.Auto;

    public bool RemoveBackground { get; set; } = true;
    public BackgroundOptions Background { get; set; } = new();

    /// <summary>حذف النقط والخطوط الرفيعة الأقل من المقاس ده (مم).</summary>
    public double DespeckleMm { get; set; } = 0.08;
    /// <summary>سد الفتحات الأصغر من المساحة دي (مم²). 0 = ما تسدّش.</summary>
    public double FillHoleMaxMm2 { get; set; } = 2.0;
    /// <summary>أي شكل أصغر من المساحة دي بيتشال (مم²).</summary>
    public double MinShapeAreaMm2 { get; set; } = 0.3;
    /// <summary>في وضع الخطوط الرفيعة: أصغر مساحة تقبلها للخط (مم²) — بتشيل نويز الصورة.</summary>
    public double LineArtMinStrokeMm2 { get; set; } = 0.05;
    /// <summary>دمج الأشكال اللي بينها فراغ أقل من كده (مم) — 0 = من غير دمج.</summary>
    public double MergeGapMm { get; set; } = 0;

    /// <summary>تسامح تبسيط المسار (مم). أكبر = مسارات أقل وأنضف، أصغر = تفاصيل أكتر.</summary>
    public double SimplifyToleranceMm { get; set; } = 0.1;
    public int SmoothIterations { get; set; } = 2;
    /// <summary>الزاوية اللي تحتها النقطة بتتحسب ركن حاد وبيتحفظ زي ما هو.</summary>
    public double CornerAngleDeg { get; set; } = 75;
}

/// <summary>وضع الخطوط الرفيعة (line art): الخطوط والحروف الرفيعة بتتشال مع النقط لو مشغّلناهوش.</summary>
public enum LineArtMode
{
    /// <summary>يكتشف لوحده من سُمك الخطوط في التصميم.</summary>
    Auto,
    /// <summary>مفتوح دايمًا.</summary>
    On,
    /// <summary>مقفول دايمًا (شغل مساحات سادة).</summary>
    Off,
}

public sealed class TraceResult
{
    public required VectorDocument Document { get; init; }
    /// <summary>الصورة اللي اتتبعت للتتبع بعد إزالة الخلفية.</summary>
    public required PixelBuffer WorkingImage { get; init; }
    public BackgroundRemovalResult? Background { get; init; }
    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();
    /// <summary>اتكشف إن التصميم خطوط رفيعة (line art) واتظبطت إعداداته على كده.</summary>
    public bool LineArtDetected { get; init; }
    /// <summary>نسبة بكسلات الحبر اللي سُمكها ≤ ١.٥ بكسل — أساس كشف الـline art.</summary>
    public double ThinStrokeFraction { get; init; }
    /// <summary>متوسط سُمك الحبر (مم) — للمعلومة والتشخيص.</summary>
    public double MeanStrokeMm { get; init; }
    /// <summary>إزالة الجزر اتلغت تلقائيًا لأن التصميم خطوط رفيعة.</summary>
    public bool IslandRemovalSuppressed { get; init; }
    /// <summary>تحليل التدرّج اللوني للتصميم (لو DetectGradient مفتوح).</summary>
    public GradientReport? Gradient { get; init; }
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
        bool lineArt = false;
        double thinFraction = 0, meanStrokeMm = 0;

        if (options.RemoveBackground)
        {
            // الخطوط الرفيعة لازم تتشاف قبل ما فلترة الجزر تشيلها، فبنشيل الجزر مؤقتًا
            var probe = options.LineArt == LineArtMode.Off ? options.Background : WithoutIslandRemoval(options.Background);
            background = BackgroundRemover.Remove(image, probe);
            (lineArt, thinFraction, meanStrokeMm) = DetectLineArt(background, image, options.LineArt);

            // مش خطوط رفيعة؟ نعيد الإزالة بإعدادات المستخدم بالظبط (بفلترة الجزر)
            if (!lineArt && options.LineArt != LineArtMode.Off && options.Background.RemoveIslands)
                background = BackgroundRemover.Remove(image, options.Background);

            working = background.Output;
            notes.AddRange(background.Notes);
        }
        else
        {
            (lineArt, thinFraction, meanStrokeMm) = DetectLineArt(null, image, options.LineArt);
        }

        if (lineArt)
        {
            notes.Add($"وضع الخطوط الرفيعة: {thinFraction:P0} من الحبر سُمكه ≤ ١.٥ بكسل (متوسط {meanStrokeMm:0.##} مم) — إزالة الجزر اتلغت، وحد المساحة ٠.٠١ مم²، ومن غير despeckle، وأقصى {Math.Min(options.MaxColors, 3)} ألوان.");
        }

        int maxColors = lineArt ? Math.Min(options.MaxColors, 3) : options.MaxColors;
        GradientReport? gradient = options.DetectGradient ? GradientDetector.Analyze(image, options.AlphaThreshold) : null;
        if (gradient is not null)
        {
            notes.AddRange(gradient.Notes);
            if (gradient.HasGradient) notes.Add(gradient.Message);
        }

        var quantized = ColorQuantizer.Quantize(working, maxColors, options.AlphaThreshold, options.MinColorShare);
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
        double despeckleMm = lineArt ? 0 : options.DespeckleMm;
        double speckAreaPx = Math.Pow(despeckleMm * pxPerMm, 2);
        double minShapeAreaMm2 = lineArt ? Math.Min(options.MinShapeAreaMm2, 0.01) : options.MinShapeAreaMm2;
        double fillHoleMaxMm2 = lineArt ? 0 : options.FillHoleMaxMm2;
        double mergePx = options.MergeGapMm * pxPerMm / 2.0;
        double minAreaPx = Math.Max(1, minShapeAreaMm2 * pxPerMm * pxPerMm);
        double holeLimitPx = Math.Max(0, fillHoleMaxMm2 * pxPerMm * pxPerMm);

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
                    if (current.Count > 0) AddShape(shapes, quantized.Palette[i], current, options, minShapeAreaMm2);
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
            if (current.Count > 0) AddShape(shapes, quantized.Palette[i], current, options, minShapeAreaMm2);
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
            LineArtDetected = lineArt,
            Gradient = gradient,
            ThinStrokeFraction = thinFraction,
            MeanStrokeMm = meanStrokeMm,
            IslandRemovalSuppressed = lineArt && options.RemoveBackground && options.Background.RemoveIslands,
        };
    }

    /// <summary>إعدادات إزالة الخلفية من غير فلترة الجزر (عشان الخطوط الرفيعة تتشاف).</summary>
    private static BackgroundOptions WithoutIslandRemoval(BackgroundOptions source)
    {
        var clone = source.Clone();
        clone.RemoveIslands = false;
        return clone;
    }

    /// <summary>
    /// كشف الخطوط الرفيعة توزيعيًا: نسبة بكسلات الحبر اللي سُمكها ≤ ١.٥ بكسل.
    /// المتوسط لوحده ما ينفعش لأن صورة فيها خطوط رفيعة وبقع كبيرة بيطلع متوسط سميك.
    /// </summary>
    private static (bool LineArt, double ThinFraction, double MeanStrokeMm) DetectLineArt(
        BackgroundRemovalResult? background, PixelBuffer image, LineArtMode mode)
    {
        if (mode == LineArtMode.Off) return (false, 0, 0);
        if (mode == LineArtMode.On) return (true, 1, 0);

        var foreground = background?.Foreground ?? Mask.FromPredicate(image.Width, image.Height,
            (x, y) => image.GetAlpha(x, y) >= 128 ? (byte)255 : (byte)0);
        if (foreground.IsEmpty) return (false, 0, 0);

        var dist = DistanceTransform.DistanceToBackground(foreground);
        long pixels = 0, thin = 0;
        double sum = 0;
        for (int i = 0; i < dist.Length; i++)
        {
            if (foreground.Data[i] == 0) continue;
            pixels++;
            sum += 2 * dist[i];
            if (dist[i] <= 1.5f) thin++;
        }
        if (pixels == 0) return (false, 0, 0);

        double thinFraction = (double)thin / pixels;
        double meanStrokeMm = sum / pixels / (image.Dpi / 25.4);
        return (thinFraction >= 0.3, thinFraction, meanStrokeMm);
    }

    private static void AddShape(List<VectorShape> shapes, Rgb fill, List<VectorSubPath> contours, AutoTraceOptions options, double minShapeAreaMm2)
    {
        var outer = contours[0];
        if (outer.AreaMm2 < minShapeAreaMm2) return;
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
