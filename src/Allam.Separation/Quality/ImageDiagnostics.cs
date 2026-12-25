using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Separation;

namespace Allam.Separation.Quality;

/// <summary>نوع التصميم كما يقراه المحرك من البكسلات — بيحدد الإعدادات قبل الفصل.</summary>
public enum DesignKind
{
    /// <summary>مش عارفين نصنّفه — بنمشي على الإعدادات العادية.</summary>
    Unknown,
    /// <summary>نص أو لوجو حروف: أشكال صغيرة، ألوان قليلة، أسود غالب.</summary>
    Text,
    /// <summary>لوجو/شعار: مساحات مليانة وألوان قليلة.</summary>
    Logo,
    /// <summary>صورة أو رسم فيه تدرّج: ألوان كتير ومساحات ناعمة.</summary>
    Photo,
    /// <summary>رسم خطي: خطوط رفيعة على أرضية فاضية.</summary>
    LineArt,
}

/// <summary>
/// قراية التصميم قبل الفصل: الدقة الحقيقية على مقاس الطباعة، نوع التصميم، وعدد الألوان
/// المتوقع. الهدف إن المحرك يقول للمستخدم المشكلة قبل ما يطبع، مش بعد ما يحرق الشبلونة.
/// </summary>
public sealed class ImageDiagnostics
{
    public required DesignKind Kind { get; init; }
    public required string KindLabel { get; init; }
    /// <summary>الدقة الفعلية لو اطبع التصميم على مقاس الطباعة المطلوب.</summary>
    public required double EffectiveDpi { get; init; }
    public required double PrintWidthMm { get; init; }
    public required double PrintHeightMm { get; init; }
    /// <summary>أقل من الحد المقبول — الأفلام هتطلع خشنة.</summary>
    public required bool LowResolution { get; init; }
    /// <summary>عدد الألوان المتوقع في التصميم (تقريبي من عيّنة).</summary>
    public required int EstimatedColors { get; init; }
    public required double EdgeDensity { get; init; }
    public required double FlatShare { get; init; }
    public required double UniqueColorShare { get; init; }
    public required double MeanChroma { get; init; }
    public required double DarkShare { get; init; }
    /// <summary>تحذير الدقة بصيغة المستخدم، أو null لو الدقة كافية.</summary>
    public string? ResolutionWarning { get; init; }
    /// <summary>كل الملاحظات اللي تظهر في الشاشة، بالعربي.</summary>
    public required IReadOnlyList<string> Findings { get; init; }

    public static ImageDiagnostics Analyze(PixelBuffer source, SeparationOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        var quality = options?.Quality ?? new QualityOptions();

        // مقاس الطباعة: لو التصميم أكبر من مقاس الطباعة المفترض، بنقيس على مقاسه هو.
        // ولما الشاشة ما تبعتش مقاس (صفر = مش محدد)، بنقيس على مقاس المطبعة الافتراضي ٢٨٠ مم
        // عشان تحذير الدقة يفضل شغال بدل ما يختفي بصمت.
        const double defaultPrintWidthMm = 280d;
        double requestedWidthMm = quality.PrintWidthMm > 0 ? quality.PrintWidthMm : defaultPrintWidthMm;
        double printWidthMm = Math.Max(requestedWidthMm, source.WidthMm);
        double printHeightMm = printWidthMm * source.Height / source.Width;
        double effectiveDpi = source.Width / (printWidthMm / 25.4);
        bool lowResolution = effectiveDpi < quality.MinPrintDpi;

        var features = MeasureFeatures(source);
        var kind = Classify(features, out var kindLabel);

        var findings = new List<string>();
        string? resolutionWarning = null;
        if (lowResolution)
        {
            resolutionWarning = $"الصورة دي {effectiveDpi:0} DPI — الحروف الرفيعة هتطلع مشرشرة على الشبلونة، والأفلام هتطلع خشنة. الأصل الأعلى أحسن.";
            findings.Add(resolutionWarning);
            findings.Add($"المقاس المطلوب {printWidthMm:0}×{printHeightMm:0} مم على {source.Width}×{source.Height} بكسل. " +
                         $"المطلوب {quality.MinPrintDpi:0} DPI على الأقل ({printWidthMm / 25.4 * quality.MinPrintDpi:0} بكسل عرض).");
        }

        findings.Add($"نوع التصميم: {kindLabel} (حواف {features.EdgeDensity:P0}، مساحات مليانة {features.FlatShare:P0}، " +
                     $"{features.EstimatedColors} لون تقريبًا).");

        var suggestion = SuggestFor(kind);
        if (suggestion is not null) findings.Add(suggestion);

        return new ImageDiagnostics
        {
            Kind = kind,
            KindLabel = kindLabel,
            EffectiveDpi = Math.Round(effectiveDpi, 1),
            PrintWidthMm = Math.Round(printWidthMm, 1),
            PrintHeightMm = Math.Round(printHeightMm, 1),
            LowResolution = lowResolution,
            EstimatedColors = features.EstimatedColors,
            EdgeDensity = Math.Round(features.EdgeDensity, 4),
            FlatShare = Math.Round(features.FlatShare, 4),
            UniqueColorShare = Math.Round(features.UniqueColorShare, 4),
            MeanChroma = Math.Round(features.MeanChroma, 4),
            DarkShare = Math.Round(features.DarkShare, 4),
            ResolutionWarning = resolutionWarning,
            Findings = findings,
        };
    }

    /// <summary>التحذير الجاهز للعرض في أول الشاشة (لو الدقة وحشة) أو ملخص قصير.</summary>
    public string Headline => ResolutionWarning ?? $"الدقة كافية ({EffectiveDpi:0} DPI على {PrintWidthMm:0} مم) — {KindLabel}.";

    /// <summary>الإعداد المقترح حسب نوع التصميم — بيتطبق في إعادة المحاولة لو الدرجة وطيت.</summary>
    public static string? SuggestFor(DesignKind kind) => kind switch
    {
        DesignKind.Text => "نص: بنثبّت الأسود كشبلونة لوحده وبنشدّ دمج النقط الصغيرة.",
        DesignKind.Logo => "لوجو: ألوان مليانة، الهافتون بيتقفل على المساحات الكبيرة.",
        DesignKind.Photo => "صورة: محتاجة سيم بروسيس (هافتون) وعدد ألوان أعلى — بلاش تدمج بقوة.",
        DesignKind.LineArt => "رسم خطي: الخطوط الرفيعة بتتكسر في التنضيف — التسميك الخفيف بيساعد.",
        _ => null,
    };

    private readonly record struct Features(
        double EdgeDensity, double FlatShare, double UniqueColorShare, double MeanChroma,
        double DarkShare, int EstimatedColors);

    private static Features MeasureFeatures(PixelBuffer source)
    {
        int w = source.Width, h = source.Height;
        int stride = Math.Max(1, (int)Math.Sqrt(w * (double)h / 40_000.0));

        var buckets = new HashSet<int>();
        long samples = 0, edges = 0, flats = 0, dark = 0, opaque = 0;
        double chromaSum = 0;

        for (int y = 0; y < h - 1; y += stride)
            for (int x = 0; x < w - 1; x += stride)
            {
                samples++;
                if (source.GetAlpha(x, y) < 8) continue;
                opaque++;

                var c = source.GetRgb(x, y);
                var right = source.GetRgb(x + 1, y);
                var down = source.GetRgb(x, y + 1);

                double chroma = (Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B))) / 255.0;
                chromaSum += chroma;
                if (c.Luminance < 0.25) dark++;

                int key = ((c.R >> 3) << 10) | ((c.G >> 3) << 5) | (c.B >> 3);
                buckets.Add(key);

                double edgeRight = ColorMath.DeltaE76(ColorMath.ToLab(c), ColorMath.ToLab(right));
                double edgeDown = ColorMath.DeltaE76(ColorMath.ToLab(c), ColorMath.ToLab(down));
                if (edgeRight > 12 || edgeDown > 12) edges++;

                bool flat = true;
                if (x > 0)
                {
                    var left = source.GetRgb(x - 1, y);
                    if (ColorMath.DeltaE76(ColorMath.ToLab(c), ColorMath.ToLab(left)) > 4) flat = false;
                }
                if (flat && y > 0)
                {
                    var up = source.GetRgb(x, y - 1);
                    if (ColorMath.DeltaE76(ColorMath.ToLab(c), ColorMath.ToLab(up)) > 4) flat = false;
                }
                if (flat && edgeRight > 4) flat = false;
                if (flat && edgeDown > 4) flat = false;
                if (flat) flats++;
            }

        if (opaque == 0) opaque = 1;
        double edgeDensity = edges / (double)opaque;
        double flatShare = flats / (double)opaque;
        double uniqueShare = buckets.Count / (double)Math.Max(1, Math.Min(opaque, 32768));
        double meanChroma = chromaSum / opaque;
        double darkShare = dark / (double)opaque;

        int estimatedColors = Math.Min(buckets.Count, 64);
        return new Features(edgeDensity, flatShare, uniqueShare, meanChroma, darkShare, estimatedColors);
    }

    private static DesignKind Classify(in Features f, out string label)
    {
        // صورة/تدرّج: حواف كتير ومساحات ناعمة — التدرّج بيكسر الحواف في كل حتة.
        if (f.EdgeDensity >= 0.20 && f.FlatShare <= 0.55)
        {
            label = "صورة/تدرّج";
            return DesignKind.Photo;
        }

        // رسم خطي: خطوط رفيعة على أرضية فاضية — حواف عالية، تغطية غامقة قليلة، لون واحد.
        if (f.FlatShare > 0.6 && f.DarkShare is > 0.01 and < 0.12 && f.EdgeDensity > 0.05 && f.MeanChroma < 0.18)
        {
            label = "رسم خطي";
            return DesignKind.LineArt;
        }

        // نص: أسود/غامق غالب على أرضية فاضية، ألوان قليلة.
        if (f.FlatShare > 0.55 && f.DarkShare >= 0.12 && f.MeanChroma < 0.25)
        {
            label = "نص/حروف";
            return DesignKind.Text;
        }

        // لوجو: مساحات مليانة وألوان قليلة.
        if (f.FlatShare > 0.6 && f.EstimatedColors <= 24)
        {
            label = "لوجو/شعار";
            return DesignKind.Logo;
        }

        label = "تصميم مختلط";
        return DesignKind.Unknown;
    }
}
