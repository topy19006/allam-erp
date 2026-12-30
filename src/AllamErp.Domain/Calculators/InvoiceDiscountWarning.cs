using System.Globalization;
using AllamErp.Domain.Common;

namespace AllamErp.Domain.Calculators;

/// <summary>
/// تحذير الخصم اللي بيصفّر الفاتورة: خصم ١٠٠٪ أو مبلغ خصم مساوي لصافي البنود.
/// البرنامج **مابيمنعش** الحفظ — بيسأل المستخدم يتأكد الأول، والموافقة بتتطلب قبل الحفظ.
/// (قرار ٢٧ ديسمبر: تحذير بصياغة واضحة، مش منع.)
/// </summary>
public static class InvoiceDiscountWarning
{
    /// <summary>النسبة اللي بتصفّر الفاتورة.</summary>
    public const decimal FullDiscountPct = 100m;

    /// <summary>
    /// نص التحذير لو الخصم بيصفّر الفاتورة، و<c>null</c> لو الخصم عادي.
    /// </summary>
    /// <param name="kind">نوع الخصم: نسبة أو مبلغ.</param>
    /// <param name="discountValue">القيمة اللي المستخدم كتبها.</param>
    /// <param name="lineNetTotal">صافي البنود قبل خصم الفاتورة.</param>
    public static string? Describe(DiscountKind kind, decimal discountValue, decimal lineNetTotal)
    {
        if (lineNetTotal <= 0m) return null;
        if (discountValue < 0m) return null;

        return kind switch
        {
            DiscountKind.Percent when discountValue >= FullDiscountPct =>
                "الخصم ١٠٠٪ هيخلّي قيمة الفاتورة صفر. متأكد؟",
            DiscountKind.Amount when RoundingPolicy.Money(discountValue) >= RoundingPolicy.Money(lineNetTotal) =>
                $"الخصم {(discountValue).ToString("N2", CultureInfo.InvariantCulture)} بيساوي إجمالي البنود، وهيخلّي قيمة الفاتورة صفر. متأكد؟",
            _ => null
        };
    }
}
