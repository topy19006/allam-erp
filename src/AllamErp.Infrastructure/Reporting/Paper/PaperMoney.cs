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

    /// <summary>
    /// المستند لازم يحقق قاعدة النظام قبل أي طباعة: <c>Total = Subtotal + Addition + Vat</c>
    /// (نفس قيد <c>CK_Invoices_Total</c>)، أو نفس المعادلة ناقص الخصم للأساس الأقدم.
    /// </summary>
    private static void RequireReconciles(decimal subtotal, decimal vat, decimal addition, decimal total,
        decimal discountWithVat)
    {
        var ladder = subtotal + addition + vat;
        if (Math.Abs(ladder - total) <= Tolerance) return;
        if (discountWithVat > 0m && Math.Abs(ladder - discountWithVat - total) <= Tolerance) return;

        throw new AllamErp.Domain.Common.DomainException(
            $"الورق مش بيطبع مستند أرقامه مش مطابقة: صافي {Money(subtotal)} + إضافات {Money(addition)} " +
            $"+ ضريبة {Money(vat)} = {Money(ladder)}، والإجمالي {Money(total)}" +
            (discountWithVat > 0m ? $" بعد خصم {Money(discountWithVat)}" : string.Empty) +
            " — راجع الفاتورة قبل الطباعة.");
    }

    private static string Money(decimal value) => value.ToString("N2", System.Globalization.CultureInfo.InvariantCulture);

    public static DiscountBreakdown Breakdown(decimal subtotal, decimal vat, decimal addition, decimal total,
        decimal discountWithVat, decimal vatRatePct,
        // خصم الأصناف (على مستوى السطر) — صافي وضريبته. الخصم ده جزء من «قبل الخصم» كمان،
        // وإلا رقم «قبل الخصم» بيبقى ناقص خصم الأصناف ومش مطابق لمجموع البنود.
        decimal lineDiscountNet = 0m, decimal lineDiscountVat = 0m)
    {
        if (discountWithVat <= 0m)
        {
            RequireReconciles(subtotal, vat, addition, total, discountWithVat);
            return new(0m, 0m, subtotal + lineDiscountNet, vat + lineDiscountVat,
                subtotal + lineDiscountNet + addition + vat + lineDiscountVat, SubtotalIsPreDiscount: true);
        }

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
            var preNet = subtotal + netDiscount + lineDiscountNet;
            var preVat = vat + vatOnDiscount + lineDiscountVat;
            return new(netDiscount, vatOnDiscount, preNet, preVat, preNet + addition + preVat, SubtotalIsPreDiscount: false);
        }

        if (preDiscountBasis && !postDiscountBasis)
            return new(netDiscount, vatOnDiscount, subtotal + lineDiscountNet, vat + lineDiscountVat,
                ladder + lineDiscountNet + lineDiscountVat, SubtotalIsPreDiscount: true);

        // البيانات مش متسقة مع أي أساس. قبل كده كنا بنبني على الإجمالي ونخترع «صافي قبل
        // الخصم» من عندنا (فاتورة صافيها ١٠٠٠ كانت بتطبع ٨٥٠) — رقم على مستند ضريبي
        // محدش حسبه. المستند اللي أرقامه مش مطابقة مابيتطبعش.
        throw new AllamErp.Domain.Common.DomainException(
            $"الورق مش بيطبع مستند أرقامه مش مطابقة: صافي {Money(subtotal)} + إضافات {Money(addition)} " +
            $"+ ضريبة {Money(vat)} = {Money(ladder)}، والإجمالي {Money(total)}" +
            (discountWithVat > 0m ? $" بعد خصم {Money(discountWithVat)}" : string.Empty) +
            " — راجع الفاتورة قبل الطباعة.");
    }

    public static DiscountBreakdown Breakdown(InvoicePaperModel model)
    {
        var (net, vat) = LineDiscounts(model);
        return Breakdown(model.Subtotal, model.Vat, model.AdditionAmount, model.Total, model.DiscountWithVat,
            model.VatRate, net, vat);
    }

    /// <summary>
    /// خصم الأصناف على الفاتورة: صافي وضريبة. الضريبة بنسبة كل سطر (مش نسبة الفاتورة)، لأن
    /// الأصناف ممكن تكون بنسب مختلفة. لو السطر معفى أو صافيه صفر، ضريبته صفر.
    /// </summary>
    public static (decimal Net, decimal Vat) LineDiscounts(InvoicePaperModel model)
    {
        var net = 0m;
        var vat = 0m;
        foreach (var line in model.Lines)
        {
            if (line.Discount <= 0m) continue;
            net += line.Discount;
            // نسبة السطر من أرقامه: الضريبة ÷ الصافي.
            var rate = line.Net is { } lineNet && lineNet > 0m && line.Vat > 0m ? line.Vat / lineNet : model.VatRate / 100m;
            vat += decimal.Round(line.Discount * rate, 2, MidpointRounding.AwayFromZero);
        }
        return (net, vat);
    }

    /// <summary>خصم الفاتورة صافي (مش شامل الضريبة) — للسلّم اللي بيتقفل بالصافي.</summary>
    public static decimal InvoiceDiscountNet(InvoicePaperModel model) =>
        model.DiscountWithVat <= 0m ? 0m : model.DiscountWithVat - Breakdown(model).VatOnDiscount;
}
