using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// التحصيل في فترة: نقد دخل الفترة فعلاً، من **كل** مصادره.
///
/// قبل كده كان فيه أكتر من تعريف: شاشة المبيعات كانت بتاخد <c>Invoice.PaidAmount</c>
/// (رقم مخزّن على الفاتورة) وتفلتره بـ**تاريخ الفاتورة**، والتقرير الشهري كان بيجمع
/// <c>InvoicePayments</c> + <c>PrintingOrderPayments</c> بـ**تاريخ الدفعة** وناسي **سندات القبض**.
/// النتيجة: رقمين لنفس الاسم، والاتنين غلط — واحد بيحسب نقد مش من الفترة، والتاني ناقص مصدر كامل.
///
/// المصادر التلاتة (مفيش رابع — <c>Voucher.TargetType</c> قيمته <c>"invoice"</c> بس في الكود):
/// <list type="number">
/// <item><c>InvoicePayments</c> بتاريخ <c>PaymentDate</c>.</item>
/// <item><c>PrintingOrderPayments</c> بتاريخ <c>PaymentDate</c> (بالعملة الأساسية، مفيهاش سعر صرف).</item>
/// <item><c>VoucherAllocations</c> ⋈ <c>Vouchers</c> بتاريخ <c>VoucherDate</c>، والملغي مستثنى.</item>
/// </list>
///
/// سند القبض **مش** بيكتب صف في <c>InvoicePayments</c> (اتأكد من كل مواضع الكتابة)،
/// فجمع المصادر مش بيعدّ الدفعة مرتين.
/// </summary>
public static class CollectionsInPeriod
{
    /// <summary>مجموع النقد الداخل في الفترة [from, to] بالعملة الأساسية.</summary>
    public static async Task<decimal> ComputeAsync(IAppDbContext db, DateOnly from, DateOnly to,
        CancellationToken cancellationToken = default)
    {
        // الأعمدة العشرية بتتقرا في الذاكرة مش بـSUM في SQL: أي جمع لعمود واحد آمن،
        // لكن الحساب هنا فيه سعر صرف واختيار بين مبلغين — أخطر ما فيه إنه يتحوّل بصمت.
        var invoicePayments = await db.InvoicePayments.AsNoTracking()
            .Where(p => p.PaymentDate >= from && p.PaymentDate <= to)
            .Select(p => new { p.Amount, p.BaseAmount, p.FxRate })
            .ToListAsync(cancellationToken);

        var jobPayments = await db.PrintingOrderPayments.AsNoTracking()
            .Where(p => p.PaymentDate >= from && p.PaymentDate <= to)
            .Select(p => p.Amount)
            .ToListAsync(cancellationToken);

        var voucherPayments = await db.VoucherAllocations.AsNoTracking()
            .Join(db.Vouchers.AsNoTracking(), allocation => allocation.VoucherId, voucher => voucher.Id,
                (allocation, voucher) => new { allocation, voucher })
            .Where(x => x.allocation.TargetType == "invoice"
                        && x.voucher.Status != "cancelled"
                        && x.voucher.VoucherDate >= from && x.voucher.VoucherDate <= to)
            .Select(x => new { x.allocation.Amount, x.voucher.FxRate })
            .ToListAsync(cancellationToken);

        var total = 0m;
        foreach (var payment in invoicePayments)
            total += payment.BaseAmount > 0m
                ? payment.BaseAmount
                : InvoicePaymentLedger.ToBase(payment.Amount, payment.FxRate);
        foreach (var payment in jobPayments)
            total += payment;
        foreach (var allocation in voucherPayments)
            total += InvoicePaymentLedger.ToBase(allocation.Amount, allocation.FxRate);

        return RoundingPolicy.Money(total);
    }
}
