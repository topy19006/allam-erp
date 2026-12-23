using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record PayrollResult(PayrollRun Run, int Employees, int ProductionLogsLinked, decimal TotalNet);

/// <summary>
/// Monthly payroll. A fixed monthly salary is never recomputed from production logs, and a production
/// log can be paid only once: the payroll line id written on the log blocks a second payment.
/// </summary>
public sealed partial class PayrollService
{
    private readonly IAppDbContext _db;
    private readonly JournalPostingService _posting;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public PayrollService(IAppDbContext db, JournalPostingService posting, IAuditWriter audit,
        ICurrentUser currentUser, IClock clock)
    {
        _db = db;
        _posting = posting;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<Result<PayrollResult>> ComputeAsync(string month,
        string absenceBasis = AllamErp.Domain.Calculators.PayrollPolicy.CalendarDays,
        CancellationToken cancellationToken = default)
    {
        if (!DateTime.TryParseExact(month + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var monthStart))
            return Result.Failure<PayrollResult>(new Error("payroll.month", "الشهر يجب أن يكون بصيغة YYYY-MM"));

        var existing = await _db.PayrollRuns.FirstOrDefaultAsync(r => r.Month == month, cancellationToken);
        if (existing is not null)
            return Result.Failure<PayrollResult>(new Error("payroll.exists",
                existing.Status == "locked" ? "المسير مقفل" : "تم احتساب هذا الشهر بالفعل"));

        var start = DateOnly.FromDateTime(monthStart);
        var end = start.AddMonths(1).AddDays(-1);
        var monthDays = end.Day;

        var employees = await _db.Employees.Where(e => !e.IsDeleted && e.Status == "active")
            .ToListAsync(cancellationToken);
        if (employees.Count == 0)
            return Result.Failure<PayrollResult>(new Error("payroll.employees", "لا يوجد موظفون نشطون"));

        var unpaidLogs = await _db.ProductionLogs
            .Where(l => l.EmployeeId != null && l.PayrollLineId == null
                        && l.WorkDate >= start && l.WorkDate <= end)
            .ToListAsync(cancellationToken);

        var attendance = await _db.Attendance
            .Where(a => a.WorkDate >= start && a.WorkDate <= end)
            .ToListAsync(cancellationToken);

        var activeLoans = await _db.Loans.Where(l => l.Status == "active").ToListAsync(cancellationToken);

        // المكافآت والجزاءات المعتمدة في الشهر — كانت مش داخلة في المسير خالص.
        var adjustments = await _db.EmployeeAdjustments
            .Where(a => a.Status == "approved" && a.EffectiveDate >= start && a.EffectiveDate <= end)
            .ToListAsync(cancellationToken);

        // الورديات ومدخلات الضريبة والتأمينات: كلها من الإعدادات مش أرقام ثابتة في الكود.
        var shifts = await _db.Shifts.AsNoTracking().ToDictionaryAsync(s => s.Id, cancellationToken);
        var statutory = await LoadStatutoryAsync(cancellationToken);

        // أقساط السلف غير المسددة — الخصم في المسير بيمشي على الجدول مش على رقم تقديري.
        var openInstallments = await _db.LoanInstallments
            .Where(i => i.Status != "paid")
            .OrderBy(i => i.LoanId).ThenBy(i => i.Seq)
            .ToListAsync(cancellationToken);
        var touchedInstallments = new List<LoanInstallment>();

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        var run = new PayrollRun
        {
            Month = month,
            Status = "draft",
            CreatedAt = _clock.UtcNow
        };

        var linked = 0;
        foreach (var employee in employees)
        {
            var baseAmount = employee.PayType == "monthly" ? employee.BaseSalaryOrRate : 0m;

            var logs = unpaidLogs.Where(l => l.EmployeeId == employee.Id).ToList();
            var piecework = RoundingPolicy.Money(logs.Sum(l => l.Wage));

            var employeeAttendance = attendance.Where(a => a.EmployeeId == employee.Id).ToList();
            var overtime = OvertimeAmountFor(employee, employeeAttendance, shifts, statutory.MonthlyHours);

            var absenceDays = employeeAttendance.Count(a => a.Status == "absent");

            var employeeAdjustments = adjustments.Where(a => a.EmployeeId == employee.Id).ToList();
            var bonusAdjustments = RoundingPolicy.Money(employeeAdjustments
                .Where(a => a.Kind == "bonus").Sum(a => a.Amount));
            var penaltyAdjustments = RoundingPolicy.Money(employeeAdjustments
                .Where(a => a.Kind == "penalty").Sum(a => a.Amount));

            var loan = activeLoans.FirstOrDefault(l => l.EmployeeId == employee.Id);
            var dueInstallment = loan is null
                ? null
                : openInstallments.FirstOrDefault(i =>
                    i.LoanId == loan.Id && i.Status != "paid" && i.DueDate <= end);
            var loanDeduction = loan is null
                ? 0m
                : Math.Min(dueInstallment?.Amount ?? loan.InstallmentAmount, loan.Remaining);

            // سياسة القديم بالحرف: أساس الغياب (٢٦/٣٠/أيام الشهر/أيام العمل) وترحيل المديونية.
            var policy = AllamErp.Domain.Calculators.PayrollPolicy.CalculateNet(
                employee.PayType == "monthly" ? "monthly" : "piece",
                baseAmount, absenceDays, monthDays, workingDaysInMonth: 0, absenceBasis,
                pieceEarnings: piecework,
                bonus: RoundingPolicy.Money(overtime + employee.FixedAllowance + bonusAdjustments),
                otherDeductions: RoundingPolicy.Money(loanDeduction + penaltyAdjustments),
                previousDebt: 0m);

            var absence = policy.AbsenceDeduction;
            baseAmount = policy.BaseSalary;

            var gross = RoundingPolicy.Money(baseAmount + piecework + overtime + employee.FixedAllowance
                                             + bonusAdjustments);

            var (_, employeeInsurance, employerInsurance) = statutory.InsuranceEnabled
                ? PayrollTaxCalculator.SocialInsurance(gross, statutory.EmployeePct, statutory.EmployerPct,
                    statutory.MinWage, statutory.MaxWage)
                : (0m, 0m, 0m);

            var incomeTax = statutory.TaxEnabled
                ? PayrollTaxCalculator.MonthlyIncomeTax(RoundingPolicy.Money(gross - employeeInsurance),
                    statutory.Brackets, statutory.Exemption)
                : 0m;

            // الصافي = صافي السياسة ناقص الضريبة وحصة العامل في التأمينات (بحد أدنى صفر).
            var net = Math.Max(0m, RoundingPolicy.Money(policy.NetPay - incomeTax - employeeInsurance));

            if (baseAmount == 0m && piecework == 0m && net == 0m) continue;

            var line = new PayrollLine
            {
                EmployeeId = employee.Id,
                BaseAmount = baseAmount,
                PieceworkAmount = piecework,
                OvertimeAmount = overtime,
                AllowanceAmount = employee.FixedAllowance,
                BonusAmount = bonusAdjustments,
                OtherDeductions = penaltyAdjustments,
                LoanDeduction = RoundingPolicy.Money(loanDeduction),
                AbsenceDeduction = absence,
                GrossAmount = gross,
                IncomeTaxAmount = incomeTax,
                EmployeeInsuranceAmount = employeeInsurance,
                EmployerInsuranceAmount = employerInsurance,
                NetPay = net
            };

            run.Lines.Add(line);
            foreach (var log in logs)
            {
                log.PayrollLineId = 0; // bound after the line is saved
                linked++;
            }

            if (loan is not null && loanDeduction > 0m)
            {
                loan.Remaining = RoundingPolicy.Money(loan.Remaining - loanDeduction);
                if (loan.Remaining <= 0m)
                {
                    loan.Remaining = 0m;
                    loan.Status = "closed";
                    loan.ClosedAt = _clock.Today;
                }

                if (dueInstallment is not null)
                {
                    dueInstallment.PaidAmount = RoundingPolicy.Money(dueInstallment.PaidAmount + loanDeduction);
                    if (dueInstallment.PaidAmount >= dueInstallment.Amount) dueInstallment.Status = "paid";
                    touchedInstallments.Add(dueInstallment);
                }
            }
        }

        run.TotalGross = RoundingPolicy.Money(run.Lines.Sum(l => l.GrossAmount));
        run.TotalNet = RoundingPolicy.Money(run.Lines.Sum(l => l.NetPay));
        run.TotalTax = RoundingPolicy.Money(run.Lines.Sum(l => l.IncomeTaxAmount));
        run.TotalEmployeeInsurance = RoundingPolicy.Money(run.Lines.Sum(l => l.EmployeeInsuranceAmount));
        run.TotalEmployerInsurance = RoundingPolicy.Money(run.Lines.Sum(l => l.EmployerInsuranceAmount));
        _db.PayrollRuns.Add(run);
        await _db.SaveChangesAsync(cancellationToken);

        foreach (var installment in touchedInstallments) installment.PayrollRunId = run.Id;

        foreach (var employee in employees)
        {
            var line = run.Lines.FirstOrDefault(l => l.EmployeeId == employee.Id);
            if (line is null) continue;
            foreach (var log in unpaidLogs.Where(l => l.EmployeeId == employee.Id))
                log.PayrollLineId = line.Id;
        }

        var expenseId = await _posting.ResolveAccountIdAsync(AccountKeys.SalariesExpense, cancellationToken);
        var payableId = await _posting.ResolveAccountIdAsync(AccountKeys.SalariesPayable, cancellationToken);
        if (expenseId is null || payableId is null)
            return Result.Failure<PayrollResult>(new Error("payroll.mapping", "ربط الحسابات غير مكتمل"));

        var loansDeducted = RoundingPolicy.Money(run.Lines.Sum(l => l.LoanDeduction));
        var insuranceTotal = RoundingPolicy.Money(run.TotalEmployeeInsurance + run.TotalEmployerInsurance);

        // القيد: تكلفة العمالة (صافي + ضريبة + تأمينات + سلف) مقابل الالتزامات.
        var labourCost = RoundingPolicy.Money(run.TotalNet + run.TotalTax + insuranceTotal + loansDeducted);

        var journalLines = new List<JournalLineRequest>();
        if (labourCost > 0m)
            journalLines.Add(new JournalLineRequest(expenseId.Value, labourCost, 0m, null, $"مسير {month}"));
        if (run.TotalNet > 0m)
            journalLines.Add(new JournalLineRequest(payableId.Value, 0m, run.TotalNet, null, $"رواتب مستحقة {month}"));

        if (run.TotalTax > 0m)
        {
            var taxId = await _posting.ResolveAccountIdOrAsync(AccountKeys.IncomeTaxPayable,
                AccountKeys.SalariesPayable, cancellationToken);
            journalLines.Add(new JournalLineRequest(taxId!.Value, 0m, run.TotalTax, null,
                $"ضريبة كسب عمل مستحقة {month}"));
        }

        if (insuranceTotal > 0m)
        {
            var insuranceId = await _posting.ResolveAccountIdOrAsync(AccountKeys.SocialInsurancePayable,
                AccountKeys.SalariesPayable, cancellationToken);
            journalLines.Add(new JournalLineRequest(insuranceId!.Value, 0m, insuranceTotal, null,
                $"تأمينات مستحقة {month}"));
        }

        if (loansDeducted > 0m)
        {
            var loanId = await _posting.ResolveAccountIdAsync(AccountKeys.LoansReceivable, cancellationToken);
            if (loanId is not null)
                journalLines.Add(new JournalLineRequest(loanId.Value, 0m, loansDeducted, null,
                    $"خصم سلف من مسير {month}"));
            else
                journalLines.Add(new JournalLineRequest(payableId.Value, 0m, loansDeducted, null,
                    $"خصم سلف من مسير {month}"));
        }

        if (journalLines.Count >= 2)
        {
            var posted = await _posting.PostAsync(new PostJournalRequest(end, journalLines, "system",
                $"مسير رواتب {month}", nameof(PayrollRun), run.Id), cancellationToken);

            if (posted.IsFailure)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<PayrollResult>(posted.Error);
            }

            run.JournalEntryId = posted.Value.Id;
        }

        run.Status = "computed";
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("payroll.compute", nameof(PayrollRun), run.Id.ToString(),
            newValueJson: $"month={month};net={run.TotalNet};logs={linked}", cancellationToken: cancellationToken);

        return Result.Success(new PayrollResult(run, run.Lines.Count, linked, run.TotalNet));
    }

    public async Task<Result> LockAsync(int payrollRunId, CancellationToken cancellationToken = default)
    {
        var run = await _db.PayrollRuns.FirstOrDefaultAsync(r => r.Id == payrollRunId, cancellationToken);
        if (run is null) return Result.Failure(new Error("payroll.missing", "المسير غير موجود"));
        if (run.Status == "locked") return Result.Failure(new Error("payroll.locked", "المسير مقفل بالفعل"));

        run.Status = "locked";
        run.LockedAt = _clock.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("payroll.lock", nameof(PayrollRun), run.Id.ToString(),
            reason: $"إقفال مسير {run.Month}", cancellationToken: cancellationToken);
        return Result.Success();
    }

    /// <summary>Employees qualified for a stage, used by the production log screen filter.</summary>
    public async Task<List<(int EmployeeId, string Name, decimal PieceRate)>> EligibleEmployeesAsync(int stageId,
        CancellationToken cancellationToken = default)
    {
        var rates = await (
            from rate in _db.EmployeeStageRates
            join employee in _db.Employees on rate.EmployeeId equals employee.Id
            where rate.StageId == stageId && !employee.IsDeleted && employee.Status == "active"
            select new { employee.Id, employee.FullName, rate.PieceRate }).ToListAsync(cancellationToken);

        return rates.Select(r => (r.Id, r.FullName, r.PieceRate)).ToList();
    }

    /// <summary>Worker productivity profile for a period: good pieces, defects and wages by stage.</summary>
    public async Task<List<(string Stage, int Good, int Defect, decimal Wage)>> WorkerProfileAsync(int employeeId,
        DateOnly fromDate, DateOnly toDate, CancellationToken cancellationToken = default)
    {
        var rows = await (
            from log in _db.ProductionLogs
            join stage in _db.ProductionStages on log.StageId equals stage.Id
            where log.EmployeeId == employeeId && log.WorkDate >= fromDate && log.WorkDate <= toDate
            group log by stage.Name into g
            select new { Stage = g.Key, Good = g.Sum(x => x.QtyGood), Defect = g.Sum(x => x.QtyDefect), Wage = g.Sum(x => x.Wage) })
            .ToListAsync(cancellationToken);

        return rows.Select(r => (r.Stage, r.Good, r.Defect, RoundingPolicy.Money(r.Wage))).ToList();
    }
}
