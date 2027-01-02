using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>مدخلات الضريبة والتأمينات — كلها من الإعدادات.</summary>
public sealed record StatutorySettings(bool TaxEnabled, decimal Exemption, bool InsuranceEnabled,
    decimal EmployeePct, decimal EmployerPct, decimal MinWage, decimal MaxWage, int MonthlyHours,
    IReadOnlyList<PayrollIncomeTaxBracket> Brackets);

/// <summary>سطر شريحة ضريبة في الإعدادات.</summary>
public sealed record TaxBracketRow(int Id, int Seq, decimal FromAmount, decimal? ToAmount, decimal RatePct,
    bool IsActive);

/// <summary>
/// القسم ٨ — ضريبة كسب العمل والتأمينات (بند ٣٧ و٣٨ من قائمة التحسينات، وبيتغذّى منهم بند ١٥١):
/// الشرائح والنسب والإعفاء والحدود من الإعدادات، والترحيل على حسابات مستقلة عبر JournalPostingService.
/// </summary>
public sealed partial class PayrollService
{
    private async Task<StatutorySettings> LoadStatutoryAsync(CancellationToken cancellationToken)
    {
        var settings = new SettingsService(_db);
        var taxEnabled = await settings.GetBoolAsync(SettingKeys.IncomeTaxEnabled, false, cancellationToken);
        var insuranceEnabled = await settings.GetBoolAsync(SettingKeys.SocialInsuranceEnabled, false, cancellationToken);

        var brackets = taxEnabled
            // الترتيب في الذاكرة: SQLite بيخزّن decimal كنص، فـOrderBy في SQL بيرتّب نص
            // («١٠٠٠» قبل «٩٠٠») وده بيقلب شرائح الضريبة التصاعدية.
            ? (await _db.PayrollTaxBrackets.AsNoTracking().Where(b => b.IsActive).ToListAsync(cancellationToken))
                .OrderBy(b => b.FromAmount)
                .Select(b => new PayrollIncomeTaxBracket(b.FromAmount, b.ToAmount, b.RatePct)).ToList()
            : new List<PayrollIncomeTaxBracket>();

        return new StatutorySettings(
            taxEnabled,
            await settings.GetDecimalAsync(SettingKeys.PersonalExemptionAnnual, 20000m, cancellationToken),
            insuranceEnabled,
            await settings.GetDecimalAsync(AdminSettingKeys.SocialInsuranceEmployeePct,
                PayrollStatutoryDefaults.EmployeeInsurancePct, cancellationToken),
            await settings.GetDecimalAsync(AdminSettingKeys.SocialInsuranceEmployerPct,
                PayrollStatutoryDefaults.EmployerInsurancePct, cancellationToken),
            await settings.GetDecimalAsync(SettingKeys.InsurableMinWage, 0m, cancellationToken),
            await settings.GetDecimalAsync(SettingKeys.InsurableMaxWage, 0m, cancellationToken),
            (int)await settings.GetDecimalAsync(SettingKeys.MonthlyWorkHours, 240m, cancellationToken),
            brackets);
    }

    /// <summary>
    /// قيمة الإضافي: كل يوم بساعاته ونوعه (عادي/عطلة/ليلي) وبمعامل ورديته،
    /// مش معامل واحد ثابت لكل الحالات.
    /// </summary>
    private static decimal OvertimeAmountFor(Employee employee, IReadOnlyList<AttendanceSlice> rows,
        IReadOnlyDictionary<int, Shift> shifts, int monthlyHours)
    {
        if (rows.Count == 0) return 0m;

        Shift? shift = null;
        if (employee.ShiftId is int shiftId) shifts.TryGetValue(shiftId, out shift);
        shift ??= shifts.Values.FirstOrDefault(s => s.IsDefault);

        var rate = employee.BaseSalaryOrRate;
        if (rate <= 0m) return 0m;

        var total = 0m;
        foreach (var row in rows.Where(r => r.OvertimeHours > 0m))
        {
            var factor = row.OvertimeKind switch
            {
                "holiday" => shift?.OvertimeFactorHoliday ?? 2m,
                "night" => shift?.OvertimeFactorNight ?? 2m,
                _ => shift?.OvertimeFactorNormal ?? 1.5m
            };

            total += PayrollTaxCalculator.OvertimeAmount(rate, row.OvertimeHours, factor, monthlyHours);
        }

        return RoundingPolicy.Money(total);
    }

    // ===== شرائح الضريبة من الإعدادات =====

    public async Task<IReadOnlyList<TaxBracketRow>> TaxBracketsAsync(CancellationToken cancellationToken = default) =>
        (await _db.PayrollTaxBrackets.AsNoTracking().ToListAsync(cancellationToken))
        .OrderBy(b => b.FromAmount)
        .Select(b => new TaxBracketRow(b.Id, b.Seq, b.FromAmount, b.ToAmount, b.RatePct, b.IsActive))
        .ToList();

    /// <summary>إضافة أو تعديل شريحة ضريبة — محمد بيحدد شرائحه بنفسه.</summary>
    public async Task<Result<PayrollTaxBracket>> SaveTaxBracketAsync(int? id, decimal fromAmount, decimal? toAmount,
        decimal ratePct, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Payroll, PermissionAction.Edit))
            return Result.Failure<PayrollTaxBracket>(new Error("payroll.permission",
                "لا تملك صلاحية تعديل إعدادات الرواتب"));
        if (fromAmount < 0m)
            return Result.Failure<PayrollTaxBracket>(new Error("payroll.tax.from", "بداية الشريحة لا تكون سالبة"));
        if (toAmount is not null && toAmount <= fromAmount)
            return Result.Failure<PayrollTaxBracket>(new Error("payroll.tax.to", "نهاية الشريحة لازم تكون أكبر من بدايتها"));
        if (ratePct < 0m || ratePct > 100m)
            return Result.Failure<PayrollTaxBracket>(new Error("payroll.tax.rate", "نسبة الضريبة بين 0 و100"));

        PayrollTaxBracket bracket;
        if (id is int bracketId)
        {
            var existing = await _db.PayrollTaxBrackets.FirstOrDefaultAsync(b => b.Id == bracketId, cancellationToken);
            if (existing is null)
                return Result.Failure<PayrollTaxBracket>(new Error("payroll.tax.missing", "الشريحة غير موجودة"));
            bracket = existing;
        }
        else
        {
            bracket = new PayrollTaxBracket { IsActive = true };
            _db.PayrollTaxBrackets.Add(bracket);
        }

        bracket.FromAmount = RoundingPolicy.Money(fromAmount);
        bracket.ToAmount = toAmount is null ? null : RoundingPolicy.Money(toAmount.Value);
        bracket.RatePct = RoundingPolicy.Percent(ratePct);
        bracket.Seq = (int)Math.Round(bracket.FromAmount / 1000m);

        await _db.SaveChangesAsync(cancellationToken);

        // المحرك بيقرا الشرائح من الإعداد — فأي تعديل في الجدول لازم يتكتب في الإعداد كمان،
        // وإلا الرقم اللي محمد عدّله على الشاشة مايشوفهوش المسير.
        await SyncTaxBracketSettingsAsync(cancellationToken);

        await _audit.WriteAsync("payroll.tax.bracket", nameof(PayrollTaxBracket), bracket.Id.ToString(),
            newValueJson: $"from={bracket.FromAmount};to={bracket.ToAmount};rate={bracket.RatePct}",
            cancellationToken: cancellationToken);

        return Result.Success(bracket);
    }

    /// <summary>معاينة ضريبة موظف قبل المسير: الإجمالي، التأمينات، الضريبة، والصافي.</summary>
    public async Task<(decimal Gross, decimal EmployeeInsurance, decimal EmployerInsurance, decimal Tax,
        decimal Net)> PreviewStatutoryAsync(decimal gross, CancellationToken cancellationToken = default,
        int? payrollYear = null, decimal absenceDeduction = 0m, decimal unpaidLeaveDeduction = 0m)
    {
        // المعاينة بتستخدم نفس دوال المسير ونفس الخصم لحصة التأمينات قبل الضريبة. اللي مش بتعرفه
        // هو الغياب و«بدون أجر»، فلازم يتبعتوا في absenceDeduction/unpaidLeaveDeduction: المسير
        // بيحسب التأمينات والضريبة على (الإجمالي − الغياب − بدون أجر) (PayrollService.Draft.cs:724، 737)
        // مش على الإجمالي. قبل كده المعاينة كانت بتحسب على gross، فموظف عنده غياب كان بيشوف رقم
        // والمعاينة بتقول «نفس المسير بالحرف» — والاتنين مش زي بعض.
        var taxable = Math.Max(0m, RoundingPolicy.Money(gross - absenceDeduction - unpaidLeaveDeduction));
        var policy = await PolicyAsync(cancellationToken, payrollYear ?? _clock.Today.Year);
        var brackets = policy.Brackets
            .Select(b => new AllamErp.Domain.Calculators.TaxBracket(b.To ?? decimal.MaxValue, b.RatePct))
            .ToList();

        // نفس دالة الدومين اللي المسير بيستخدمها: الحد الأدنى والحد الأقصى مع بعض،
        // عشان المعاينة ما تطلعش رقم والمسير يطلع رقم تاني.
        var insurance = policy.SocialInsuranceEnabled
            ? PayrollTaxCalculator.SocialInsurance(taxable, policy.EmployeePct, policy.EmployerPct,
                policy.MinInsurableWage, policy.MaxInsurableWage)
            : (InsurableWage: 0m, EmployeeShare: 0m, EmployerShare: 0m);
        // نفس تقييد المسير: حصة العامل ما تزيدش عن أجره، والفرق على الشركة — عشان المعاينة
        // تعرض نفس اللي هيتخصم فعلًا.
        var capped = PayrollTaxCalculator.CapEmployeeShareToWage(
            insurance.EmployeeShare, insurance.EmployerShare, taxable);
        var employeeShare = capped.EmployeeShare;
        var employerShare = capped.EmployerShare;

        // نفس وعاء المسير بالحرف: التأمينات بتتخصم قبل الضريبة لو الإعداد مفعّل.
        var taxBase = policy.TaxBaseDeductsInsurance
            ? Math.Max(0m, RoundingPolicy.Money(taxable - employeeShare))
            : taxable;
        var tax = policy.IncomeTaxEnabled
            ? AllamErp.Domain.Calculators.IncomeTaxCalculator.MonthlyTax(taxBase, policy.AnnualExemption, brackets)
            : 0m;

        return (RoundingPolicy.Money(gross), employeeShare, employerShare, tax,
            RoundingPolicy.Money(taxable - employeeShare - tax));
    }

    /// <summary>
    /// بيكتب شرائح الجدول في الإعداد «حد أعلى:نسبة» — الشريحة اللي مالهاش حد أعلى بتتقيد ببداية
    /// الشريحة اللي بعدها، والأخيرة بتتكتب «0» (بلا حد)، فالجدول والإعداد بيفضلوا نفس الحقيقة.
    /// </summary>
    private async Task SyncTaxBracketSettingsAsync(CancellationToken cancellationToken)
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        // الترتيب في الذاكرة: decimal مخزّن نص على SQLite فترتيب SQL بيقلب الشرائح.
        var brackets = (await _db.PayrollTaxBrackets.AsNoTracking()
                .Where(b => b.IsActive)
                .ToListAsync(cancellationToken))
            .OrderBy(b => b.FromAmount)
            .ToList();

        var parts = new List<string>(brackets.Count);
        for (var i = 0; i < brackets.Count; i++)
        {
            var upper = brackets[i].ToAmount
                        ?? (i + 1 < brackets.Count ? brackets[i + 1].FromAmount : 0m);
            parts.Add(upper.ToString("0.####", culture) + ":" + brackets[i].RatePct.ToString("0.####", culture));
        }

        if (parts.Count == 0) return;
        await new SettingsService(_db).SetAsync(AdminSettingKeys.IncomeTaxBrackets, string.Join(",", parts),
            cancellationToken);
    }

    /// <summary>
    /// الافتراضي القانوني: شرائح ونسب قانون الضريبة على الدخل ٩١ لسنة ٢٠٠٥ بتعديل القانون ٧ لسنة ٢٠٢٤
    /// (المادتين ٨ و١٣). بيتكتب في جدول الشرائح وفي الإعدادات، وبعد كده محمد بيعدّل أي رقم من الشاشة —
    /// الحساب بيمشي على الإعدادات، والزرار ده مجرد رجوع للأصل القانوني.
    /// </summary>
    public async Task<Result<int>> RestoreStatutoryDefaultsAsync(CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Payroll, PermissionAction.Edit))
            return Result.Failure<int>(new Error("payroll.permission", "لا تملك صلاحية تعديل إعدادات الرواتب"));

        var settings = new SettingsService(_db);
        var culture = System.Globalization.CultureInfo.InvariantCulture;

        var existing = await _db.PayrollTaxBrackets.ToListAsync(cancellationToken);
        foreach (var bracket in existing) _db.PayrollTaxBrackets.Remove(bracket);

        var seq = 1;
        foreach (var bracket in PayrollStatutoryDefaults.Brackets)
        {
            _db.PayrollTaxBrackets.Add(new PayrollTaxBracket
            {
                Seq = seq++,
                FromAmount = bracket.From,
                ToAmount = bracket.To,
                RatePct = bracket.RatePct,
                IsActive = true
            });
        }

        await settings.SetAsync(AdminSettingKeys.IncomeTaxEnabled, "true", cancellationToken);
        await settings.SetAsync(SettingKeys.IncomeTaxEnabled, "true", cancellationToken);
        await settings.SetAsync(AdminSettingKeys.IncomeTaxAnnualExemption,
            PayrollStatutoryDefaults.AnnualExemption.ToString(culture), cancellationToken);
        await settings.SetAsync(SettingKeys.PersonalExemptionAnnual,
            PayrollStatutoryDefaults.AnnualExemption.ToString(culture), cancellationToken);
        await settings.SetAsync(AdminSettingKeys.IncomeTaxBrackets, PayrollStatutoryDefaults.BracketsSpec,
            cancellationToken);
        await settings.SetAsync(AdminSettingKeys.SocialInsuranceEnabled, "true", cancellationToken);
        await settings.SetAsync(SettingKeys.SocialInsuranceEnabled, "true", cancellationToken);
        await settings.SetAsync(AdminSettingKeys.SocialInsuranceEmployeePct,
            PayrollStatutoryDefaults.EmployeeInsurancePct.ToString(culture), cancellationToken);
        await settings.SetAsync(AdminSettingKeys.SocialInsuranceEmployerPct,
            PayrollStatutoryDefaults.EmployerInsurancePct.ToString(culture), cancellationToken);
        await settings.SetAsync(AdminSettingKeys.TaxBaseDeductsInsurance, "true", cancellationToken);

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("payroll.statutory.defaults", nameof(PayrollTaxBracket), "all",
            newValueJson:
            $"brackets={PayrollStatutoryDefaults.Brackets.Count};exemption={PayrollStatutoryDefaults.AnnualExemption}",
            cancellationToken: cancellationToken);

        return Result.Success(PayrollStatutoryDefaults.Brackets.Count);
    }

    /// <summary>مفتاح بصمة قاعدة الحساب المحفوظة مع كل مسير: <c>Payroll.RuleStamp.{runId}</c>.</summary>
    public const string RuleStampKeyPrefix = "Payroll.RuleStamp.";

    /// <summary>
    /// بصمة كل الإعدادات اللي بتدخل في حساب المسير (الضريبة والتأمينات ونهاية الخدمة).
    /// المسودة المخزّنة اتحسبت بقاعدة؛ لو الإعدادات اتغيّرت بعدها، البصمة بتختلف — والفرق ده
    /// هو اللي بيخلي الشاشة تقول «المسير قديم» بدل ما تعرض رقمين لشهر واحد بصمت.
    /// </summary>
    public async Task<string> RuleStampAsync(CancellationToken cancellationToken = default)
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        var policy = await PolicyAsync(cancellationToken, _clock.Today.Year);
        var brackets = string.Join(",", policy.Brackets.Select(b =>
            b.From.ToString(culture) + ":" + (b.To?.ToString(culture) ?? "-") + ":" +
            b.RatePct.ToString(culture)));
        return string.Join(";", new[]
        {
            "tax=" + (policy.IncomeTaxEnabled ? "1" : "0"),
            "ex=" + policy.AnnualExemption.ToString(culture),
            "base=" + (policy.TaxBaseDeductsInsurance ? "1" : "0"),
            "br=" + brackets,
            "ins=" + (policy.SocialInsuranceEnabled ? "1" : "0"),
            "pct=" + policy.EmployeePct.ToString(culture) + "/" + policy.EmployerPct.ToString(culture),
            "lim=" + policy.MinInsurableWage.ToString(culture) + "/" + policy.MaxInsurableWage.ToString(culture),
            "eos=" + (policy.EndOfServiceEnabled ? "1" : "0") + "/" +
            policy.EndOfServiceMonthsPerYear.ToString(culture) + "/" +
            policy.EndOfServiceMaxMonths.ToString(culture) + "/" +
            policy.EndOfServiceAfterFiveYearsMonths.ToString(culture)
        });
    }

    /// <summary>
    /// هل المسير محسوب بقاعدة قديمة؟ <c>null</c> = مسير اتحسب قبل ما البصمة تتسجّل (مجهول).
    /// </summary>
    public async Task<bool?> IsRuleStampStaleAsync(int payrollRunId, CancellationToken cancellationToken = default)
    {
        if (_settings is null) return null;
        var stored = await _settings.GetAsync(RuleStampKeyPrefix + payrollRunId, cancellationToken);
        if (string.IsNullOrWhiteSpace(stored)) return null;
        return stored != await RuleStampAsync(cancellationToken);
    }
}
