using AllamErp.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// «المدفوع على كل فاتورة لحد تاريخ» — المصدر الوحيد للحقيقة في التقارير اللي بتتحسب بتاريخ
/// (كشف الحساب، أعمار الديون، المستحق على العملاء).
/// <para>
/// التحصيل في البرنامج بيتسجل بطريقتين: <c>InvoicePayment</c> من شاشة الفاتورة، وسند قبض بـ
/// <c>VoucherAllocation</c> على الفاتورة. والاتنين ليهم تاريخ. <c>Invoice.PaidAmount</c> رقم جاري
/// بيتحدث لحظة التحصيل بغض النظر عن التاريخ، فمينفعش يتحسب بيه تقرير بتاريخ.
/// </para>
/// </summary>
public static class InvoicePaymentLedger
{
    /// <summary>مدفوع كل فاتورة لحد <paramref name="asOf"/>، وكمان الفواتير اللي ليها أي دفعة مسجّلة أصلًا.</summary>
    public static async Task<(Dictionary<int, decimal> PaidAsOf, HashSet<int> HasPayments)> ForInvoicesAsync(
        IAppDbContext db, IReadOnlyCollection<int> invoiceIds, DateOnly asOf,
        CancellationToken cancellationToken = default)
    {
        if (invoiceIds.Count == 0) return (new Dictionary<int, decimal>(), new HashSet<int>());

        var voucherRows = await (from allocation in db.VoucherAllocations.AsNoTracking()
                                 join voucher in db.Vouchers.AsNoTracking() on allocation.VoucherId equals voucher.Id
                                 where allocation.TargetType == "invoice" && invoiceIds.Contains(allocation.TargetId)
                                       && voucher.Status != "cancelled"
                                 select new { allocation.TargetId, voucher.VoucherDate, allocation.Amount })
            .ToListAsync(cancellationToken);

        var paymentRows = await db.InvoicePayments.AsNoTracking()
            .Where(p => invoiceIds.Contains(p.InvoiceId))
            .Select(p => new { p.InvoiceId, p.PaymentDate, p.Amount })
            .ToListAsync(cancellationToken);

        var paid = new Dictionary<int, decimal>();
        var hasPayments = new HashSet<int>();

        foreach (var row in voucherRows)
        {
            hasPayments.Add(row.TargetId);
            if (row.VoucherDate > asOf) continue;
            paid[row.TargetId] = paid.GetValueOrDefault(row.TargetId) + row.Amount;
        }

        foreach (var row in paymentRows)
        {
            hasPayments.Add(row.InvoiceId);
            if (row.PaymentDate > asOf) continue;
            paid[row.InvoiceId] = paid.GetValueOrDefault(row.InvoiceId) + row.Amount;
        }

        return (paid, hasPayments);
    }

    /// <summary>
    /// المدفوع لحد التاريخ. الفاتورة اللي مالهاش أي دفعة **بتاريخ** (بيانات مستوردة أو مدخلة يدوي
    /// بـPaidAmount بس) مش بتتخصم في تقرير بتاريخ: الكشف نفسه مبني على مستندات مؤرخة، فخصمها هنا
    /// كان بيخلّي «أعمار الديون» أقل من رصيد الكشف (كشف حقيقي: ٥٩٬٧٧٩٫٩٠ مقابل ٩٢٬٠١٩٫٩٠).
    /// الفرق ده بيظهر في فحص سلامة البيانات (PaidAmount ≠ مجموع الدفعات) عشان يتصلح من مصدره.
    /// </summary>
    public static decimal PaidFor(int invoiceId, Dictionary<int, decimal> paidAsOf) =>
        paidAsOf.GetValueOrDefault(invoiceId);
}
