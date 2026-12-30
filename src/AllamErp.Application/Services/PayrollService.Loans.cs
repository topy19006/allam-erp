using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record LoanInstallmentRow(int Id, int Seq, DateOnly DueDate, decimal Amount, decimal PaidAmount,
    string Status, int? PayrollRunId);

public sealed record LoanRow(int LoanId, int EmployeeId, string EmployeeName, decimal Amount, decimal Remaining,
    string Status, DateOnly? NextDueDate, decimal NextDueAmount);

/// <summary>
/// القسم ٨ — بند ١٤٤: جدول أقساط لكل سلفة بتاريخ استحقاق، والخصم بيتنفّذ آليًا في المسير
/// والسلفة بتتقفل لوحدها عند السداد.
/// </summary>
public sealed partial class PayrollService
{
    /// <summary>جدول أقساط للسلفة: القسط الأخير بياخد فرق التقريب عشان المجموع يساوي السلفة.</summary>
    public async Task<Result<IReadOnlyList<LoanInstallmentRow>>> CreateLoanScheduleAsync(int loanId,
        DateOnly firstDueDate, int intervalDays = 30, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Payroll, PermissionAction.Edit))
            return Result.Failure<IReadOnlyList<LoanInstallmentRow>>(new Error("payroll.permission",
                "لا تملك صلاحية تعديل السلف"));
        if (intervalDays < 1)
            return Result.Failure<IReadOnlyList<LoanInstallmentRow>>(new Error("payroll.loan.interval",
                "الفاصل بين الأقساط لازم يكون يوم على الأقل"));

        var loan = await _db.Loans.FirstOrDefaultAsync(l => l.Id == loanId, cancellationToken);
        if (loan is null) return Result.Failure<IReadOnlyList<LoanInstallmentRow>>(
            new Error("payroll.loan", "السلفة غير موجودة"));
        if (loan.Status != "active")
            return Result.Failure<IReadOnlyList<LoanInstallmentRow>>(
                new Error("payroll.loan.closed", "السلفة مقفولة"));
        if (loan.InstallmentCount < 1)
            return Result.Failure<IReadOnlyList<LoanInstallmentRow>>(
                new Error("payroll.loan.count", "عدد الأقساط لازم يكون واحد على الأقل"));

        var exists = await _db.LoanInstallments.AnyAsync(i => i.LoanId == loanId, cancellationToken);
        if (exists)
            return Result.Failure<IReadOnlyList<LoanInstallmentRow>>(
                new Error("payroll.loan.scheduled", "السلفة ليها جدول أقساط بالفعل"));

        var rows = new List<LoanInstallment>(loan.InstallmentCount);
        var allocated = 0m;
        for (var seq = 1; seq <= loan.InstallmentCount; seq++)
        {
            var amount = seq == loan.InstallmentCount
                ? RoundingPolicy.Money(loan.Amount - allocated)
                : RoundingPolicy.Money(loan.Amount / loan.InstallmentCount);
            allocated = RoundingPolicy.Money(allocated + amount);

            rows.Add(new LoanInstallment
            {
                LoanId = loan.Id,
                Seq = seq,
                DueDate = firstDueDate.AddDays(intervalDays * (seq - 1)),
                Amount = amount,
                PaidAmount = 0m,
                Status = "due"
            });
        }

        _db.LoanInstallments.AddRange(rows);
        loan.InstallmentAmount = rows[0].Amount;
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("payroll.loan.schedule", nameof(Loan), loanId.ToString(),
            newValueJson: $"count={loan.InstallmentCount};first={firstDueDate:yyyy-MM-dd}",
            cancellationToken: cancellationToken);

        return Result.Success<IReadOnlyList<LoanInstallmentRow>>(rows
            .Select(r => new LoanInstallmentRow(r.Id, r.Seq, r.DueDate, r.Amount, r.PaidAmount, r.Status, null))
            .ToList());
    }

    public async Task<IReadOnlyList<LoanInstallmentRow>> LoanScheduleAsync(int loanId,
        CancellationToken cancellationToken = default)
    {
        var rows = await _db.LoanInstallments.AsNoTracking().Where(i => i.LoanId == loanId)
            .OrderBy(i => i.Seq).ToListAsync(cancellationToken);

        return rows.Select(r => new LoanInstallmentRow(r.Id, r.Seq, r.DueDate, r.Amount, r.PaidAmount, r.Status,
            r.PayrollRunId)).ToList();
    }

    /// <summary>كل السلف المفتوحة: المتبقي والقسط الجاي — لمتابعة الخصم.</summary>
    public async Task<IReadOnlyList<LoanRow>> OpenLoansAsync(CancellationToken cancellationToken = default)
    {
        var loans = await _db.Loans.AsNoTracking().Where(l => l.Status == "active").ToListAsync(cancellationToken);
        var employees = await _db.Employees.AsNoTracking()
            .ToDictionaryAsync(e => e.Id, e => e.FullName, cancellationToken);
        var installments = await _db.LoanInstallments.AsNoTracking().Where(i => i.Status != "paid")
            .OrderBy(i => i.DueDate).ToListAsync(cancellationToken);

        return loans.Select(l =>
        {
            var next = installments.FirstOrDefault(i => i.LoanId == l.Id);
            return new LoanRow(l.Id, l.EmployeeId, employees.GetValueOrDefault(l.EmployeeId, "—"), l.Amount,
                l.Remaining, l.Status, next?.DueDate, next?.Amount ?? l.InstallmentAmount);
        }).OrderBy(r => r.EmployeeName).ToList();
    }

    /// <summary>إغلاق سلفة اتسددت بالكامل — بيتنادى بعد أي سداد يدوي كمان.</summary>
    public async Task<Result> CloseLoanAsync(int loanId, CancellationToken cancellationToken = default)
    {
        var loan = await _db.Loans.FirstOrDefaultAsync(l => l.Id == loanId, cancellationToken);
        if (loan is null) return Result.Failure(new Error("payroll.loan", "السلفة غير موجودة"));
        if (loan.Remaining > 0m)
            return Result.Failure(new Error("payroll.loan.remaining",
                $"لسه على الموظف {(loan.Remaining).ToString("N2", CultureInfo.InvariantCulture)} من السلفة — ماينفعش تتقفل"));

        loan.Status = "closed";
        loan.ClosedAt = _clock.Today;

        var installments = await _db.LoanInstallments.Where(i => i.LoanId == loanId && i.Status != "paid")
            .ToListAsync(cancellationToken);
        foreach (var installment in installments)
        {
            installment.PaidAmount = installment.Amount;
            installment.Status = "paid";
        }

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("payroll.loan.close", nameof(Loan), loanId.ToString(),
            newValueJson: "status=closed", cancellationToken: cancellationToken);

        return Result.Success();
    }
}

/// <summary>قاعدة جزاء/مكافأة تلقائية.</summary>
public sealed record AdjustmentRuleRow(int Id, string Name, string Kind, string TriggerKind, decimal Threshold,
    decimal Amount, string Unit, bool IsActive);

/// <summary>جزاء أو مكافأة مقترحة من قاعدة — بتراجع قبل المسير.</summary>
public sealed record ProposedAdjustment(int EmployeeId, string EmployeeName, string RuleName, string Kind,
    decimal Amount, string Reason, DateOnly EffectiveDate);

/// <summary>
/// القسم ٨ — بند ١٤٥: قواعد الجزاء والمكافأة (٣ تأخيرات = جزاء، غياب بدون إذن = خصم يومين)،
/// والتطبيق بيولّد مقترحات بحالة pending لحد المراجعة قبل المسير.
/// </summary>
public sealed class HrAdjustmentService
{
    private readonly IAppDbContext _db;
    private readonly ICurrentUser _currentUser;
    private readonly IAuditWriter _audit;
    private readonly IClock _clock;

    public HrAdjustmentService(IAppDbContext db, ICurrentUser currentUser, IAuditWriter audit, IClock clock)
    {
        _db = db;
        _currentUser = currentUser;
        _audit = audit;
        _clock = clock;
    }

    public async Task<Result<EmployeeAdjustmentRule>> SaveRuleAsync(int? id, string name, string kind,
        string triggerKind, decimal threshold, decimal amount, string unit = "amount",
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Payroll, PermissionAction.Edit))
            return Result.Failure<EmployeeAdjustmentRule>(new Error("hr.permission",
                "لا تملك صلاحية تعديل قواعد الجزاء"));

        var triggers = new[] { "late_count", "absence_count" };
        if (!triggers.Contains(triggerKind))
            return Result.Failure<EmployeeAdjustmentRule>(new Error("hr.rule.trigger", "نوع المشغل غير معروف"));
        if (threshold <= 0m)
            return Result.Failure<EmployeeAdjustmentRule>(new Error("hr.rule.threshold", "الحد لازم يكون أكبر من صفر"));
        if (amount <= 0m)
            return Result.Failure<EmployeeAdjustmentRule>(new Error("hr.rule.amount", "قيمة الجزاء لازم تكون أكبر من صفر"));
        if (unit is not ("amount" or "day"))
            return Result.Failure<EmployeeAdjustmentRule>(new Error("hr.rule.unit", "الوحدة مبلغ أو أيام"));

        EmployeeAdjustmentRule rule;
        if (id is int ruleId)
        {
            var existing = await _db.EmployeeAdjustmentRules.FirstOrDefaultAsync(r => r.Id == ruleId,
                cancellationToken);
            if (existing is null)
                return Result.Failure<EmployeeAdjustmentRule>(new Error("hr.rule.missing", "القاعدة غير موجودة"));
            rule = existing;
        }
        else
        {
            rule = new EmployeeAdjustmentRule { CreatedAt = _clock.UtcNow };
            _db.EmployeeAdjustmentRules.Add(rule);
        }

        rule.Name = string.IsNullOrWhiteSpace(name) ? "قاعدة جزاء" : name.Trim();
        rule.Kind = kind == "bonus" ? "bonus" : "penalty";
        rule.TriggerKind = triggerKind;
        rule.Threshold = threshold;
        rule.Amount = RoundingPolicy.Money(amount);
        rule.Unit = unit;
        rule.IsActive = true;

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("hr.rule.save", nameof(EmployeeAdjustmentRule), rule.Id.ToString(),
            newValueJson: $"{rule.TriggerKind}>={rule.Threshold};{rule.Kind}={rule.Amount}{rule.Unit}",
            cancellationToken: cancellationToken);

        return Result.Success(rule);
    }

    public async Task<IReadOnlyList<AdjustmentRuleRow>> RulesAsync(CancellationToken cancellationToken = default) =>
        (await _db.EmployeeAdjustmentRules.AsNoTracking().OrderBy(r => r.Id).ToListAsync(cancellationToken))
        .Select(r => new AdjustmentRuleRow(r.Id, r.Name, r.Kind, r.TriggerKind, r.Threshold, r.Amount, r.Unit,
            r.IsActive))
        .ToList();

    /// <summary>
    /// أيام أساس خصم الغياب للفترة — من نفس الإعداد اللي المسير بيقراه (`HR.AbsenceDeductionBasis`).
    /// قاعدة الجزاء «يوم أجر» لازم تحسب يومها بنفس الأساس ده، مش بـ٣٠ ثابت.
    /// </summary>
    private async Task<int> AbsenceBasisDaysAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var settings = new SettingsService(_db);
        var stored = await settings.GetAsync(AdminSettingKeys.AbsenceDeductionBasis, cancellationToken);
        var key = PayrollService.NormalizeAbsenceBasis(stored) ?? PayrollPolicy.Default;

        var weekendRaw = await settings.GetAsync(SettingKeys.WeekendDay, cancellationToken);
        var weekendDay = int.TryParse(weekendRaw, System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var parsed) && parsed is >= 0 and <= 6
            ? parsed
            : 5;

        var daysInMonth = DateTime.DaysInMonth(from.Year, from.Month);
        var workingDays = AttendancePolicy.WorkingDaysInMonth(from.Year, from.Month, weekendDay);
        return Math.Max(1, PayrollPolicy.BasisDays(key, daysInMonth, workingDays));
    }

    /// <summary>
    /// تطبيق القواعد على شهر: بيحسب التأخيرات والغياب بدون إذن لكل موظف، ويولّد جزاءات
    /// بحالة pending — المراجعة قبل ما تدخل المسير.
    /// </summary>
    public async Task<Result<IReadOnlyList<ProposedAdjustment>>> ApplyRulesAsync(string month,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Payroll, PermissionAction.Edit))
            return Result.Failure<IReadOnlyList<ProposedAdjustment>>(new Error("hr.permission",
                "لا تملك صلاحية تطبيق قواعد الجزاء"));

        if (!DateTime.TryParseExact(month + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var start))
            return Result.Failure<IReadOnlyList<ProposedAdjustment>>(new Error("payroll.month",
                "الشهر يجب أن يكون بصيغة YYYY-MM"));

        var from = DateOnly.FromDateTime(start);
        var to = from.AddMonths(1).AddDays(-1);

        var rules = await _db.EmployeeAdjustmentRules.Where(r => r.IsActive).ToListAsync(cancellationToken);
        if (rules.Count == 0)
            return Result.Failure<IReadOnlyList<ProposedAdjustment>>(new Error("hr.rule.none",
                "مفيش قواعد جزاء مفعّلة — اعمل قاعدة الأول"));

        var employees = await _db.Employees.AsNoTracking().Where(e => !e.IsDeleted && e.Status == "active")
            .ToListAsync(cancellationToken);
        var attendance = await _db.Attendance.AsNoTracking()
            .Where(a => a.WorkDate >= from && a.WorkDate <= to).ToListAsync(cancellationToken);

        var basisDays = await AbsenceBasisDaysAsync(from, to, cancellationToken);

        // فهرسة الحضور والجزاءات الموجودة مرة واحدة: قبل كده كان سطر لكل موظف + استعلام لكل قاعدة
        // لكل موظف (٥٠٠٠ × ٣ استعلامات) — ٧.٢ ثانية على ٥٠٠٠ موظف.
        var attendanceByEmployee = attendance.ToLookup(a => a.EmployeeId);
        var existingKeys = (await _db.EmployeeAdjustments.AsNoTracking()
                .Where(a => a.Status != "rejected" && a.EffectiveDate >= from && a.EffectiveDate <= to)
                .Select(a => new { a.EmployeeId, a.Reason })
                .ToListAsync(cancellationToken))
            .Select(a => (a.EmployeeId, a.Reason))
            .ToHashSet();

        var proposals = new List<ProposedAdjustment>();
        foreach (var employee in employees)
        {
            var rows = attendanceByEmployee[employee.Id].ToList();
            var lateCount = rows.Count(r => r.LateMinutes > 0);
            var absenceCount = rows.Count(r => r.Status == "absent");

            foreach (var rule in rules)
            {
                var hits = rule.TriggerKind switch
                {
                    "late_count" => lateCount,
                    "absence_count" => absenceCount,
                    _ => 0
                };

                if (hits < rule.Threshold) continue;

                var times = (int)Math.Floor(hits / rule.Threshold);
                if (times <= 0) times = 1;

                // يوم الأجر على نفس أساس خصم الغياب اللي المسير بيمشي عليه (٢٦ / ٣٠ / أيام الشهر /
                // أيام العمل) — مش ٣٠ ثابت، وإلا نفس اليوم بيتخصم برقمين مختلفين في شاشتين.
                var dayRate = employee.BaseSalaryOrRate / basisDays;
                var amount = rule.Unit == "day"
                    ? RoundingPolicy.Money(dayRate * rule.Amount * times)
                    : RoundingPolicy.Money(rule.Amount * times);

                if (existingKeys.Contains((employee.Id, rule.Name))) continue;

                proposals.Add(new ProposedAdjustment(employee.Id, employee.FullName, rule.Name, rule.Kind, amount,
                    rule.TriggerKind == "late_count"
                        ? $"{rule.Name}: {lateCount} تأخير في {month}"
                        : $"{rule.Name}: {absenceCount} غياب بدون إذن في {month}",
                    to));
            }
        }

        return Result.Success<IReadOnlyList<ProposedAdjustment>>(proposals);
    }

    /// <summary>تثبيت المقترحات كجزاءات معلّقة (pending) للمراجعة والاعتماد.</summary>
    public async Task<Result<int>> CommitProposalsAsync(IReadOnlyList<ProposedAdjustment> proposals,
        CancellationToken cancellationToken = default)
    {
        if (proposals.Count == 0) return Result.Success(0);

        foreach (var proposal in proposals)
        {
            _db.EmployeeAdjustments.Add(new EmployeeAdjustment
            {
                EmployeeId = proposal.EmployeeId,
                Kind = proposal.Kind,
                Amount = proposal.Amount,
                Reason = proposal.RuleName,
                EffectiveDate = proposal.EffectiveDate,
                Status = "pending",
                CreatedAt = _clock.UtcNow
            });
        }

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("hr.rule.apply", nameof(EmployeeAdjustment), null,
            newValueJson: $"count={proposals.Count}", cancellationToken: cancellationToken);

        return Result.Success(proposals.Count);
    }

    /// <summary>الجزاءات والمكافآت المستنية مراجعة قبل المسير.</summary>
    public async Task<IReadOnlyList<(int Id, string EmployeeName, string Kind, decimal Amount, string Reason,
        DateOnly EffectiveDate, string Status)>> PendingAdjustmentsAsync(
        CancellationToken cancellationToken = default)
    {
        var rows = await (
            from adjustment in _db.EmployeeAdjustments.AsNoTracking()
            join employee in _db.Employees on adjustment.EmployeeId equals employee.Id
            where adjustment.Status == "pending"
            orderby adjustment.EffectiveDate descending
            select new { adjustment, employee.FullName }).Take(200).ToListAsync(cancellationToken);

        return rows.Select(r => (r.adjustment.Id, r.FullName, r.adjustment.Kind, r.adjustment.Amount,
            r.adjustment.Reason, r.adjustment.EffectiveDate, r.adjustment.Status)).ToList();
    }

    /// <summary>اعتماد أو رفض جزاء قبل المسير.</summary>
    public async Task<Result> DecideAsync(int adjustmentId, bool approve, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Payroll, PermissionAction.Edit))
            return Result.Failure(new Error("hr.permission", "لا تملك صلاحية اعتماد الجزاءات"));

        var adjustment = await _db.EmployeeAdjustments.FirstOrDefaultAsync(a => a.Id == adjustmentId,
            cancellationToken);
        if (adjustment is null) return Result.Failure(new Error("hr.adjustment.missing", "الجزاء غير موجود"));
        if (adjustment.Status != "pending")
            return Result.Failure(new Error("hr.adjustment.done", "الجزاء تم اعتماده أو رفضه بالفعل"));

        adjustment.Status = approve ? "approved" : "rejected";
        adjustment.ApprovedByUserId = _currentUser.UserId;
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("hr.adjustment.decide", nameof(EmployeeAdjustment), adjustmentId.ToString(),
            newValueJson: adjustment.Status, cancellationToken: cancellationToken);

        return Result.Success();
    }
}
