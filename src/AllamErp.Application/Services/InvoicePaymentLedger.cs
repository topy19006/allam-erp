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

        // دُفعات بحد ٥٠٠ معرّف: SQLite بيقبل ٩٩٩ متغير في الاستعلام، وقاعدة فيها ١٥٠ ألف فاتورة
        // كانت بتكسر «لوحة المالك» بالكامل (too many SQL variables).
        const int batchSize = 500;
        var ids = invoiceIds as IReadOnlyList<int> ?? invoiceIds.ToList();
        var voucherRows = new List<(int TargetId, DateOnly VoucherDate, decimal Amount)>();
        var paymentRows = new List<(int InvoiceId, DateOnly PaymentDate, decimal Amount)>();
        for (var offset = 0; offset < ids.Count; offset += batchSize)
        {
            var slice = ids.Skip(offset).Take(batchSize).ToList();

            var vouchers = await (from allocation in db.VoucherAllocations.AsNoTracking()
                                  join voucher in db.Vouchers.AsNoTracking() on allocation.VoucherId equals voucher.Id
                                  where allocation.TargetType == "invoice" && slice.Contains(allocation.TargetId)
                                        && voucher.Status != "cancelled"
                                  select new { allocation.TargetId, voucher.VoucherDate, allocation.Amount })
                .ToListAsync(cancellationToken);
            foreach (var row in vouchers) voucherRows.Add((row.TargetId, row.VoucherDate, row.Amount));

            var payments = await db.InvoicePayments.AsNoTracking()
                .Where(p => slice.Contains(p.InvoiceId))
                .Select(p => new { p.InvoiceId, p.PaymentDate, p.Amount })
                .ToListAsync(cancellationToken);
            foreach (var row in payments) paymentRows.Add((row.InvoiceId, row.PaymentDate, row.Amount));
        }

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

    /// <summary>سطر دفعة مؤرخة على فاتورة (من سند قبض أو من دفعة فاتورة).</summary>
    public sealed record DatedPayment(int InvoiceId, DateOnly Date, decimal Amount);

    /// <summary>
    /// كل الدفعات المؤرخة على فواتير تاريخها ≤ <paramref name="invoiceDateUpTo"/>، مرة واحدة.
    /// التقرير اللي بيحتاج أكتر من تاريخ (لوحة المالك بتقارن النهاردة بنفس اليوم من الشهر اللي فات)
    /// بيقرا اللقطة دي مرة ويحسب منها التواريخ كلها في الذاكرة.
    /// </summary>
    public static async Task<IReadOnlyList<DatedPayment>> RowsUpToAsync(IAppDbContext db, DateOnly invoiceDateUpTo,
        CancellationToken cancellationToken = default)
    {
        var invoiceScope = db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.InvoiceDate <= invoiceDateUpTo);

        var vouchers = await (from allocation in db.VoucherAllocations.AsNoTracking()
                              join voucher in db.Vouchers.AsNoTracking() on allocation.VoucherId equals voucher.Id
                              join invoice in invoiceScope on allocation.TargetId equals invoice.Id
                              where allocation.TargetType == "invoice" && voucher.Status != "cancelled"
                              select new DatedPayment(allocation.TargetId, voucher.VoucherDate, allocation.Amount))
            .ToListAsync(cancellationToken);

        var payments = await (from payment in db.InvoicePayments.AsNoTracking()
                              join invoice in invoiceScope on payment.InvoiceId equals invoice.Id
                              select new DatedPayment(payment.InvoiceId, payment.PaymentDate, payment.Amount))
            .ToListAsync(cancellationToken);

        vouchers.AddRange(payments);
        return vouchers;
    }

    /// <summary>
    /// نفس نتيجة <see cref="ForInvoicesAsync"/> لكن بنطاق تواريخ بدل قائمة معرّفات: كل فاتورة
    /// تاريخها ≤ <paramref name="invoiceDateUpTo"/>. القائمة كانت بتتبعت في ٣٠٠ استعلام متتالي
    /// (حد ٥٠٠ معرّف) و«لوحة المالك» وصلت ٦ ثواني على قاعدة ١٥٠ ألف فاتورة.
    /// </summary>
    public static async Task<(Dictionary<int, decimal> PaidAsOf, HashSet<int> HasPayments)> ForInvoicesUpToAsync(
        IAppDbContext db, DateOnly invoiceDateUpTo, DateOnly asOf, CancellationToken cancellationToken = default)
    {
        var invoiceScope = db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.InvoiceDate <= invoiceDateUpTo);

        var voucherRows = await (from allocation in db.VoucherAllocations.AsNoTracking()
                                 join voucher in db.Vouchers.AsNoTracking() on allocation.VoucherId equals voucher.Id
                                 join invoice in invoiceScope on allocation.TargetId equals invoice.Id
                                 where allocation.TargetType == "invoice" && voucher.Status != "cancelled"
                                 select new { allocation.TargetId, voucher.VoucherDate, allocation.Amount })
            .ToListAsync(cancellationToken);

        var paymentRows = await (from payment in db.InvoicePayments.AsNoTracking()
                                 join invoice in invoiceScope on payment.InvoiceId equals invoice.Id
                                 select new { payment.InvoiceId, payment.PaymentDate, payment.Amount })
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
