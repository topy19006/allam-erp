using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;

namespace AllamErp.Application.Services;

/// <summary>فاتورة مع تاريخ استحقاقها الفعلي — نفس قاعدة <see cref="InvoiceDueDate"/> لكن جوه استعلام SQL.</summary>
public sealed record InvoiceDue(Invoice Invoice, DateOnly DueDate);

public static class InvoiceDueDateQuery
{
    /// <summary>
    /// بتربط الفواتير بالعملاء وتطلع تاريخ الاستحقاق الفعلي في القاعدة نفسها،
    /// فكل تقرير بيحسب التأخير بنفس القاعدة بدل ما كل واحد يكتب شرطه.
    /// </summary>
    public static IQueryable<InvoiceDue> WithEffectiveDueDate(
        this IQueryable<Invoice> invoices, IQueryable<Customer> customers) =>
        invoices.Join(customers, i => i.CustomerId, c => c.Id,
            (i, c) => new InvoiceDue(i, i.DueDate ?? i.InvoiceDate.AddDays(c.PaymentTermsDays)));
}
