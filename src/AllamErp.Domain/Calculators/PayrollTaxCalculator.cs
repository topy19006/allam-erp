using AllamErp.Domain.Common;

namespace AllamErp.Domain.Calculators;

/// <summary>شريحة ضريبة كسب عمل: من/إلى بالجنيه في السنة ونسبتها.</summary>
public readonly record struct PayrollIncomeTaxBracket(decimal From, decimal? To, decimal RatePct);

/// <summary>
/// ضريبة كسب العمل والتأمينات ومكافأة نهاية الخدمة.
/// كل الأرقام (الشرائح، الإعفاء، النسب، حدود الأجر التأميني) بتيجي من الإعدادات —
/// مفيش رقم ثابت في الكود، عشان محمد بيحدد مدخلاته بنفسه.
/// </summary>
public static class PayrollTaxCalculator
{
    /// <summary>
    /// ضريبة كسب العمل الشهرية: بنحوّل الأجر الشهري لسنوي، نخصم الإعفاء الشخصي،
    /// نمشي على الشرائح بالجنيه السنوي، وبعدين نرجع نقسم على ١٢.
    /// </summary>
    public static decimal MonthlyIncomeTax(decimal monthlyTaxable, IReadOnlyList<PayrollIncomeTaxBracket> brackets,
        decimal annualPersonalExemption)
    {
        if (monthlyTaxable <= 0m) return 0m;
        if (brackets.Count == 0) return 0m;

        var annual = RoundingPolicy.Money(monthlyTaxable * 12m - Math.Max(0m, annualPersonalExemption));
        if (annual <= 0m) return 0m;

        var tax = 0m;
        foreach (var bracket in brackets.OrderBy(b => b.From))
        {
            if (annual <= bracket.From) break;
            var upper = bracket.To ?? decimal.MaxValue;
            var slice = Math.Min(annual, upper) - bracket.From;
            if (slice <= 0m) continue;
            tax += slice * bracket.RatePct / 100m;
        }

        return RoundingPolicy.Money(tax / 12m);
    }

    /// <summary>حصة العامل وحصة الشركة من التأمينات على الأجر التأميني بعد تقييده بالحد الأدنى والأقصى.</summary>
    public static (decimal InsurableWage, decimal EmployeeShare, decimal EmployerShare) SocialInsurance(
        decimal wage, decimal employeePct, decimal employerPct, decimal minWage, decimal maxWage)
    {
        // أجر صفر (موظف مش مستلم) مش بيتأمّن عليه بالحد الأدنى: مفيش أجر أصلًا.
        if (wage <= 0m) return (0m, 0m, 0m);

        var insurable = wage;
        if (minWage > 0m && insurable < minWage) insurable = minWage;
        if (maxWage > 0m && insurable > maxWage) insurable = maxWage;
        if (insurable < 0m) insurable = 0m;

        var employee = RoundingPolicy.Money(insurable * employeePct / 100m);
        var employer = RoundingPolicy.Money(insurable * employerPct / 100m);
        return (RoundingPolicy.Money(insurable), employee, employer);
    }

    /// <summary>
    /// حصة العامل في التأمينات ما تزيدش عن أجره: مفيش خصم أكبر من اللي الموظف استحقه الشهر ده.
    /// الفرق بين الحصة المحسوبة واللي الأجر يغطيه بتتحمله الشركة (بيتحوّل على حصة صاحب العمل)،
    /// عشان: (١) المبلغ اللي بيتورّد للتأمينات يفضل هو هو — مش بنقلل الاشتراك، (٢) القيد يفضل
    /// متوازن، (٣) الصافي ما يبقاش سالب. ده اللي بيحصل في السوق المصري لما أجر العامل يقل عن
    /// الحد الأدنى لأجر الاشتراك: الاشتراك بيتحسب على الحد الأدنى، والشركة بتغطي الفرق بدل ما
    /// تخصمه من أجر أقل من الاشتراك نفسه.
    /// </summary>
    public static (decimal EmployeeShare, decimal EmployerShare) CapEmployeeShareToWage(
        decimal employeeShare, decimal employerShare, decimal payableWage)
    {
        if (employeeShare <= 0m) return (0m, employerShare);
        var wage = Math.Max(0m, payableWage);
        if (employeeShare <= wage) return (employeeShare, employerShare);
        var shortfall = RoundingPolicy.Money(employeeShare - wage);
        return (RoundingPolicy.Money(wage), RoundingPolicy.Money(employerShare + shortfall));
    }

    /// <summary>
    /// مكافأة نهاية الخدمة: أول ٥ سنين بنسبة شهر عن كل سنة، وبعد كده بنسبة تانية —
    /// النسبتين من الإعدادات، والأجر الأساسي هو اللي بيتحسب عليه.
    /// </summary>
    public static decimal EndOfServiceAward(decimal monthlyWage, decimal yearsOfService,
        decimal firstFiveMonthsPerYear, decimal afterFiveMonthsPerYear)
    {
        if (monthlyWage <= 0m || yearsOfService <= 0m) return 0m;

        var firstSpan = Math.Min(yearsOfService, 5m);
        var rest = Math.Max(0m, yearsOfService - 5m);

        var months = firstSpan * firstFiveMonthsPerYear + rest * afterFiveMonthsPerYear;
        return RoundingPolicy.Money(monthlyWage * months);
    }

    /// <summary>سنوات الخدمة بالكسور (يوم/٣٦٥.٢٥) — للاستخدام في المكافأة.</summary>
    public static decimal YearsOfService(DateOnly hireDate, DateOnly asOf)
    {
        if (asOf <= hireDate) return 0m;
        var days = asOf.DayNumber - hireDate.DayNumber;
        return RoundingPolicy.Round(days / 365.25m, 3);
    }

    /// <summary>تقريب ساعات الإضافي لأقرب ربع ساعة حسب سياسة الشركة (٠ = بدون تقريب).</summary>
    public static decimal RoundOvertimeHours(decimal hours, int stepMinutes)
    {
        if (hours <= 0m) return 0m;
        if (stepMinutes <= 0) return RoundingPolicy.Round(hours, 2);

        var step = stepMinutes / 60m;
        var rounded = Math.Round(hours / step, MidpointRounding.ToZero) * step;
        return RoundingPolicy.Round(rounded, 3);
    }

    /// <summary>قيمة ساعة الإضافي بمعامل النوع (عادي/عطلة/ليلي).</summary>
    public static decimal OvertimeAmount(decimal monthlySalary, decimal hours, decimal factor,
        int monthlyHours = 240)
    {
        if (monthlySalary <= 0m || hours <= 0m || monthlyHours <= 0) return 0m;
        var hourly = monthlySalary / monthlyHours;
        return RoundingPolicy.Money(hourly * hours * factor);
    }
}
