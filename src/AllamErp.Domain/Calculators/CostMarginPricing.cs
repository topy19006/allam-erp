using AllamErp.Domain.Common;

namespace AllamErp.Domain.Calculators;

/// <summary>درجة في جدول الهوامش: النسبة، وسعر الوحدة المطلوب، وإجمالي الطلب، والربح بالجنيه.</summary>
public sealed record MarginPriceStep(int MarginPct, decimal PricePerUnit, decimal TotalRevenue, decimal Profit);

/// <summary>
/// تسعير بالهامش على سعر البيع: السعر = التكلفة ÷ (١ − الهامش).
/// الهامش هنا نسبة من سعر البيع مش زيادة على التكلفة (markup)، و١٠٠٪ حد نظري مفيش سعر عنده.
/// الملف ده بديل مؤقت لمكوّن <c>MarginLadder</c> المشترك — لما ينزل من وكيل نوع التشغيل بيتشال.
/// </summary>
public static class CostMarginPricing
{
    /// <summary>أقصى نسبة مسموحة — أقل من ١٠٠٪ لأن عند ١٠٠٪ السعر بيقرب من اللانهاية.</summary>
    public const decimal MaxMarginPct = 99m;

    public static decimal PriceForMargin(decimal costPerUnit, decimal marginPct)
    {
        if (costPerUnit < 0m) throw new DomainException("التكلفة مالهاش قيمة سالبة");
        if (marginPct < 0m) throw new DomainException("الهامش مالهاش قيمة سالبة");
        if (marginPct >= 100m)
            throw new DomainException("هامش ١٠٠٪ حد نظري — السعر بيقرب من اللانهاية. اختار أقل من ١٠٠٪");
        if (marginPct > MaxMarginPct) marginPct = MaxMarginPct;

        var price = costPerUnit / (1m - marginPct / 100m);
        return RoundingPolicy.Money(price);
    }

    /// <summary>
    /// جدول الهوامش من ١٠٪ لـ١٠٠٪ بخطوة ١٠٪: لكل نسبة السعر المطلوب للوحدة، وإجمالي الطلب، والربح بالجنيه.
    /// الربح بالجنيه = الإيراد × النسبة (نفس الهامش)، ودرجة ١٠٠٪ بتتحسب على السقف النظري ٩٩٪ مع تنبيه.
    /// </summary>
    public static IReadOnlyList<MarginPriceStep> Build(decimal costPerUnit, decimal units, int fromPct = 10,
        int toPct = 100, int stepPct = 10)
    {
        if (units <= 0m) throw new DomainException("الكمية لازم تكون أكبر من صفر");
        if (stepPct <= 0) throw new DomainException("خطوة الجدول لازم تكون أكبر من صفر");

        var steps = new List<MarginPriceStep>();
        for (var margin = fromPct; margin <= toPct; margin += stepPct)
        {
            var effective = Math.Min(margin, MaxMarginPct);
            var price = PriceForMargin(costPerUnit, effective);
            var revenue = RoundingPolicy.Money(price * units);
            var profit = RoundingPolicy.Money(revenue - costPerUnit * units);
            steps.Add(new MarginPriceStep(margin, price, revenue, profit));
        }

        return steps;
    }
}
