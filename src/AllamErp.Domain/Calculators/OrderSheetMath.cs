using AllamErp.Domain.Common;

namespace AllamErp.Domain.Calculators;

/// <summary>
/// حساب صفحة الأمر: الفرق بين التكلفة المقدرة وقت الأمر والفعلية بعده، ونسبة الفرق،
/// والمتبقي من الكمية بعد التسليمات. أرقام الفلوس بتتحسب بالقرش (RoundingPolicy.Money).
/// </summary>
public static class OrderSheetMath
{
    /// <summary>الفرق = الفعلي − المقدر. بالموجب يعني الأمر زاد عن المقدر.</summary>
    public static decimal Variance(decimal actual, decimal estimated) => RoundingPolicy.Money(actual - estimated);

    /// <summary>نسبة الفرق من المقدر. لو المقدر صفر ترجع صفر بدل قسمة على صفر.</summary>
    public static decimal VariancePercent(decimal actual, decimal estimated)
    {
        if (estimated == 0m) return 0m;
        return Math.Round((actual - estimated) / estimated * 100m, 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>المتبقي من كمية الأمر بعد التسليمات، ومش بينزل تحت الصفر.</summary>
    public static int RemainingToDeliver(int orderQty, int deliveredQty)
    {
        var remaining = orderQty - deliveredQty;
        return remaining < 0 ? 0 : remaining;
    }

    /// <summary>التكلفة الفعلية = بنود التكلفة الفعلية + أي تكلفة اتسجلت على الأمر مباشرة.</summary>
    public static decimal ActualCost(IEnumerable<decimal> lineActuals, decimal extraActual = 0m)
    {
        var total = extraActual;
        foreach (var value in lineActuals) total += value;
        return RoundingPolicy.Money(total);
    }
}
