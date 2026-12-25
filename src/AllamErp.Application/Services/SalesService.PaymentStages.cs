using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// شروط الدفع المرحلي على الفاتورة (٣٠/٤٠/٣٠ وأي شرط يدخله المستخدم):
/// المراحل بتتحول لجدول أقساط بنسب وتواريخ، والتحصيل بيتوزّع عليه بنفس منطق الأقساط الموجود.
/// </summary>
public sealed partial class SalesService
{
    /// <summary>
    /// بيعمل جدول دفع مرحلي لفاتورة: كل مرحلة بنسبتها ويوم استحقاقها محسوب من تاريخ الفاتورة.
    /// المجموع لازم ١٠٠٪، والمرحلة الأخيرة بتاخد فرق التقريب عشان الجدول يساوي إجمالي الفاتورة بالقرش.
    /// </summary>
    public async Task<Result<IReadOnlyList<InstallmentRow>>> CreateStagedPaymentScheduleAsync(int invoiceId,
        IReadOnlyList<PaymentStage> stages, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Sales, PermissionAction.Create))
            return Result.Failure<IReadOnlyList<InstallmentRow>>(new Error("sales.permission",
                "لا تملك صلاحية تعديل الفواتير"));

        var stageProblems = PaymentStages.Validate(stages);
        if (stageProblems.Count > 0)
            return Result.Failure<IReadOnlyList<InstallmentRow>>(new Error("sales.stages.invalid",
                string.Join(" | ", stageProblems)));

        var invoice = await _db.Invoices.FirstOrDefaultAsync(i => i.Id == invoiceId && !i.IsDeleted,
            cancellationToken);
        if (invoice is null)
            return Result.Failure<IReadOnlyList<InstallmentRow>>(new Error("sales.invoice", "الفاتورة غير موجودة"));
        if (invoice.Status == InvoiceStatus.Cancelled)
            return Result.Failure<IReadOnlyList<InstallmentRow>>(new Error("sales.cancelled", "الفاتورة ملغاة"));
        if (invoice.PaidAmount > 0m)
            return Result.Failure<IReadOnlyList<InstallmentRow>>(new Error("sales.stages.paid",
                "الفاتورة اتحصّل منها — اعمل شروط الدفع قبل التحصيل"));

        var existing = await _db.InvoiceInstallments.AnyAsync(i => i.InvoiceId == invoiceId, cancellationToken);
        if (existing)
            return Result.Failure<IReadOnlyList<InstallmentRow>>(new Error("sales.stages.exists",
                "الفاتورة ليها جدول دفع بالفعل"));

        var total = RoundingPolicy.Money(invoice.Total);
        if (total <= 0m)
            return Result.Failure<IReadOnlyList<InstallmentRow>>(new Error("sales.stages.zero",
                "إجمالي الفاتورة صفر — مفيش حاجة تتقسّط"));

        var amounts = PaymentStages.Split(total, stages);
        var dueDates = PaymentStages.DueDates(invoice.InvoiceDate, stages);

        var rows = new List<InvoiceInstallment>(stages.Count);
        for (var index = 0; index < stages.Count; index++)
        {
            rows.Add(new InvoiceInstallment
            {
                InvoiceId = invoiceId,
                Seq = index + 1,
                DueDate = dueDates[index],
                Amount = amounts[index],
                PaidAmount = 0m,
                Status = "due",
                CreatedAt = _clock.UtcNow
            });
        }

        _db.InvoiceInstallments.AddRange(rows);
        invoice.InstallmentCount = stages.Count;
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("sales.stages.create", nameof(Invoice), invoiceId.ToString(),
            newValueJson: $"stages={string.Join('/', stages.Select(s => $"{s.Percent:0.##}@{s.DaysAfterInvoice}d"))};total={total}",
            cancellationToken: cancellationToken);

        return Result.Success<IReadOnlyList<InstallmentRow>>(rows
            .Select(r => new InstallmentRow(r.Id, r.Seq, r.DueDate, r.Amount, r.PaidAmount, r.Status,
                Math.Max(0, _clock.Today.DayNumber - r.DueDate.DayNumber)))
            .ToList());
    }

    /// <summary>
    /// معاينة قبل الحفظ: نفس تقسيم الشاشة من غير ما يلمس قاعدة البيانات — عشان المستخدم يشوف
    /// كل مرحلة بمبلغها وتاريخها قبل ما يعتمد.
    /// </summary>
    public Result<IReadOnlyList<InstallmentRow>> PreviewStagedPaymentSchedule(decimal total,
        DateOnly invoiceDate, IReadOnlyList<PaymentStage> stages)
    {
        var problems = PaymentStages.Validate(stages);
        if (problems.Count > 0)
            return Result.Failure<IReadOnlyList<InstallmentRow>>(new Error("sales.stages.invalid",
                string.Join(" | ", problems)));

        if (total <= 0m)
            return Result.Failure<IReadOnlyList<InstallmentRow>>(new Error("sales.stages.zero",
                "إجمالي الفاتورة صفر — مفيش حاجة تتقسّط"));

        var amounts = PaymentStages.Split(total, stages);
        var dueDates = PaymentStages.DueDates(invoiceDate, stages);

        var rows = stages.Select((stage, index) => new InstallmentRow(0, index + 1, dueDates[index],
            amounts[index], 0m, "due", Math.Max(0, _clock.Today.DayNumber - dueDates[index].DayNumber))).ToList();

        return Result.Success<IReadOnlyList<InstallmentRow>>(rows);
    }
}
