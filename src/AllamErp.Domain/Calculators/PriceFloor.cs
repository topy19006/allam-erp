using System.Globalization;
using AllamErp.Domain.Common;

namespace AllamErp.Domain.Calculators;

/// <summary>
/// سعر بيع تحت التكلفة: القاعدة والرسالة.
///
/// محمد بيسعّر من شاشة تغيير الأسعار، وسعر أقل من التكلفة بيمشي في فاتورة لعميل من غير ما حد
/// ياخد باله (شوف FG-125: سعر ٢٣١ وتكلفة ٤١٠). القاعدة هنا عشان الشاشة والاختبارات والتقارير
/// تقرا نفس الحساب، بدل ما كل مكان يطلع النسبة بطريقته.
/// </summary>
public static class PriceFloor
{
    /// <summary>الفرق بالنسبة المئوية من التكلفة: (السعر − التكلفة) ÷ التكلفة × ١٠٠. سالب = تحت التكلفة.</summary>
    public static decimal MarginPct(decimal salePrice, decimal cost) =>
        cost <= 0m ? 0m : RoundingPolicy.Percent((salePrice - cost) / cost * 100m);

    /// <summary>هل السعر أقل من التكلفة؟ التكلفة صفر (صنف لسه ما اتكلفش) مش «تحت التكلفة».</summary>
    public static bool IsBelowCost(decimal salePrice, decimal cost) => cost > 0m && salePrice < cost;

    /// <summary>رسالة التحذير/المنع بالنص: الفرق بالجنيه والنسبة. null لو السعر سليم.</summary>
    public static string? BelowCostMessage(decimal salePrice, decimal cost)
    {
        if (!IsBelowCost(salePrice, cost)) return null;

        var inv = CultureInfo.InvariantCulture;
        var gap = RoundingPolicy.Money(cost - salePrice);
        var pct = Math.Abs(MarginPct(salePrice, cost));
        return $"سعر البيع {salePrice.ToString("N2", inv)} أقل من التكلفة {cost.ToString("N2", inv)} " +
               $"بـ {gap.ToString("N2", inv)} للوحدة — الهامش {(-pct).ToString("N1", inv)}٪. " +
               "البيع بالسعر ده بيخسّر في كل قطعة.";
    }
}
