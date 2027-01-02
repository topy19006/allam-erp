using System.Globalization;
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
    private readonly JournalPostingService _posting;
    private readonly IAuditWriter _audit;

    public SettlementService(IAppDbContext db, IClock clock, SettingsService settings,
        JournalPostingService posting, IAuditWriter audit)
    {
        _db = db;
        _clock = clock;
        _settings = settings;
        _posting = posting;
        _audit = audit;
    }

    /// <summary>
    /// حساب المخالصة في تاريخ. النسب (معامل المكافأة وحد الشهور) من نفس إعدادات مسير الرواتب،
    /// والنتيجة سطور مفصّلة تنفع للطباعة والتوقيع.
    /// قبل كده كانت الشاشة بتقرا مفتاحين تانيين (٠٫٥ شهر عن السنة الأولى و١ بعدها) من غير حد أقصى،
    /// فكانت بتطلع نص المكافأة اللي المسير بيعتمدها — نفس العامل، نفس التاريخ، رقمين مختلفين.
    /// </summary>
    /// <summary>
    /// أيام أساس خصم الغياب — من نفس الإعداد اللي المسير بيقراه (<c>HR.AbsenceDeductionBasis</c>)،
    /// والافتراضي ٢٦ يوم. أي حساب رواتب بيقسم على الأيام لازم يعدّي من هنا.
    /// </summary>
    private async Task<int> AbsenceBasisDaysAsync(DateOnly day, CancellationToken cancellationToken)
    {
        var stored = await _settings.GetAsync(AdminSettingKeys.AbsenceDeductionBasis, cancellationToken);
        var key = PayrollService.NormalizeAbsenceBasis(stored) ?? PayrollPolicy.Default;

        var weekendRaw = await _settings.GetAsync(SettingKeys.WeekendDay, cancellationToken);
        var weekendDay = int.TryParse(weekendRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                         && parsed is >= 0 and <= 6
            ? parsed
            : 5;

        var daysInMonth = DateTime.DaysInMonth(day.Year, day.Month);
        var workingDays = AttendancePolicy.WorkingDaysInMonth(day.Year, day.Month, weekendDay);
        return Math.Max(1, PayrollPolicy.BasisDays(key, daysInMonth, workingDays));
    }

    public async Task<SettlementResult?> CalculateAsync(int employeeId, DateOnly? asOf = null,
        CancellationToken cancellationToken = default)
    {
        var date = asOf ?? _clock.Today;
        var employee = await _db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == employeeId && !e.IsDeleted, cancellationToken);
        if (employee is null) return null;

        // الأجر المعتمد في المكافأة = الأساسي + البدل الثابت (نفس اللي المسير بيحسب عليه المخصص).
        var monthlyWage = RoundingPolicy.Money(employee.BaseSalaryOrRate + employee.FixedAllowance);

        // آخر شهر بيتناسب على **آخر يوم عمل من سجل الحضور**. الشهر الكامل مش قاعدة — ده سلوك افتراضي
        // كان بيدفع شهر كامل لحد خرج يوم ٣. ولو مفيش سجل حضور في شهر الخروج مفيش رقم نتناسب عليه،
        // فبنحسب شهر كامل والشاشة بتقول السبب بدل ما تختار رقم من عندها.
        var monthStart = new DateOnly(date.Year, date.Month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        var lastWorkDay = await _db.Attendance.AsNoTracking()
            .Where(a => a.EmployeeId == employeeId && a.WorkDate >= monthStart && a.WorkDate <= monthEnd)
            .MaxAsync(a => (DateOnly?)a.WorkDate, cancellationToken);
        // أساس الأيام = نفس أساس المسير (HR.AbsenceDeductionBasis: ٢٦ / ٣٠ / أيام الشهر / أيام العمل،
        // والافتراضي ٢٦ يوم — نفس calculate_payroll_net_with_policy في المشروع القديم).
        // قبل كده كان بيقسم على أيام الشهر الميلادي، فنفس الموظف كان له يومية مختلفة في التسوية
        // والمسير: خصم غياب على ٢٦ يوم وتناسب خروج على ٣٠/٣١.
        var daysInMonth = DateTime.DaysInMonth(date.Year, date.Month);
        var basisDays = await AbsenceBasisDaysAsync(date, cancellationToken);
        var wageDays = Math.Min(lastWorkDay?.Day ?? basisDays, basisDays);
        var fullMonth = lastWorkDay is null;
        var lastWage = fullMonth || wageDays >= basisDays
            ? monthlyWage
            : RoundingPolicy.Money(monthlyWage * wageDays / basisDays);

        // تاريخ تعيين فاضي (القيمة الافتراضية ٠٠٠١) كان هيدّي خدمة ٢٠٢٥ سنة ⇒ مكافأة بالسقف
        // (٢٤ شهر). الرقم ده فلوس بتتدفع، فبنوقف المكافأة ونقول السبب في سطر على الشاشة،
        // بدل ما نطلع رقم مقنع ومحدش يعرف منين جه.
        var hireDateRecorded = employee.HireDate.Year >= 1900;
        var years = hireDateRecorded ? EndOfServiceCalculator.YearsOfService(employee.HireDate, date) : 0m;

        var first5 = await _settings.GetDecimalAsync(AdminSettingKeys.EndOfServiceFirstFiveYearsMonths,
            EndOfServiceCalculator.DefaultFirstFiveYearsMonthsPerYear, cancellationToken);
        var after5 = await _settings.GetDecimalAsync(AdminSettingKeys.EndOfServiceAfterFiveYearsMonths,
            EndOfServiceCalculator.DefaultAfterFiveYearsMonthsPerYear, cancellationToken);
        var maxMonths = await _settings.GetDecimalAsync(AdminSettingKeys.EndOfServiceMaxMonths,
            EndOfServiceCalculator.DefaultMaxMonths, cancellationToken);
        var award = hireDateRecorded
            ? EndOfServiceCalculator.Calculate(employee.HireDate, date, monthlyWage, first5, after5, maxMonths)
            : 0m;

        var leave = await _db.LeaveBalances.AsNoTracking()
            .FirstOrDefaultAsync(b => b.EmployeeId == employeeId && b.Year == date.Year, cancellationToken);
        // مفيش صف رصيد للسنة ≠ رصيد صفر. الصف بيتعمل بالترحيل اليدوي (CarryForwardAsync)، فمخالصة
        // في أول السنة كانت بتدفع صفر إجازات وهي شايفة «0» كأنه الحقيقة — والفرق فلوس الموظف.
        var leaveBalanceMissing = leave is null;
        var leaveDays = leave?.AvailableDays ?? 0m;
        var dayRate = monthlyWage > 0m ? monthlyWage / 30m : 0m;
        var leaveValue = RoundingPolicy.Money(Math.Max(0m, leaveDays) * dayRate);

        // المكافآت والجزاءات المعتمدة اللي **لسه ما اتحسبتش في مخالصة**، أي تاريخ قبل يوم المخالصة.
        // قبل كده كان فيه شرط «من أول يناير سنة المخالصة»، فمكافأة معتمدة في ديسمبر كانت تختفي من
        // مخالصة يناير — والموظف يمشي من غير فلوسه. اللي اتحسب قبل كده بقى حالته «settled»
        // (بيتعلّم في الاعتماد)، فمفيش دفع مزدوج.
        var adjustments = await _db.EmployeeAdjustments.AsNoTracking()
            .Where(a => a.EmployeeId == employeeId && a.Status == "approved" && a.EffectiveDate <= date)
            .ToListAsync(cancellationToken);

        // المكافأة اللي المسير رحّلها خلاص مش مستحقة تاني، والمخالصة بتوريها «مدفوعة في مسير رقم X»
        // بدل ما تحسبها. والجزاء: الباقي منه بس — اللي المسير خصمه (DeductedAmount) مايتخصمش مرتين.
        var paidRunIds = await PayrollPaidAdjustments.PostedRunIdsAsync(_db, cancellationToken);
        var paidBonuses = adjustments
            .Where(a => a.Kind == "bonus" && PayrollPaidAdjustments.IsPaid(a, paidRunIds)).ToList();
        var bonuses = RoundingPolicy.Money(adjustments
            .Where(a => a.Kind == "bonus" && !PayrollPaidAdjustments.IsPaid(a, paidRunIds))
            .Sum(a => a.Amount));
        var penalties = RoundingPolicy.Money(adjustments
            .Where(a => a.Kind == "penalty")
            .Sum(a => Math.Max(0m, a.Amount - a.DeductedAmount)));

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
            // سبب نقص الرصيد بيتكتب على **سطر الإجازات** نفسه. قبل كده كان بيحل محل سطر المكافآت
            // ويصفّرها، فالموظف كان بيخسر مكافأة معتمدة لأن الإدارة ما رحّلتش الإجازات — خصم على
            // غلطة حد تاني، والقيد اللي بيتحوّل للحسابات كان بيطلع ناقص بنفس المبلغ.
            new(leaveBalanceMissing
                    ? "بدل إجازات غير مستخدمة — رصيد السنة مش مرحّل، شغّل ترحيل الإجازات وأعد الحساب"
                    : $"بدل إجازات غير مستخدمة ({(leaveDays).ToString("N1", CultureInfo.InvariantCulture)} يوم)",
                leaveValue, true),
            new(hireDateRecorded
                    ? $"مكافأة نهاية الخدمة ({(years).ToString("N2", CultureInfo.InvariantCulture)} سنة)"
                    : "مكافأة نهاية الخدمة — تاريخ التعيين مش مسجّل، سجّله وأعد الحساب",
                award, true),
            new("مكافآت معتمدة", bonuses, true),
            new("جزاءات معتمدة", penalties, false),
            new("سلف متبقية", loanRemaining, false),
            new("عهدة لم ترجع", custodyValue, false)
        };

        // المكافآت المدفوعة بتفضل على الشاشة بسطر بيقول مسيرها — مش بتختفي، ومش بتتحسب.
        lines.AddRange(paidBonuses
            .GroupBy(b => b.PayrollRunId!.Value)
            .OrderBy(g => g.Key)
            .Select(g => new SettlementLine(
                $"مكافأة مدفوعة في مسير رقم {g.Key} — مش محسوبة هنا ({(g.Sum(b => b.Amount)).ToString("N2", CultureInfo.InvariantCulture)})",
                0m, true)));

        var net = RoundingPolicy.Money(lines.Sum(l => l.IsEarning ? l.Amount : -l.Amount));

        // شهور الأجر اللي المكافأة اتحسبت عليها: (مكافأة ÷ أجر) = عدد الشهور. بتتعرض على الشاشة جنب المكافأة
        // عشان القارئ يشوف المدة × الشهور بدل رقم كبير مالوش تفسير.
        var awardMonths = hireDateRecorded && monthlyWage > 0m ? RoundingPolicy.Round(award / monthlyWage, 2) : 0m;

        return new SettlementResult(employeeId, employee.FullName, date, lastWage, years, leaveDays, leaveValue,
            award, bonuses, penalties, loanRemaining, custodyValue, net, lines, awardMonths, leaveBalanceMissing,
            wageDays, daysInMonth, fullMonth,
            RoundingPolicy.Money(paidBonuses.Sum(b => b.Amount)),
            paidBonuses.Select(b => b.PayrollRunId!.Value).Distinct().OrderBy(id => id).ToList());
    }

    /// <summary>
    /// تنفيذ التصفية: الموظف بيتقفل، والسلف بتتقفل، والعهدة بتتصفّر —
    /// وكل ده بقيد واحد متوازن على الدفاتر (المستحقات مصروف، والمكافأة من المخصص والباقي مصروف،
    /// والسلف والعهدة بيتخصموا من المستحق، والصافي على الرواتب المستحقة أو الخزنة لو اتدفع نقدًا).
    /// </summary>
    public async Task<Result> FinalizeAsync(int employeeId, DateOnly date, string exitReason,
        int? cashBoxId = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(exitReason))
            return Result.Failure(new Error("hr.settlement.reason", "سبب الخروج مطلوب"));

        var employee = await _db.Employees.FirstOrDefaultAsync(e => e.Id == employeeId && !e.IsDeleted,
            cancellationToken);
        if (employee is null) return Result.Failure(new Error("hr.employee", "الموظف غير موجود"));

        // حارس التكرار: الموظف اللي اتعملت له مخالصة مابيتعملش له قيد تاني. القيد بيصرّف فلوس،
        // وفيه زرار تنفيذ في أكتر من شاشة — فالحارس مكانه الخدمة، مش الشاشة. الرسالة بتقول تاريخ
        // المخالصة القديمة، والتصحيح بيمشي على عكس القيد مش على قيد جديد.
        if (employee.TerminationDate is DateOnly settledOn)
            return Result.Failure(new Error("hr.settlement.already",
                $"الموظف ده اتعملت له مخالصة بتاريخ {settledOn:dd/MM/yyyy} — مينفعش يتعمل قيد مخالصة تاني. " +
                "لو محتاج تصحيح، اعكس قيد المخالصة الأول."));

        var settlement = await CalculateAsync(employeeId, date, cancellationToken);
        if (settlement is null) return Result.Failure(new Error("hr.employee", "الموظف غير موجود"));

        var salariesExpense = await _posting.ResolveAccountIdAsync(AccountKeys.SalariesExpense, cancellationToken);
        var payable = await _posting.ResolveAccountIdAsync(AccountKeys.SalariesPayable, cancellationToken);
        var provision = await _posting.ResolveAccountIdAsync(AccountKeys.EndOfServiceProvision, cancellationToken);
        var eosExpense = await _posting.ResolveAccountIdAsync(AccountKeys.EndOfServiceExpense, cancellationToken);
        var loans = await _posting.ResolveAccountIdAsync(AccountKeys.LoansReceivable, cancellationToken);
        var recovery = await _posting.ResolveAccountIdAsync(AccountKeys.OperatingExpenses, cancellationToken);
        if (salariesExpense is null || payable is null || provision is null || eosExpense is null
            || loans is null || recovery is null)
            return Result.Failure(new Error("hr.settlement.mapping", "ربط حسابات المخالصة غير مكتمل"));

        CashBox? box = null;
        if (cashBoxId is { } boxId)
        {
            box = await _db.CashBoxes.FirstOrDefaultAsync(b => b.Id == boxId, cancellationToken);
            if (box is null) return Result.Failure(new Error("hr.settlement.cashbox", "الخزنة غير موجودة"));
            if (box.Balance < settlement.NetSettlement)
                return Result.Failure(new Error("hr.settlement.cashbox",
                    $"رصيد الخزنة {(box.Balance).ToString("N2", CultureInfo.InvariantCulture)} أقل من صافي المخالصة {(settlement.NetSettlement).ToString("N2", CultureInfo.InvariantCulture)}"));
        }

        var cashAccount = box is null
            ? null
            : await _db.Accounts.Where(a => a.Code == box.AccountCode).Select(a => (int?)a.Id)
                .FirstOrDefaultAsync(cancellationToken);
        if (box is not null && cashAccount is null)
            return Result.Failure(new Error("hr.settlement.cashbox", "حساب الخزينة غير موجود"));

        var provisionBalance = RoundingPolicy.Money(await (
            from line in _db.JournalLines
            join entry in _db.JournalEntries on line.JournalEntryId equals entry.Id
            where entry.IsPosted && line.AccountId == provision.Value
            select line.Credit - line.Debit).SumAsync(cancellationToken));
        var provisionUsed = Math.Min(settlement.EndOfServiceAward, Math.Max(0m, provisionBalance));
        var awardExpense = RoundingPolicy.Money(settlement.EndOfServiceAward - provisionUsed);

        var earnings = RoundingPolicy.Money(settlement.LastWage + settlement.LeaveValue + settlement.Bonuses);
        var earningsAfterPenalties = RoundingPolicy.Money(earnings - settlement.Penalties);
        var owed = RoundingPolicy.Money(earningsAfterPenalties + settlement.EndOfServiceAward);
        var offsets = RoundingPolicy.Money(settlement.LoanRemaining + settlement.CustodyValue);
        var netDue = RoundingPolicy.Money(owed - offsets);

        var lines = new List<JournalLineRequest>();
        if (earningsAfterPenalties > 0m)
            lines.Add(new JournalLineRequest(salariesExpense.Value, earningsAfterPenalties, 0m, null,
                $"مخالصة {employee.FullName}"));
        if (provisionUsed > 0m)
            lines.Add(new JournalLineRequest(provision.Value, provisionUsed, 0m, null, "مكافأة نهاية خدمة من المخصص"));
        if (awardExpense > 0m)
            lines.Add(new JournalLineRequest(eosExpense.Value, awardExpense, 0m, null, "مكافأة نهاية خدمة"));
        // الرواتب المستحقة بتتكتب بسطر واحد صافي (مدين أو دائن) — القيد الواحد مابيقبلش نفس الحساب مرتين.
        var payableNet = RoundingPolicy.Money(owed - offsets - (cashAccount is null ? 0m : netDue));
        if (payableNet > 0m)
            lines.Add(new JournalLineRequest(payable.Value, 0m, payableNet, null, $"مستحقات مخالصة {employee.FullName}"));
        if (payableNet < 0m)
            lines.Add(new JournalLineRequest(payable.Value, -payableNet, 0m, null, $"خصم سلف وعهدة من مخالصة {employee.FullName}"));
        if (settlement.LoanRemaining > 0m)
            lines.Add(new JournalLineRequest(loans.Value, 0m, settlement.LoanRemaining, null, "إقفال سلفة على المخالصة"));
        if (settlement.CustodyValue > 0m)
            lines.Add(new JournalLineRequest(recovery.Value, 0m, settlement.CustodyValue, null, "عهدة لم ترجع — استرداد"));
        if (cashAccount is not null && netDue > 0m)
            lines.Add(new JournalLineRequest(cashAccount.Value, 0m, netDue, null, "صرف المخالصة من الخزنة"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        if (lines.Count > 0)
        {
            var posted = await _posting.PostAsync(new PostJournalRequest(date, lines, "system",
                $"مخالصة نهاية خدمة {employee.FullName}", nameof(Employee), employee.Id), cancellationToken);
            if (posted.IsFailure)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure(posted.Error);
            }
        }

        if (box is not null) box.Balance = RoundingPolicy.Money(box.Balance - netDue);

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
            Note = $"{exitReason} — صافي المخالصة {(settlement.NetSettlement).ToString("N2", CultureInfo.InvariantCulture)}",
            CreatedAt = _clock.UtcNow
        });

        var openLoans = await _db.Loans.Where(l => l.EmployeeId == employeeId && l.Status == "active")
            .ToListAsync(cancellationToken);
        foreach (var loan in openLoans)
        {
            loan.Status = "settled";
            loan.Remaining = 0m;
            loan.ClosedAt = date;
        }

        var contracts = await _db.EmployeeContracts
            .Where(c => c.EmployeeId == employeeId && c.Status == "active").ToListAsync(cancellationToken);
        foreach (var contract in contracts) contract.Status = "expired";

        // نفس المكافآت/الجزاءات اللي دخلت المخالصة دي بتتعلّم «settled»: من غير العلامة دي،
        // إعادة الاعتماد أو مخالصة تانية كانت هتدفعها تاني، والمسير كان هيفضل يخصم الجزاء بعد ما اتصفّى.
        var settledAdjustments = await _db.EmployeeAdjustments
            .Where(a => a.EmployeeId == employeeId && a.Status == "approved" && a.EffectiveDate <= date)
            .ToListAsync(cancellationToken);
        foreach (var adjustment in settledAdjustments) adjustment.Status = "settled";

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("hr.settlement", nameof(Employee), employeeId.ToString(),
            newValueJson: $"net={settlement.NetSettlement};award={settlement.EndOfServiceAward};" +
                          $"provision={provisionUsed};loans={settlement.LoanRemaining}",
            reason: exitReason, cancellationToken: cancellationToken);

        return Result.Success();
    }
}
