using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>تفصيل قسيمة الراتب: كل بند ومعه رصيد الإجازات والسلف المتبقي.</summary>
public sealed record PayslipDetail(int PayrollRunId, string Month, int EmployeeId, string EmployeeCode,
    string EmployeeName, string Department, string JobTitle, decimal Base, decimal Piecework, decimal Overtime,
    decimal Allowance, decimal Bonus, decimal Gross, decimal Absence, decimal Penalty, decimal Loan,
    decimal IncomeTax, decimal EmployeeInsurance, decimal EmployerInsurance, decimal Net, decimal LeaveAvailable,
    decimal LeaveUsed, decimal LoanRemaining, decimal Disbursed);

/// <summary>سطر ملف التحويل البنكي.</summary>
public sealed record BankTransferRow(int EmployeeId, string Code, string Name, string? BankName, string? Account,
    string? Iban, decimal Amount, string Reference, string Month);

/// <summary>
/// القسم ٨ — بنود ١٤٦ و١٤٧: قسيمة راتب مفصّلة (مع رصيد الإجازات والسلف) وملف تحويل بنكي للمرتبات.
/// </summary>
public sealed class PayslipService
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    public PayslipService(IAppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task<PayslipDetail?> PayslipAsync(int payrollRunId, int employeeId,
        CancellationToken cancellationToken = default)
    {
        var run = await _db.PayrollRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == payrollRunId, cancellationToken);
        if (run is null) return null;

        var line = await _db.PayrollLines.AsNoTracking()
            .FirstOrDefaultAsync(l => l.PayrollRunId == payrollRunId && l.EmployeeId == employeeId, cancellationToken);
        if (line is null) return null;

        var employee = await _db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == employeeId, cancellationToken);
        var year = int.TryParse(run.Month[..4], out var parsed) ? parsed : _clock.Today.Year;

        var leave = await _db.LeaveBalances.AsNoTracking()
            .FirstOrDefaultAsync(b => b.EmployeeId == employeeId && b.Year == year, cancellationToken);

        var loan = await _db.Loans.AsNoTracking()
            .Where(l => l.EmployeeId == employeeId && l.Status == "active")
            .OrderByDescending(l => l.Id).FirstOrDefaultAsync(cancellationToken);

        return new PayslipDetail(run.Id, run.Month, employeeId, employee?.Code ?? "—",
            employee?.FullName ?? "—", employee?.Department ?? "—", employee?.JobTitle ?? "—",
            line.BaseAmount, line.PieceworkAmount, line.OvertimeAmount, line.AllowanceAmount, line.BonusAmount,
            line.GrossAmount, line.AbsenceDeduction, line.OtherDeductions, line.LoanDeduction,
            line.IncomeTaxAmount, line.EmployeeInsuranceAmount, line.EmployerInsuranceAmount, line.NetPay,
            leave?.AvailableDays ?? 0m, leave?.UsedDays ?? 0m, loan?.Remaining ?? 0m, line.DisbursedAmount);
    }

    /// <summary>قسايم المسير كله — للطباعة أو التصدير مرة واحدة.</summary>
    public async Task<IReadOnlyList<PayslipDetail>> RunPayslipsAsync(int payrollRunId,
        CancellationToken cancellationToken = default)
    {
        var lines = await _db.PayrollLines.AsNoTracking().Where(l => l.PayrollRunId == payrollRunId)
            .Select(l => l.EmployeeId).ToListAsync(cancellationToken);

        var result = new List<PayslipDetail>(lines.Count);
        foreach (var employeeId in lines)
        {
            var payslip = await PayslipAsync(payrollRunId, employeeId, cancellationToken);
            if (payslip is not null) result.Add(payslip);
        }

        return result.OrderBy(r => r.EmployeeName).ToList();
    }

    /// <summary>
    /// ملف التحويل البنكي: صف لكل موظف بمبلغه ومرجعه ورقم المسير،
    /// للموظفين اللي ليهم حساب بنكي مسجّل (أو الكل لو طلبت).
    /// </summary>
    public async Task<IReadOnlyList<BankTransferRow>> BankTransferFileAsync(int payrollRunId, bool onlyWithAccount = true,
        CancellationToken cancellationToken = default)
    {
        var run = await _db.PayrollRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == payrollRunId, cancellationToken);
        if (run is null) return Array.Empty<BankTransferRow>();

        var rows = await (
            from line in _db.PayrollLines.AsNoTracking()
            join employee in _db.Employees.AsNoTracking() on line.EmployeeId equals employee.Id
            where line.PayrollRunId == payrollRunId && line.NetPay > 0m
            select new { line, employee }).ToListAsync(cancellationToken);

        return rows
            .Where(r => !onlyWithAccount
                        || !string.IsNullOrWhiteSpace(r.employee.Iban)
                        || !string.IsNullOrWhiteSpace(r.employee.BankAccount))
            .Select(r => new BankTransferRow(r.employee.Id, r.employee.Code, r.employee.FullName,
                r.employee.BankName, r.employee.BankAccount, r.employee.Iban, r.line.NetPay,
                $"PAY-{run.Month}-{r.employee.Code}", run.Month))
            .OrderBy(r => r.Name)
            .ToList();
    }
}

/// <summary>
/// القسم ٨ — بند ١٥٢: مخالصة نهاية الخدمة بحساب كامل: مستحقات، إجازات غير مستخدمة،
/// مكافأة نهاية الخدمة، سلف متبقية، وعهدة لم ترجع.
/// </summary>
public sealed class SettlementService
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private readonly SettingsService _settings;

    public SettlementService(IAppDbContext db, IClock clock, SettingsService settings)
    {
        _db = db;
        _clock = clock;
        _settings = settings;
    }

    /// <summary>
    /// حساب المخالصة في تاريخ. النسب (معامل المكافأة وأيام الإجازة) من الإعدادات،
    /// والنتيجة سطور مفصّلة تنفع للطباعة والتوقيع.
    /// </summary>
    public async Task<SettlementResult?> CalculateAsync(int employeeId, DateOnly? asOf = null,
        CancellationToken cancellationToken = default)
    {
        var date = asOf ?? _clock.Today;
        var employee = await _db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == employeeId && !e.IsDeleted, cancellationToken);
        if (employee is null) return null;

        var lastWage = employee.BaseSalaryOrRate;
        var years = PayrollTaxCalculator.YearsOfService(employee.HireDate, date);

        var first5 = await _settings.GetDecimalAsync(SettingKeys.EndOfServiceFirst5Months, 0.5m, cancellationToken);
        var after5 = await _settings.GetDecimalAsync(SettingKeys.EndOfServiceAfter5Months, 1m, cancellationToken);
        var award = PayrollTaxCalculator.EndOfServiceAward(lastWage, years, first5, after5);

        var leave = await _db.LeaveBalances.AsNoTracking()
            .FirstOrDefaultAsync(b => b.EmployeeId == employeeId && b.Year == date.Year, cancellationToken);
        var leaveDays = leave?.AvailableDays ?? 0m;
        var dayRate = lastWage > 0m ? lastWage / 30m : 0m;
        var leaveValue = RoundingPolicy.Money(Math.Max(0m, leaveDays) * dayRate);

        var yearStart = new DateOnly(date.Year, 1, 1);
        var adjustments = await _db.EmployeeAdjustments.AsNoTracking()
            .Where(a => a.EmployeeId == employeeId && a.Status == "approved"
                        && a.EffectiveDate >= yearStart && a.EffectiveDate <= date)
            .ToListAsync(cancellationToken);

        var bonuses = RoundingPolicy.Money(adjustments.Where(a => a.Kind == "bonus").Sum(a => a.Amount));
        var penalties = RoundingPolicy.Money(adjustments.Where(a => a.Kind == "penalty").Sum(a => a.Amount));

        var loanRemaining = RoundingPolicy.Money(await _db.Loans.AsNoTracking()
            .Where(l => l.EmployeeId == employeeId && l.Status == "active")
            .SumAsync(l => (decimal?)l.Remaining, cancellationToken) ?? 0m);

        // العهدة المفتوحة باسم الموظف: الكمية المتبقية × تكلفتها.
        var custodyLines = await (
            from custody in _db.WorkshopCustodies.AsNoTracking()
            join line in _db.WorkshopCustodyLines.AsNoTracking() on custody.Id equals line.CustodyId
            where custody.Status == "open" && custody.CustodianName == employee.FullName
            select new { line.Qty, line.ReturnedQty, line.ConsumedQty, line.UnitCost }).ToListAsync(cancellationToken);

        var custodyValue = RoundingPolicy.Money(custodyLines.Sum(l =>
            Math.Max(0m, l.Qty - l.ReturnedQty - l.ConsumedQty) * l.UnitCost));

        var lines = new List<SettlementLine>
        {
            new("راتب آخر شهر", lastWage, true),
            new($"بدل إجازات غير مستخدمة ({leaveDays:N1} يوم)", leaveValue, true),
            new($"مكافأة نهاية الخدمة ({years:N2} سنة)", award, true),
            new("مكافآت معتمدة", bonuses, true),
            new("جزاءات معتمدة", penalties, false),
            new("سلف متبقية", loanRemaining, false),
            new("عهدة لم ترجع", custodyValue, false)
        };

        var net = RoundingPolicy.Money(lines.Sum(l => l.IsEarning ? l.Amount : -l.Amount));

        return new SettlementResult(employeeId, employee.FullName, date, lastWage, years, leaveDays, leaveValue,
            award, bonuses, penalties, loanRemaining, custodyValue, net, lines);
    }

    /// <summary>
    /// تنفيذ التصفية: الموظف بيتقفل، والسلف بتتقفل، والعهدة بتتصفّر —
    /// بعد ما المستخدم يشوف المخالصة ويطبعها ويتوقّع.
    /// </summary>
    public async Task<Result> FinalizeAsync(int employeeId, DateOnly date, string exitReason,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(exitReason))
            return Result.Failure(new Error("hr.settlement.reason", "سبب الخروج مطلوب"));

        var employee = await _db.Employees.FirstOrDefaultAsync(e => e.Id == employeeId && !e.IsDeleted,
            cancellationToken);
        if (employee is null) return Result.Failure(new Error("hr.employee", "الموظف غير موجود"));

        var settlement = await CalculateAsync(employeeId, date, cancellationToken);
        if (settlement is null) return Result.Failure(new Error("hr.employee", "الموظف غير موجود"));

        employee.Status = "terminated";
        employee.TerminationDate = date;
        employee.TerminationReason = exitReason;

        _db.EmployeeJobHistory.Add(new EmployeeJobHistory
        {
            EmployeeId = employeeId,
            EventKind = "terminated",
            EventDate = date,
            Title = employee.JobTitle,
            Department = employee.Department,
            Note = $"{exitReason} — صافي المخالصة {settlement.NetSettlement:N2}",
            CreatedAt = _clock.UtcNow
        });

        var loans = await _db.Loans.Where(l => l.EmployeeId == employeeId && l.Status == "active")
            .ToListAsync(cancellationToken);
        foreach (var loan in loans)
        {
            loan.Status = "settled";
            loan.Remaining = 0m;
            loan.ClosedAt = date;
        }

        var contracts = await _db.EmployeeContracts
            .Where(c => c.EmployeeId == employeeId && c.Status == "active").ToListAsync(cancellationToken);
        foreach (var contract in contracts) contract.Status = "expired";

        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
