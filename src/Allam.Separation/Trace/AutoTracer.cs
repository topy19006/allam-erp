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

    /// <summary>ميزانية الذاكرة بالميجابايت لمسار الصور الكبيرة. 0 = تتقرأ من المتاح في الجهاز.</summary>
    public int MemoryBudgetMb { get; set; }

    /// <summary>فوق المقاس ده (بكسل) بنستخدم مسار الذاكرة المحدودة: من غير إزالة خلفية ولا
    /// كشف خطوط، وپاليت من عيّنة، وماسك لكل لون على الطاير.</summary>
    public long LargeImagePixels { get; set; } = 24_000_000;

    /// <summary>
    /// ترتيب محمد: **الفيكتور الأول وبعدها إزالة الخلفية**. لما يكون مفتوح، الصورة كلها
    /// بتتحول لمسارات الأول، وبعدها بيتشال شكل الخلفية (اللي بيلامس حدود الصورة ولونه لون
    /// الخلفية) من المسارات نفسها — مش من الصورة النقطية.
    /// </summary>
    public bool VectorFirst { get; set; } = true;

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

    /// <summary>يقفل الفتحات والفواصل الرفيعة بـclosing بالـreconstruction (من غير تدوير الزوايا).</summary>
    public bool CloseGapsByReconstruction { get; set; }
    /// <summary>أقصى عرض فتحة تتقفل بالـreconstruction (مم) — الافتراضي ٠.١٥ (نص بكسل عند ٣٠٠).</summary>
    public double CloseGapMm { get; set; } = 0.15;

    /// <summary>تركيب منحنيات بيزيه على الحدود (مم). 0 = مقفول (تبسيط مضلع زي الأول).</summary>
    public double CurveFitToleranceMm { get; set; }

    /// <summary>حد أدنى لعرض الخط (مم) — الخطوط الأرفع بتتخن لحد العرض ده. 0 = مقفول.</summary>
    public double MinStrokeMm { get; set; }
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

        long budgetBytes = options.MemoryBudgetMb > 0
            ? options.MemoryBudgetMb * 1024L * 1024L
            : GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        // ٢٠ بايت/بكسل تقدير محافظ لمسار الذاكرة المحدودة (صورة + خريطة لون + ماسك + زيارة)
        long pixelBudget = budgetBytes > 0 ? (long)(budgetBytes / 20) : options.LargeImagePixels;
        long largeThreshold = Math.Min(options.LargeImagePixels, pixelBudget);
        bool largeImage = (long)image.Width * image.Height > largeThreshold;
        BackgroundRemovalResult? background = null;
        var working = image;
        bool vectorFirst = options.VectorFirst && options.RemoveBackground;
        if (largeImage && options.RemoveBackground)
        {
            notes.Add($"صورة كبيرة ({(long)image.Width * image.Height / 1_000_000} مليون بكسل) — اتخطّت إزالة الخلفية عشان الذاكرة تفضل محدودة. لو محتاجها، قصّ الصورة أو شغّلها على نسخة أصغر.");
        }
        bool lineArt = false;
        double thinFraction = 0, meanStrokeMm = 0;

        if (options.RemoveBackground && !largeImage && !vectorFirst)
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
            // الفيكتور الأول: كشف الخطوط الرفيعة محتاج مقدمة الصورة، فبنعمل مسح خفيف
            // لإزالة الخلفية للكشف بس (المخرجات نفسها بتتشال من المسارات)
            var probe = options.LineArt == LineArtMode.Off || largeImage
                ? null
                : BackgroundRemover.Remove(image, WithoutIslandRemoval(options.Background));
            (lineArt, thinFraction, meanStrokeMm) = DetectLineArt(probe, image, options.LineArt);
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

        QuantizedImage? quantized = null;
        IReadOnlyList<Rgb> palette;
        if (largeImage)
        {
            // الپاليت من نسخة مصغّرة — من غير مصفوفة فهرس بحجم الصورة
            var small = Downsample(working, 1_000_000);
            palette = ColorQuantizer.PaletteFromSamples(small, maxColors, options.AlphaThreshold, options.MinColorShare);
        }
        else
        {
            // مرور واحد: التعيين بيتحسب مرة واحدة ويتخزن بايت/بكسل، وكل لون بياخد ماسكه
            // من نفس الخريطة بدل ما يحسب ألوان تاني على الصورة كاملة.
            quantized = ColorQuantizer.Quantize(working, maxColors, options.AlphaThreshold,
                options.MinColorShare, IndexStorage.Byte);
            palette = quantized.Palette;
        }
        if (palette.Count == 0)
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

        byte[]? indexMap = quantized?.IndexMap
            ?? (largeImage ? ColorQuantizer.BuildIndexMap(working, palette, options.AlphaThreshold) : null);
        Mask? sharedMask = indexMap is not null ? new Mask(working.Width, working.Height) : null;
        var shapes = new List<VectorShape>();
        for (int i = 0; i < palette.Count; i++)
        {
            Mask mask;
            if (indexMap is not null && sharedMask is not null)
            {
                ColorQuantizer.FillMaskFromIndexMap(indexMap, i, sharedMask);
                mask = sharedMask;
            }
            else
            {
                mask = ColorQuantizer.MaskFor(quantized!, i);
            }
            if (options.CloseGapsByReconstruction && options.CloseGapMm > 0)
                mask = Masks.Reconstruction.CloseByReconstruction(mask, options.CloseGapMm * pxPerMm);
            if (options.MinStrokeMm > 0)
                mask = Masks.Reconstruction.EnforceMinimumStroke(mask, options.MinStrokeMm, working.Dpi);
            if (mergePx > 0) mask = MaskTools.Close(mask, mergePx);
            if (speckAreaPx > 0) MaskTools.RemoveSmallComponents(mask, speckAreaPx);

            var contours = ContourTracer.Trace(mask, minAreaPx);
            if (contours.Count == 0) continue;

            var current = new List<VectorSubPath>();
            foreach (var contour in contours)
            {
                if (!contour.IsHole)
                {
                    if (current.Count > 0) AddShape(shapes, palette[i], current, options, minShapeAreaMm2);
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
            if (current.Count > 0) AddShape(shapes, palette[i], current, options, minShapeAreaMm2);
        }

        if (vectorFirst)
        {
            int removed = RemoveBackgroundShapes(shapes, image, options.Background, notes);
            if (removed > 0)
                notes.Add($"اتشال {removed} شكل خلفية من المسارات (الفيكتور الأول، وبعدها إزالة الخلفية).");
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

    /// <summary>
    /// إزالة الخلفية على مستوى المسارات: الشكل اللي بيلامس حدود الصورة ولونه قريب من لون
    /// خلفية الصورة بيتشال، والفتحات اللي جوّاه بتتشال معاه.
    /// </summary>
    private static int RemoveBackgroundShapes(
        List<VectorShape> shapes, PixelBuffer image, BackgroundOptions options, List<string> notes)
    {
        var detected = options.SampleColor ?? BackgroundRemover.DetectSolidBackground(image, options.BorderSamplePercent, 0.35);
        if (detected is not { } backgroundColour) return 0;

        double widthMm = image.WidthMm, heightMm = image.HeightMm;
        double toleranceMm = 0.5;
        int removed = 0;

        for (int i = shapes.Count - 1; i >= 0; i--)
        {
            var shape = shapes[i];
            if (ColorMath.DeltaE(shape.Fill, backgroundColour) > options.ToleranceDeltaE) continue;

            bool touchesBorder = shape.Outer.Points.Any(p =>
                p.X <= toleranceMm || p.Y <= toleranceMm || p.X >= widthMm - toleranceMm || p.Y >= heightMm - toleranceMm);
            if (!touchesBorder) continue;

            shapes.RemoveAt(i);
            removed++;
        }
        return removed;
    }

    /// <summary>نسخة مصغّرة (أقرب بكسل) لاستخراج الپاليت من غير ما نحمل الصورة كلها.</summary>
    private static PixelBuffer Downsample(PixelBuffer image, int maxPixels)
    {
        long total = (long)image.Width * image.Height;
        if (total <= maxPixels) return image;
        double factor = Math.Sqrt((double)total / maxPixels);
        int w = Math.Max(1, (int)(image.Width / factor));
        int h = Math.Max(1, (int)(image.Height / factor));
        var result = new PixelBuffer(w, h, image.Dpi / factor);
        for (int y = 0; y < h; y++)
        {
            int sy = Math.Min(image.Height - 1, (int)(y * factor));
            for (int x = 0; x < w; x++)
            {
                int sx = Math.Min(image.Width - 1, (int)(x * factor));
                int si = image.Offset(sx, sy);
                int di = result.Offset(x, y);
                Buffer.BlockCopy(image.Data, si, result.Data, di, 4);
            }
        }
        return result;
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
        if (options.CurveFitToleranceMm > 0 && smoothed.Count >= 4)
            smoothed = BezierFitter.FitToPolyline(smoothed, options.CurveFitToleranceMm,
                Math.Max(options.CurveFitToleranceMm * 0.5, 0.02), closed: true);
        return new VectorSubPath
        {
            Points = smoothed,
            IsHole = isHole,
            AreaMm2 = PathSimplifier.Area(smoothed),
        };
    }
}
