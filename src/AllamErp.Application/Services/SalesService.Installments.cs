using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>قسط في جدول متابعة الأقساط.</summary>
public sealed record InstallmentRow(int Id, int Seq, DateOnly DueDate, decimal Amount, decimal PaidAmount,
    string Status, int DaysLate)
{
    public decimal Remaining => Amount - PaidAmount;
}

/// <summary>
/// القسم ٧ — بند ١٢٨: فاتورة آجلة بتقسيط، جدول أقساط بتاريخ استحقاق لكل قسط،
/// توزيع التحصيل على الأقساط، وتنبيه قبل ميعاد القسط.
/// </summary>
public sealed partial class SalesService
{
    /// <summary>جدول أقساط لفاتورة: عدد الأقساط وتاريخ أول قسط والفاصل بالأيام.</summary>
    public async Task<Result<IReadOnlyList<InstallmentRow>>> CreateInstallmentScheduleAsync(int invoiceId, int count,
        DateOnly firstDueDate, int intervalDays = 30, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Sales, PermissionAction.Create))
            return Result.Failure<IReadOnlyList<InstallmentRow>>(new Error("sales.permission",
                "لا تملك صلاحية تعديل الفواتير"));
        if (count < 2)
            return Result.Failure<IReadOnlyList<InstallmentRow>>(new Error("sales.installments.count",
                "التقسيط محتاج قسطين على الأقل — الفاتورة العادية ليها تاريخ استحقاق واحد"));
        if (intervalDays < 1)
            return Result.Failure<IReadOnlyList<InstallmentRow>>(new Error("sales.installments.interval",
                "الفاصل بين الأقساط لازم يكون يوم على الأقل"));

        var invoice = await _db.Invoices.FirstOrDefaultAsync(i => i.Id == invoiceId && !i.IsDeleted,
            cancellationToken);
        if (invoice is null)
            return Result.Failure<IReadOnlyList<InstallmentRow>>(new Error("sales.invoice", "الفاتورة غير موجودة"));
        if (invoice.Status == InvoiceStatus.Cancelled)
            return Result.Failure<IReadOnlyList<InstallmentRow>>(new Error("sales.cancelled", "الفاتورة ملغاة"));
        if (invoice.PaidAmount > 0m)
            return Result.Failure<IReadOnlyList<InstallmentRow>>(new Error("sales.installments.paid",
                "الفاتورة اتحصّل منها — اعمل جدول الأقساط قبل التحصيل"));

        var existing = await _db.InvoiceInstallments.AnyAsync(i => i.InvoiceId == invoiceId, cancellationToken);
        if (existing)
            return Result.Failure<IReadOnlyList<InstallmentRow>>(new Error("sales.installments.exists",
                "الفاتورة ليها جدول أقساط بالفعل"));

        var total = RoundingPolicy.Money(invoice.Total);
        if (total <= 0m)
            return Result.Failure<IReadOnlyList<InstallmentRow>>(new Error("sales.installments.zero",
                "إجمالي الفاتورة صفر — مفيش حاجة تتقسّط"));

        // القسط الأخير بياخد فرق التقريب عشان مجموع الأقساط يساوي إجمالي الفاتورة بالقرش.
        var each = RoundingPolicy.Cash(total / count);
        var rows = new List<InvoiceInstallment>(count);
        var allocated = 0m;
        for (var seq = 1; seq <= count; seq++)
        {
            var amount = seq == count ? RoundingPolicy.Cash(total - allocated) : each;
            allocated = RoundingPolicy.Cash(allocated + amount);

            var installment = new InvoiceInstallment
            {
                InvoiceId = invoiceId,
                Seq = seq,
                DueDate = firstDueDate.AddDays(intervalDays * (seq - 1)),
                Amount = amount,
                PaidAmount = 0m,
                Status = "due",
                CreatedAt = _clock.UtcNow
            };
            rows.Add(installment);
        }

        _db.InvoiceInstallments.AddRange(rows);
        invoice.InstallmentCount = count;
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("sales.installments.create", nameof(Invoice), invoiceId.ToString(),
            newValueJson: $"count={count};first={firstDueDate:yyyy-MM-dd};total={total}",
            cancellationToken: cancellationToken);

        return Result.Success<IReadOnlyList<InstallmentRow>>(rows
            .Select(r => new InstallmentRow(r.Id, r.Seq, r.DueDate, r.Amount, r.PaidAmount, r.Status,
                Math.Max(0, _clock.Today.DayNumber - r.DueDate.DayNumber)))
            .ToList());
    }

    public async Task<IReadOnlyList<InstallmentRow>> InstallmentScheduleAsync(int invoiceId,
        CancellationToken cancellationToken = default)
    {
        var today = _clock.Today;
        var rows = await _db.InvoiceInstallments.AsNoTracking()
            .Where(i => i.InvoiceId == invoiceId)
            .OrderBy(i => i.Seq)
            .ToListAsync(cancellationToken);

        return rows.Select(r => new InstallmentRow(r.Id, r.Seq, r.DueDate, r.Amount, r.PaidAmount, r.Status,
            r.Status == "paid" ? 0 : Math.Max(0, today.DayNumber - r.DueDate.DayNumber))).ToList();
    }

    /// <summary>توزيع دفعة على أقساط الفاتورة بالترتيب — بيتنادى من كل طرق التحصيل.</summary>
    private async Task ApplyToInstallmentsAsync(int invoiceId, decimal amount,
        CancellationToken cancellationToken = default)
    {
        if (amount <= 0m) return;

        var installments = await _db.InvoiceInstallments
            .Where(i => i.InvoiceId == invoiceId && i.Status != "paid")
            .OrderBy(i => i.Seq)
            .ToListAsync(cancellationToken);
        if (installments.Count == 0) return;

        var remaining = RoundingPolicy.Money(amount);
        foreach (var installment in installments)
        {
            if (remaining <= 0m) break;
            var due = RoundingPolicy.Cash(installment.Amount - installment.PaidAmount);
            if (due <= 0m) continue;

            var part = Math.Min(due, remaining);
            installment.PaidAmount = RoundingPolicy.Cash(installment.PaidAmount + part);
            remaining = RoundingPolicy.Cash(remaining - part);

            if (installment.PaidAmount >= installment.Amount) installment.Status = "paid";
        }
    }

    /// <summary>أقساط مستحقة أو قربت تستحق خلال عدد أيام — أساس تنبيه «قسط قرب».</summary>
    public async Task<IReadOnlyList<InstallmentRow>> UpcomingInstallmentsAsync(int withinDays = 7,
        DateOnly? asOf = null, CancellationToken cancellationToken = default)
    {
        var today = asOf ?? _clock.Today;
        var until = today.AddDays(Math.Max(0, withinDays));

        var rows = await (
            from installment in _db.InvoiceInstallments.AsNoTracking()
            join invoice in _db.Invoices.AsNoTracking() on installment.InvoiceId equals invoice.Id
            join customer in _db.Customers.AsNoTracking() on invoice.CustomerId equals customer.Id
            where installment.Status != "paid" && installment.DueDate <= until && !invoice.IsDeleted
            orderby installment.DueDate
            select new { installment, invoice, customer }).ToListAsync(cancellationToken);

        return rows.Select(r => new InstallmentRow(r.installment.Id, r.installment.Seq, r.installment.DueDate,
            r.installment.Amount, r.installment.PaidAmount, r.installment.Status,
            Math.Max(0, today.DayNumber - r.installment.DueDate.DayNumber))).ToList();
    }

    /// <summary>أقساط متأخرة بالعميل والفاتورة — لمتابعة التحصيل.</summary>
    public async Task<IReadOnlyList<(int InvoiceId, string InvoiceNumber, string Customer, int Seq, DateOnly DueDate,
        decimal Remaining, int DaysLate)>> OverdueInstallmentsAsync(DateOnly? asOf = null,
        CancellationToken cancellationToken = default)
    {
        var today = asOf ?? _clock.Today;

        var rows = await (
            from installment in _db.InvoiceInstallments.AsNoTracking()
            join invoice in _db.Invoices.AsNoTracking() on installment.InvoiceId equals invoice.Id
            join customer in _db.Customers.AsNoTracking() on invoice.CustomerId equals customer.Id
            where installment.Status != "paid" && installment.DueDate < today && !invoice.IsDeleted
            orderby installment.DueDate
            select new { installment, invoice, customer }).ToListAsync(cancellationToken);

        return rows.Select(r => (r.invoice.Id, r.invoice.InvoiceNumber, r.customer.Name, r.installment.Seq,
                r.installment.DueDate, RoundingPolicy.Cash(r.installment.Amount - r.installment.PaidAmount),
                today.DayNumber - r.installment.DueDate.DayNumber))
            .ToList();
    }
}
