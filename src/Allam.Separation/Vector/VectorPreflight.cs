using Allam.Separation.Core;

namespace Allam.Separation.Vector;

public enum VectorVerdict
{
    /// <summary>شغل مسطّح نضيف — يتفصل على طول.</summary>
    GoodFlatArtwork,

    /// <summary>ينفع بس محتاج تنظيف (ألوان متقاربة أو نص غير محوّل).</summary>
    CleanupRecommended,

    /// <summary>تدرّجات أو صورة نقطية — مش للفصل المسطّح.</summary>
    UseSpotOrCmyk,

    /// <summary>الملف مقروءش.</summary>
    Unavailable,
}

public sealed record PreflightResult(
    VectorVerdict Verdict,
    int ConfidencePercent,
    IReadOnlyList<string> Reasons,
    VectorArt? Art)
{
    public string VerdictLabel => Verdict switch
    {
        VectorVerdict.GoodFlatArtwork => "شغل مسطّح نضيف",
        VectorVerdict.CleanupRecommended => "محتاج تنظيف",
        VectorVerdict.UseSpotOrCmyk => "استخدم سبوت/CMYK",
        _ => "الفحص مش متاح",
    };
}

/// <summary>
/// التقييم المسبق للمتجه قبل الفصل: بيقول للمستخدم الملف ينفع مسطّح ولا محتاج تنظيف
/// ولا يتفصل بطريقة تانية — بنسبة ثقة وأسباب مكتوبة، مش حكم صامت.
/// </summary>
public static class VectorPreflight
{
    public const int TooManyColors = 12;

    public static PreflightResult Analyze(string path)
    {
        try
        {
            return Analyze(SvgVectorReader.Read(path));
        }
        catch (Exception ex)
        {
            return new PreflightResult(VectorVerdict.Unavailable, 0,
                new[] { $"الملف مقروءش: {ex.Message}" }, null);
        }
    }

    public static PreflightResult Analyze(VectorArt art)
    {
        var reasons = new List<string>();
        var confidence = 100;

        if (art.ShapeCount == 0)
        {
            reasons.Add("مفيش أشكال متجهة في الملف");
            return new PreflightResult(VectorVerdict.Unavailable, 0, reasons, art);
        }

        if (art.HasGradients)
        {
            reasons.Add($"فيه {art.GradientCount} تدرّج — التدرّج مش لون مسطّح");
            confidence -= 45;
        }

        if (art.HasRaster)
        {
            reasons.Add($"فيه {art.ImageCount} صورة نقطية جوّه الملف");
            confidence -= 45;
        }

        if (art.HasFilter)
        {
            reasons.Add($"فيه {art.FilterCount} فلتر (ظل/تمويه) — النتيجة مش مسطّحة");
            confidence -= 45;
        }

        if (art.HasGradients || art.HasRaster || art.HasFilter)
            return new PreflightResult(VectorVerdict.UseSpotOrCmyk, Math.Clamp(confidence, 5, 99), reasons, art);

        if (art.HasText)
        {
            reasons.Add($"فيه {art.TextCount} عنصر نص — لازم يتحوّل مسارات قبل الفصل");
            confidence -= 15;
        }

        var nearPairs = NearDuplicatePairs(art, tolerance: 24);
        if (nearPairs > 0)
        {
            reasons.Add($"{nearPairs} زوج ألوان متقارب — التنظيف بيدمجهم");
            confidence -= Math.Min(30, nearPairs * 10);
        }

        if (art.DistinctFills > TooManyColors)
        {
            reasons.Add($"{art.DistinctFills} لون مسطّح — أكتر من {TooManyColors}، التنظيف بيقلّلهم");
            confidence -= Math.Min(25, (art.DistinctFills - TooManyColors) * 3);
        }

        if (art.HasClip)
        {
            reasons.Add($"فيه {art.ClipCount} قص/قناع — بيتحوّل شكل عادي");
            confidence -= 5;
        }

        if (art.DistinctFills < 2)
        {
            reasons.Add($"لون واحد بس ({art.DistinctFills}) — مش محتاج فصل");
            confidence -= 20;
        }

        var verdict = reasons.Count == 0 || (nearPairs == 0 && !art.HasText && !art.HasClip &&
                                            art.DistinctFills <= TooManyColors)
            ? VectorVerdict.GoodFlatArtwork
            : VectorVerdict.CleanupRecommended;

        if (verdict == VectorVerdict.GoodFlatArtwork)
            reasons.Add($"{art.DistinctFills} لون مسطّح على {art.ShapeCount} شكل — جاهز");

        return new PreflightResult(verdict, Math.Clamp(confidence, 5, 99), reasons, art);
    }

    /// <summary>عدد أزواج الألوان اللي الفرق بينها أقل من التوليرانس (مسافة RGB).</summary>
    public static int NearDuplicatePairs(VectorArt art, double tolerance)
    {
        var pairs = 0;
        for (var i = 0; i < art.Fills.Count; i++)
            for (var j = i + 1; j < art.Fills.Count; j++)
                if (Distance(art.Fills[i].Color, art.Fills[j].Color) <= tolerance) pairs++;
        return pairs;
    }

    public static double Distance(Rgb a, Rgb b)
    {
        var dr = a.R - b.R;
        var dg = a.G - b.G;
        var db = a.B - b.B;
        return Math.Sqrt(dr * dr + dg * dg + db * db);
    }
}
