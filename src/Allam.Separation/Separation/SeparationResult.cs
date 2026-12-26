using Allam.Separation.Core;
using Allam.Separation.Cost;
using Allam.Separation.Halftone;
using Allam.Separation.Layout;
using Allam.Separation.Quality;

namespace Allam.Separation.Separation;

public sealed record AngleAdjustment(string Channel, double Original, double Applied);

public sealed class SeparationResult
{
    public required IReadOnlyList<SeparationChannel> Channels { get; init; }
    public required FilmLayout Layout { get; init; }
    public required SeparationOptions Options { get; init; }
    public required PreflightReport Preflight { get; init; }
    public required IReadOnlyList<SeparationWarning> Warnings { get; set; }
    public required InkEstimate Ink { get; init; }
    public required int DesignWidthPx { get; init; }
    public required int DesignHeightPx { get; init; }
    public required double Dpi { get; init; }

    public IEnumerable<MoireWarning> MoireWarnings =>
        MoireAnalyzer.Check(Channels.Where(c => c.Style != HalftoneStyle.Solid && c.Kind != ChannelKind.Underbase)
            .Select(c => (c.Name, c.AngleDegrees)));

    /// <summary>Angles the engine moved away from the guide value, so the screen can show
    /// "yellow 0 → 0, pink 15 → 30".</summary>
    public IReadOnlyList<AngleAdjustment> AngleAdjustments { get; init; } = Array.Empty<AngleAdjustment>();

    /// <summary>
    /// تقييم الفصل الذاتي: درجة ٠–١٠٠ لكل شبلونة وللفصل كله، ومشاكل محددة بالعربي.
    /// null لو التقييم مقفول من الإعدادات.
    /// </summary>
    public SeparationQualityReport? Quality { get; set; }

    /// <summary>قراية التصميم قبل الفصل: الدقة الحقيقية على مقاس الطباعة ونوع التصميم.</summary>
    public ImageDiagnostics? Diagnostics { get; init; }

    /// <summary>
    /// الصورة اللي الفصل اتنفذ عليها فعلًا (بعد إزالة الخلفية لو كانت شغالة). التقييم
    /// الذاتي بيقيس عليها — مش على الملف الأصلي اللي لسه فيه الخلفية.
    /// </summary>
    public PixelBuffer? AnalyzedSource { get; init; }

    /// <summary>
    /// تقرير الهافتون لكل شبلونة: الدرجات اللي هتتطبع فعلًا، وأقل نقطة وأكبر نقطة، والمساحات
    /// اللي هتضيع، والمنحنى اللي المستخدم بيشوفه قبل الطباعة.
    /// </summary>
    public IReadOnlyList<HalftoneChannelReport> Halftone { get; init; } = Array.Empty<HalftoneChannelReport>();

    /// <summary>استهلاك الذاكرة الفعلي للجلسة دي من العدّاد الداخلي — للعرض والتشخيص.</summary>
    public MemoryBudgetUsage? Memory { get; init; }

    /// <summary>التحبير تحت الحروف: المطلوب والفعلي وهل الطلب كان أقل من بكسل على دقة الطباعة.</summary>
    public TrapOutcome Trap { get; init; } = TrapOutcome.None;

    public SeparationChannel? Underbase => Channels.FirstOrDefault(c => c.Kind == ChannelKind.Underbase);

    public SeparationChannel? ByName(string name) =>
        Channels.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
}
