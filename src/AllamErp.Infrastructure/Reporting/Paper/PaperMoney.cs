namespace AllamErp.Infrastructure.Reporting.Paper;

/// <summary>
/// تفصيل «ما قبل الخصم» على ورق الفاتورة: الخصم شامل الضريبة، ونصيبه من الضريبة،
/// والصافي والضريبة والإجمالي قبل الخصم.
/// </summary>
public sealed record DiscountBreakdown(
    decimal NetDiscount,
    decimal VatOnDiscount,
    decimal PreNet,
    decimal PreVat,
    decimal PreTotal,
    /// <summary>true = <c>Subtotal</c> اللي جاي من البيانات قبل الخصم (مش بعد الخصم).</summary>
    bool SubtotalIsPreDiscount);

/// <summary>
/// حساب واحد بيخدم كل مستند بيطبع خصم فاتورة — الفاتورة A4 والإيصال الحراري.
/// قبل كده كل واحد كان بيحسب «قبل الخصم» بطريقته، فالاتنين طلعوا رقمين مختلفين لنفس الفاتورة.
///
/// فيه أساسين للبيانات وكلاهما موجود في الشغل:
/// ١) <b>بعد الخصم</b> (قاعدة <c>InvoiceCalculator</c> و<c>CK_Invoices_Total</c>): الصافي مخزّن بعد
///    ما نصيب الخصم اتشال، والضريبة محسوبة عليه، و<c>Total = Subtotal + Addition + Vat</c>.
/// ٢) <b>قبل الخصم</b> (بيانات أقدم/عيّنات): الصافي مخزّن قبل الخصم، والإجمالي بعد ما الخصم اتشال،
///    يعني <c>Total = Subtotal + Addition + Vat − Discount</c>.
///
/// الاتنين بيتحسبوا هنا صح، والأساس بيتعرف من الأرقام نفسها مش من تخمين — ولو البيانات
/// مش متسقة، الإجمالي هو الرقم القانوني فالباقي بيتبني عليه.
/// </summary>
public static class PaperMoney
{
    /// <summary>سماحية القرش الواحد — نفس سماحية <c>CK_Invoices_Total</c>.</summary>
    public const decimal Tolerance = 0.01m;

    public static DiscountBreakdown Breakdown(decimal subtotal, decimal vat, decimal addition, decimal total,
        decimal discountWithVat, decimal vatRatePct)
    {
        if (discountWithVat <= 0m)
            return new(0m, 0m, subtotal, vat, subtotal + addition + vat, SubtotalIsPreDiscount: true);

        var rate = vatRatePct;
        var vatOnDiscount = rate > 0m
            ? decimal.Round(discountWithVat * rate / (100m + rate), 2, MidpointRounding.AwayFromZero)
            : 0m;
        var netDiscount = discountWithVat - vatOnDiscount;

        var ladder = subtotal + addition + vat;
        var postDiscountBasis = Math.Abs(ladder - total) <= Tolerance;
        var preDiscountBasis = Math.Abs(ladder - discountWithVat - total) <= Tolerance;

        if (postDiscountBasis && !preDiscountBasis)
        {
            var preNet = subtotal + netDiscount;
            var preVat = vat + vatOnDiscount;
            return new(netDiscount, vatOnDiscount, preNet, preVat, preNet + addition + preVat, SubtotalIsPreDiscount: false);
        }

        if (preDiscountBasis && !postDiscountBasis)
            return new(netDiscount, vatOnDiscount, subtotal, vat, ladder, SubtotalIsPreDiscount: true);

        // البيانات مش متسقة مع أي أساس: الإجمالي المطبوع هو الرقم القانوني، فبنبني عليه
        // عشان الورقة تقفل — بدل ما تطبع إجمالي قبل الخصم أكبر من الإجمالي اللي جنبه.
        var derivedPreTotal = total + discountWithVat;
        return new(netDiscount, vatOnDiscount, derivedPreTotal - addition - vat, vat, derivedPreTotal,
            SubtotalIsPreDiscount: false);
    }

    public static DiscountBreakdown Breakdown(InvoicePaperModel model) =>
        Breakdown(model.Subtotal, model.Vat, model.AdditionAmount, model.Total, model.DiscountWithVat, model.VatRate);
}
