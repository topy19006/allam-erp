namespace Allam.Separation.Trace;

/// <summary>اتجاه الكونتور عند طرف خط القطع — الاتجاه اللي الكونتور ماشي فيه ساعتها.</summary>
public enum SeamDirection
{
    /// <summary>نازل: الشكل بيكمل تحت خط القطع (في الشريحة اللي بعدها).</summary>
    Down,
    /// <summary>طالع: الشكل بيكمل فوق خط القطع (في الشريحة اللي فاتت).</summary>
    Up,
}

/// <summary>
/// طرف كونتور اتسجّل عند خط قطع: الإكس اللي الطرف واقف عنده + اتجاه الدخول/الخروج.
/// </summary>
public readonly record struct SlicePort(
    int SliceIndex,
    int ContourIndex,
    int CutY,
    double X,
    SeamDirection Direction,
    bool IsHole);

/// <summary>
/// شريحة معالجة: الصفوف اللي الشريحة «بتمتلكها» (من غير التراكب) + الكونتورات اللي اتتبعتت
/// في نافذتها. الكونتورات بإحداثيات الصورة الكاملة عشان اللحام ما يحتاجش إزاحة.
/// </summary>
public sealed class SliceTrace
{
    public required int Index { get; init; }
    /// <summary>أول صف بتمتلكه الشريحة (شامل) — ده خط القطع اللي فوقها.</summary>
    public required int OwnedStartY { get; init; }
    /// <summary>آخر صف بتمتلكه الشريحة + ١ (غير شامل) — ده خط القطع اللي تحتها.</summary>
    public required int OwnedEndY { get; init; }
    /// <summary>الكونتورات المتتبعة في نافذة الشريحة (بما فيها صفوف التراكب).</summary>
    public required IReadOnlyList<TracedContour> Contours { get; init; }
}

/// <summary>تقرير لحام خط قطع واحد: كام طرف فوق، كام تحت، وكام لحام اتعمل.</summary>
public sealed class SeamReport
{
    public int CutY { get; init; }
    public int EndsFromAbove { get; init; }
    public int EndsFromBelow { get; init; }
    /// <summary>عدد اللحامات اللي وصلت طرف فوق بطرف تحت (أو طرف بنفسه لما الشكل يخلص عند الخط).</summary>
    public int Joins { get; init; }
    /// <summary>أطراف اتقفلت لوحدها لأن الشكل بيخلص عند خط القطع فعلًا.</summary>
    public int SealedEnds { get; init; }
    /// <summary>أطراف كتير على نفس الإكس — اتحادت بالترتيب.</summary>
    public int AmbiguousX { get; init; }
    /// <summary>أقل تطابق بين شريحتين في شريط التراكب (١ = متطابق تمامًا).</summary>
    public double MinAgreement { get; init; } = 1;
    public double MeanAgreement { get; init; } = 1;
}

/// <summary>نتيجة اللحام: كونتورات كاملة + سجل الأطراف + تقرير كل خط قطع.</summary>
public sealed class StitchResult
{
    public required IReadOnlyList<TracedContour> Contours { get; init; }
    public required IReadOnlyList<SlicePort> Ports { get; init; }
    public required IReadOnlyList<SeamReport> Seams { get; init; }
    public required IReadOnlyList<string> Notes { get; init; }

    public int JoinCount => Seams.Sum(s => s.Joins);
    public int PortCount => Ports.Count;
    /// <summary>أقل تطابق في شريط التراكب على كل الخطوط — بوابة الجودة.</summary>
    public double WorstAgreement => Seams.Count == 0 ? 1 : Seams.Min(s => s.MinAgreement);
}
