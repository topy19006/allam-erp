using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record PayrollResult(PayrollRun Run, int Employees, int ProductionLogsLinked, decimal TotalNet);

public sealed record EndOfServiceResult(decimal Amount, decimal ProvisionUsed, decimal Expense, JournalEntry Entry);

/// <summary>
/// سياسة الضريبة والتأمينات المحسوبة في المسير — كلها من الإعدادات، والافتراضي شرائح القانون المصري.
/// </summary>
public sealed record PayrollDeductionPolicy(bool IncomeTaxEnabled, decimal AnnualExemption,
    IReadOnlyList<PayrollIncomeTaxBracket> Brackets, bool SocialInsuranceEnabled, decimal EmployeePct, decimal EmployerPct,
    decimal MaxInsurableWage, bool EndOfServiceEnabled, decimal EndOfServiceMonthsPerYear, decimal EndOfServiceMaxMonths)
{
    public static PayrollDeductionPolicy Default { get; } = new(true, IncomeTaxCalculator.DefaultAnnualExemption,
        PayrollService.FromIncomeBrackets(IncomeTaxCalculator.ParseBrackets(IncomeTaxCalculator.DefaultBrackets)),
        true, 11m, 18.75m,
        0m, false, EndOfServiceCalculator.DefaultFirstFiveYearsMonthsPerYear, EndOfServiceCalculator.DefaultMaxMonths);
}

/// <summary>
/// Monthly payroll. A fixed monthly salary is never recomputed from production logs, and a production
/// log can be paid only once: the payroll line id written on the log blocks a second payment.
/// الضريبة والتأمينات ومخصص نهاية الخدمة بتتحسب في نفس المسير وبتترحّل بقيد واحد متوازن.
/// </summary>
public sealed partial class PayrollService
{
    private readonly IAppDbContext _db;
    private readonly JournalPostingService _posting;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;
    private readonly SettingsService? _settings;

    public PayrollService(IAppDbContext db, JournalPostingService posting, IAuditWriter audit,
        ICurrentUser currentUser, IClock clock, SettingsService? settings = null)
    {
        _db = db;
        _posting = posting;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
        _settings = settings;
    }


    /// <summary>شرائح حساب الضريبة القديمة (حتى مبلغ) بتتحول لشرائح المسير (من/إلى) بنفس الترتيب.</summary>
    public static IReadOnlyList<PayrollIncomeTaxBracket> FromIncomeBrackets(IReadOnlyList<TaxBracket> brackets)
    {
        var result = new List<PayrollIncomeTaxBracket>();
        var from = 0m;
        foreach (var bracket in brackets.OrderBy(b => b.UpTo == 0m ? decimal.MaxValue : b.UpTo))
        {
            // «0» في آخر شريحة معناه بلا حد أعلى، مش إنها الأولى.
            var to = bracket.UpTo == 0m ? (decimal?)null : bracket.UpTo;
            result.Add(new PayrollIncomeTaxBracket(from, to, bracket.RatePct));
            if (to is not null) from = to.Value;
        }

        return result;
    }

    public async Task<PayrollDeductionPolicy> PolicyAsync(CancellationToken cancellationToken = default)
    {
        if (_settings is null) return PayrollDeductionPolicy.Default;

        var bracketsRaw = await _settings.GetAsync(AdminSettingKeys.IncomeTaxBrackets, cancellationToken);
        IReadOnlyList<PayrollIncomeTaxBracket> brackets;
        try
        {
            brackets = FromIncomeBrackets(IncomeTaxCalculator.ParseBrackets(bracketsRaw));
        }
        catch (DomainException)
        {
            brackets = FromIncomeBrackets(IncomeTaxCalculator.ParseBrackets(IncomeTaxCalculator.DefaultBrackets));
        }

        // شاشتين إعدادات كتبوا نفس الأرقام بمفاتيح مختلفة؛ بنقرأ مفتاح شاشة الرواتب الأول
        // وبعدين مفتاح إعدادات الحسابات، فالرقم اللي المستخدم شايفه في أي شاشة هو اللي بيتحسب.
        async Task<decimal> DecimalAsync(string first, string second, decimal fallback) =>
            await _settings.GetDecimalAsync(first, await _settings.GetDecimalAsync(second, fallback, cancellationToken),
                cancellationToken);

        async Task<bool> BoolAsync(string first, string second, bool fallback) =>
            await _settings.GetBoolAsync(first, await _settings.GetBoolAsync(second, fallback, cancellationToken),
                cancellationToken);

        return new PayrollDeductionPolicy(
            await BoolAsync(AdminSettingKeys.IncomeTaxEnabled, AllamErp.Shared.SettingKeys.IncomeTaxEnabled, true),
            await DecimalAsync(AllamErp.Shared.SettingKeys.PersonalExemptionAnnual,
                AdminSettingKeys.IncomeTaxAnnualExemption, IncomeTaxCalculator.DefaultAnnualExemption),
            brackets,
            await BoolAsync(AdminSettingKeys.SocialInsuranceEnabled,
                AllamErp.Shared.SettingKeys.SocialInsuranceEnabled, true),
            await DecimalAsync(AllamErp.Shared.SettingKeys.EmployeeInsurancePct,
                AdminSettingKeys.SocialInsuranceEmployeePct, 11m),
            await DecimalAsync(AllamErp.Shared.SettingKeys.EmployerInsurancePct,
                AdminSettingKeys.SocialInsuranceEmployerPct, 18.75m),
            await DecimalAsync(AllamErp.Shared.SettingKeys.InsurableMaxWage,
                AdminSettingKeys.SocialInsuranceMaxWage, 0m),
            await _settings.GetBoolAsync(AdminSettingKeys.EndOfServiceProvisionEnabled, false, cancellationToken),
            await _settings.GetDecimalAsync(AdminSettingKeys.EndOfServiceFirstFiveYearsMonths,
                EndOfServiceCalculator.DefaultFirstFiveYearsMonthsPerYear, cancellationToken),
            await _settings.GetDecimalAsync(AdminSettingKeys.EndOfServiceMaxMonths,
                EndOfServiceCalculator.DefaultMaxMonths, cancellationToken));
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

        // سياسة خصم/مكافأة نهاية الخدمة (القسم ٢) — منفصلة عن سياسة صافي المسير القديمة.
        var taxPolicy = await PolicyAsync(cancellationToken);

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
            var legacy = AllamErp.Domain.Calculators.PayrollPolicy.CalculateNet(
                employee.PayType == "monthly" ? "monthly" : "piece",
                baseAmount, absenceDays, monthDays, workingDaysInMonth: 0, absenceBasis,
                pieceEarnings: piecework,
                bonus: RoundingPolicy.Money(overtime + employee.FixedAllowance + bonusAdjustments),
                otherDeductions: RoundingPolicy.Money(loanDeduction + penaltyAdjustments),
                previousDebt: 0m);

            // الضريبة والتأمينات: الأساس سياسة الإعدادات (نفس حساب القسم ٢ اللي التستات بتقيسه)،
            // ولو المستخدم ظبّط جداول التشريع (شرائح متسجلة) بتمشي عليها هي.
            var absence = legacy.AbsenceDeduction;
            baseAmount = legacy.BaseSalary;

            var gross = RoundingPolicy.Money(baseAmount + piecework + overtime + employee.FixedAllowance
                                             + bonusAdjustments);
            var taxable = Math.Max(0m, RoundingPolicy.Money(gross - absence));

            // الضريبة والتأمينات من سياسة الإعدادات (نفس مفاتيح القسم ٢ اللي شاشات الإعدادات بتكتبها).
            // جداول التشريع (PayrollTaxBrackets) بتتقرأ للساعات الشهرية وحدود الأجر بس،
            // عشان مفيش مصدرين بيحسبوا نفس الرقم.
            var incomeBrackets = taxPolicy.Brackets
                .Select(b => new TaxBracket(b.To ?? decimal.MaxValue, b.RatePct))
                .ToList();
            // المكافأة المعتمدة بتدخل الإجمالي والتأمينات، بس مش وعاء الضريبة: الوعاء بيتحوّل لسنوي (×١٢)
            // فمكافأة لمرة واحدة كانت هتضخّم الدخل السنوي ١٢ مرة. الجزاء برضه مش في الإجمالي أصلاً.
            var taxBase = Math.Max(0m, RoundingPolicy.Money(taxable - bonusAdjustments));
            var incomeTax = taxPolicy.IncomeTaxEnabled
                ? IncomeTaxCalculator.MonthlyTax(taxBase, taxPolicy.AnnualExemption, incomeBrackets)
                : 0m;
            if (incomeTax > taxBase) incomeTax = taxBase;

            var insurable = taxPolicy.MaxInsurableWage > 0m ? Math.Min(taxable, taxPolicy.MaxInsurableWage) : taxable;
            var employeeInsurance = taxPolicy.SocialInsuranceEnabled
                ? RoundingPolicy.Money(insurable * taxPolicy.EmployeePct / 100m)
                : 0m;
            var employerInsurance = taxPolicy.SocialInsuranceEnabled
                ? RoundingPolicy.Money(insurable * taxPolicy.EmployerPct / 100m)
                : 0m;

            var endOfService = taxPolicy.EndOfServiceEnabled && baseAmount > 0m
                ? RoundingPolicy.Money(baseAmount * taxPolicy.EndOfServiceMonthsPerYear / 12m)
                : 0m;

            // الصافي = الوعاء الخاضع − الضريبة − حصة العامل − السلف − الجزاءات (بحد أدنى صفر).
            // الصافي من سياسة الصافي القديمة (بتخصم الغياب والسلف والجزاءات مرة واحدة) ناقص الضريبة
            // وحصة العامل في التأمينات — عشان مفيش خصم بيتحسب مرتين.
            var net = RoundingPolicy.Money(legacy.NetPay - incomeTax - employeeInsurance);
            if (net < 0m) net = 0m;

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
                SocialInsuranceEmployee = employeeInsurance,
                SocialInsuranceEmployer = employerInsurance,
                EndOfServiceProvision = endOfService,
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
        run.GrossTotal = RoundingPolicy.Money(run.Lines.Sum(l => l.GrossAmount));
        run.IncomeTaxTotal = RoundingPolicy.Money(run.Lines.Sum(l => l.IncomeTaxAmount));
        run.SocialInsuranceTotal = RoundingPolicy.Money(run.Lines.Sum(l =>
            l.SocialInsuranceEmployee + l.SocialInsuranceEmployer));
        run.EndOfServiceTotal = RoundingPolicy.Money(run.Lines.Sum(l => l.EndOfServiceProvision));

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

        var posted = await PostPayrollEntryAsync(run, end, cancellationToken);
        if (posted.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<PayrollResult>(posted.Error);
        }

        run.JournalEntryId = posted.Value?.Id;
        run.Status = "computed";
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("payroll.compute", nameof(PayrollRun), run.Id.ToString(),
            newValueJson: $"month={month};gross={run.GrossTotal};tax={run.IncomeTaxTotal};" +
                          $"insurance={run.SocialInsuranceTotal};net={run.TotalNet};logs={linked}",
            cancellationToken: cancellationToken);

        return Result.Success(new PayrollResult(run, run.Lines.Count, linked, run.TotalNet));
    }

    /// <summary>
    /// قيد المسير: أجر مستحق + حصة الشركة في التأمينات + مخصص نهاية الخدمة مقابل
    /// صافي مستحق للعاملين + ضريبة كسب العمل + تأمينات مستحقة + خصم السلف.
    /// </summary>
    private async Task<Result<JournalEntry?>> PostPayrollEntryAsync(PayrollRun run, DateOnly date,
        CancellationToken cancellationToken)
    {
        var salariesExpense = await _posting.ResolveAccountIdAsync(AccountKeys.SalariesExpense, cancellationToken);
        var payableId = await _posting.ResolveAccountIdAsync(AccountKeys.SalariesPayable, cancellationToken);
        var taxPayable = await _posting.ResolveAccountIdAsync(AccountKeys.IncomeTaxPayable, cancellationToken);
        var insurancePayable = await _posting.ResolveAccountIdAsync(AccountKeys.SocialInsurancePayable, cancellationToken);
        var insuranceExpense = await _posting.ResolveAccountIdAsync(AccountKeys.SocialInsuranceExpense, cancellationToken);
        var eosExpense = await _posting.ResolveAccountIdAsync(AccountKeys.EndOfServiceExpense, cancellationToken);
        var eosProvision = await _posting.ResolveAccountIdAsync(AccountKeys.EndOfServiceProvision, cancellationToken);
        var loansId = await _posting.ResolveAccountIdAsync(AccountKeys.LoansReceivable, cancellationToken);

        if (salariesExpense is null || payableId is null || taxPayable is null || insurancePayable is null
            || insuranceExpense is null || eosExpense is null || eosProvision is null || loansId is null)
            return Result.Failure<JournalEntry?>(new Error("payroll.mapping", "ربط حسابات المسير غير مكتمل"));

        var absence = RoundingPolicy.Money(run.Lines.Sum(l => l.AbsenceDeduction));
        var penalties = RoundingPolicy.Money(run.Lines.Sum(l => l.OtherDeductions));
        var loanTotal = RoundingPolicy.Money(run.Lines.Sum(l => l.LoanDeduction));
        var employeeInsurance = RoundingPolicy.Money(run.Lines.Sum(l => l.SocialInsuranceEmployee));
        var employerInsurance = RoundingPolicy.Money(run.Lines.Sum(l => l.SocialInsuranceEmployer));

        var netSalaryCost = RoundingPolicy.Money(run.GrossTotal - absence - penalties);

        if (netSalaryCost <= 0m && run.TotalNet <= 0m && run.IncomeTaxTotal <= 0m && run.SocialInsuranceTotal <= 0m
            && run.EndOfServiceTotal <= 0m)
            return Result.Success<JournalEntry?>(null);

        var lines = new List<JournalLineRequest>();
        if (netSalaryCost > 0m)
            lines.Add(new JournalLineRequest(salariesExpense.Value, netSalaryCost, 0m, null, $"مسير {run.Month}"));
        if (employerInsurance > 0m)
            lines.Add(new JournalLineRequest(insuranceExpense.Value, employerInsurance, 0m, null, "حصة الشركة في التأمينات"));
        if (run.EndOfServiceTotal > 0m)
            lines.Add(new JournalLineRequest(eosExpense.Value, run.EndOfServiceTotal, 0m, null, "مخصص مكافأة نهاية الخدمة"));

        if (run.TotalNet > 0m)
            lines.Add(new JournalLineRequest(payableId.Value, 0m, run.TotalNet, null, $"رواتب مستحقة {run.Month}"));
        if (run.IncomeTaxTotal > 0m)
            lines.Add(new JournalLineRequest(taxPayable.Value, 0m, run.IncomeTaxTotal, null, "ضريبة كسب العمل"));
        var insuranceTotal = RoundingPolicy.Money(employeeInsurance + employerInsurance);
        if (insuranceTotal > 0m)
            lines.Add(new JournalLineRequest(insurancePayable.Value, 0m, insuranceTotal, null, "تأمينات اجتماعية مستحقة"));
        if (loanTotal > 0m)
            lines.Add(new JournalLineRequest(loansId.Value, 0m, loanTotal, null, "خصم أقساط سلف"));
        if (run.EndOfServiceTotal > 0m)
            lines.Add(new JournalLineRequest(eosProvision.Value, 0m, run.EndOfServiceTotal, null, "مخصص نهاية الخدمة"));

        var posted = await _posting.PostAsync(new PostJournalRequest(date, lines, "system",
            $"مسير رواتب {run.Month}", nameof(PayrollRun), run.Id), cancellationToken);
        return posted.IsFailure ? Result.Failure<JournalEntry?>(posted.Error) : Result.Success<JournalEntry?>(posted.Value);
    }

    /// <summary>
    /// تصفية نهاية الخدمة: المكافأة حسب قانون العمل، بتتخصم من المخصص المتجمع والباقي مصروف،
    /// والدفع من الخزينة أو استحقاق للعامل.
    /// </summary>
    public async Task<Result<EndOfServiceResult>> SettleEndOfServiceAsync(int employeeId, DateOnly endDate,
        int? cashBoxId = null, CancellationToken cancellationToken = default)
    {
        var employee = await _db.Employees.FirstOrDefaultAsync(e => e.Id == employeeId, cancellationToken);
        if (employee is null)
            return Result.Failure<EndOfServiceResult>(new Error("eos.employee", "الموظف غير موجود"));

        var policy = await PolicyAsync(cancellationToken);
        var wage = employee.BaseSalaryOrRate + employee.FixedAllowance;
        var amount = EndOfServiceCalculator.Calculate(employee.HireDate, endDate, wage,
            policy.EndOfServiceMonthsPerYear, EndOfServiceCalculator.DefaultAfterFiveYearsMonthsPerYear,
            policy.EndOfServiceMaxMonths);

        if (amount <= 0m)
            return Result.Failure<EndOfServiceResult>(new Error("eos.amount", "مفيش مكافأة مستحقة (مدة الخدمة صفر)"));

        var provisionId = await _posting.ResolveAccountIdAsync(AccountKeys.EndOfServiceProvision, cancellationToken);
        var expenseId = await _posting.ResolveAccountIdAsync(AccountKeys.EndOfServiceExpense, cancellationToken);
        var payableId = await _posting.ResolveAccountIdAsync(AccountKeys.SalariesPayable, cancellationToken);
        if (provisionId is null || expenseId is null || payableId is null)
            return Result.Failure<EndOfServiceResult>(new Error("eos.mapping", "ربط حسابات نهاية الخدمة غير مكتمل"));

        var provisionBalance = await (
            from line in _db.JournalLines
            join entry in _db.JournalEntries on line.JournalEntryId equals entry.Id
            where entry.IsPosted && line.AccountId == provisionId.Value
            select line.Credit - line.Debit).SumAsync(cancellationToken);

        var provisionUsed = Math.Min(amount, Math.Max(0m, RoundingPolicy.Money(provisionBalance)));
        var expense = RoundingPolicy.Money(amount - provisionUsed);

        int? creditAccountId = payableId;
        if (cashBoxId is { } boxId)
        {
            var box = await _db.CashBoxes.FirstOrDefaultAsync(b => b.Id == boxId, cancellationToken);
            if (box is null) return Result.Failure<EndOfServiceResult>(new Error("eos.cashbox", "الخزينة غير موجودة"));
            var cashAccount = await _db.Accounts.FirstOrDefaultAsync(a => a.Code == box.AccountCode, cancellationToken);
            if (cashAccount is null)
                return Result.Failure<EndOfServiceResult>(new Error("eos.cashbox", "حساب الخزينة غير موجود"));
            creditAccountId = cashAccount.Id;
            box.Balance = RoundingPolicy.Money(box.Balance - amount);
        }

        var lines = new List<JournalLineRequest>();
        if (provisionUsed > 0m)
            lines.Add(new JournalLineRequest(provisionId.Value, provisionUsed, 0m, null, "مكافأة نهاية خدمة من المخصص"));
        if (expense > 0m)
            lines.Add(new JournalLineRequest(expenseId.Value, expense, 0m, null, "مكافأة نهاية خدمة"));
        lines.Add(new JournalLineRequest(creditAccountId!.Value, 0m, amount, null, $"مكافأة {employee.FullName}"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);
        var posted = await _posting.PostAsync(new PostJournalRequest(endDate, lines, "system",
            $"تصفية نهاية خدمة {employee.FullName}", nameof(Employee), employee.Id), cancellationToken);
        if (posted.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<EndOfServiceResult>(posted.Error);
        }

        employee.Status = "terminated";
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("eos.settle", nameof(Employee), employee.Id.ToString(),
            newValueJson: $"amount={amount};provision={provisionUsed};expense={expense}",
            cancellationToken: cancellationToken);

        return Result.Success(new EndOfServiceResult(amount, provisionUsed, expense, posted.Value));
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
