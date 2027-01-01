using AllamErp.Domain.Common;

namespace AllamErp.Application.Services;

/// <summary>
/// الهامش ومعه حقيقة التكلفة. <see cref="Pct"/> بترجع null لما الرقم مينفعش يظهر:
/// مفيش إيراد، أو التكلفة نفسها مش مسجّلة. صفر معناها «بعت بلا ربح» — حاجة تانية خالص.
/// </summary>
public sealed record MarginFigure(decimal? Pct, decimal Profit, bool CostComplete);

/// <summary>
/// الهامش من مكان واحد. كل شاشة وتقرير بياخدوا الرقم من هنا، عشان مفيش مكان يعرض
/// هامش ١٠٠٪ على طلب تكلفته مش مسجّلة. القاعدة: تكلفة صفر مع إيراد = مش مسجّلة مش صفر.
/// </summary>
public static class MarginMath
{
    /// <summary>التكلفة مسجّلة؟ صفر مع إيراد = مش مسجّلة.</summary>
    public static bool CostRecorded(decimal revenue, decimal cost) => !(revenue > 0m && cost <= 0m);

    public static MarginFigure Figure(decimal revenue, decimal cost, bool? costRecorded = null)
    {
        var profit = RoundingPolicy.Money(revenue - cost);
        var complete = costRecorded ?? CostRecorded(revenue, cost);
        if (!complete || revenue <= 0m) return new MarginFigure(null, profit, complete);
        return new MarginFigure(RoundingPolicy.Percent(profit / revenue * 100m), profit, true);
    }
}
