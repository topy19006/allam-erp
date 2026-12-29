using AllamErp.Domain.Common;

namespace AllamErp.Domain.Calculators;

/// <summary>
/// حساب إشعار دائن (مرتجع مبيعات) على فاتورة: المتبقي القابل للرد، وتقسيم مبلغ المرتجع
/// لصافي وضريبة بنفس نسبة الضريبة اللي على الفاتورة الأصلية.
///
/// قبل كده المتبقي كان «إجمالي الفاتورة − المدفوع» بس، فمرتجعين ورا بعض على نفس الفاتورة
/// كانوا يقدروا يعدّوا إجمالي الفاتورة (فاتورة ١٠٠٠ مش مدفوعة كانت بتقبل مرتجع ٦٠٠ مرتين)،
/// وفاتورة مدفوعة بالكامل كان ممنوع عليها أي مرتجع.
/// </summary>
public static class CreditNoteMath
{
    /// <summary>المرتجع مقسّم: صافي + ضريبة = الإجمالي.</summary>
    public sealed record Share(decimal Net, decimal Vat, decimal Total);

    /// <summary>
    /// المتبقي القابل للرد = إجمالي الفاتورة − اللي اترد قبل كده (مش أقل من صفر).
    /// المدفوع مش بيقلّل المتبقي: العميل بيدفع وبعدين بيرجّع بضاعة — ده عادي، والفرق
    /// اللي دفعوه زيادة بيظهر رصيد دائن ليهم (أو مردود نقدي)، مش يمنع المرتجع.
    /// </summary>
    public static decimal Refundable(decimal invoiceTotal, decimal alreadyCredited)
    {
        var remaining = RoundingPolicy.Money(invoiceTotal) - RoundingPolicy.Money(alreadyCredited);
        return remaining <= 0m ? 0m : RoundingPolicy.Money(remaining);
    }

    /// <summary>
    /// تقسيم مبلغ المرتجع: الضريبة بنسبة الضريبة الفعلية على الفاتورة (ضريبة ÷ إجمالي)،
    /// والصافي هو الباقي — عشان الصافي + الضريبة = المبلغ بالظبط ومفيش قرش ضايع.
    /// </summary>
    public static Share Split(decimal amount, decimal invoiceTotal, decimal invoiceVat)
    {
        if (amount <= 0m)
            throw new DomainException("قيمة المرتجع يجب أن تكون أكبر من صفر");

        var total = RoundingPolicy.Money(amount);
        if (invoiceTotal <= 0m || invoiceVat <= 0m)
            return new Share(total, 0m, total);

        var vat = RoundingPolicy.Money(total * invoiceVat / invoiceTotal);
        if (vat > total) vat = total;
        if (vat < 0m) vat = 0m;
        return new Share(RoundingPolicy.Money(total - vat), vat, total);
    }
}
