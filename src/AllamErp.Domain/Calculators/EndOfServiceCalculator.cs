using AllamErp.Domain.Common;

namespace AllamErp.Domain.Calculators;

/// <summary>
/// مكافأة نهاية الخدمة: شهر عن كل سنة من أول ٥ سنوات وشهر ونصف بعدها، بحد أقصى ٢٤ شهر
/// (قانون العمل المصري ١٢/٢٠٠٣). النسب والحد الأقصى معاملات عشان تتظبط من الإعدادات لو القانون اتغيّر.
/// </summary>
public static class EndOfServiceCalculator
{
    public const decimal DefaultFirstFiveYearsMonthsPerYear = 1m;
    public const decimal DefaultAfterFiveYearsMonthsPerYear = 1.5m;
    public const decimal DefaultMaxMonths = 24m;

    /// <summary>سنوات الخدمة بالكسور من تاريخ التعيين لتاريخ نهاية الخدمة (يوم ٣٠ في الشهر الكامل).</summary>
    public static decimal YearsOfService(DateOnly hireDate, DateOnly endDate)
    {
        if (endDate <= hireDate) return 0m;
        var months = ((endDate.Year - hireDate.Year) * 12) + endDate.Month - hireDate.Month;
        if (endDate.Day < hireDate.Day) months -= 1;
        if (months <= 0) return 0m;
        return RoundingPolicy.Round(months / 12m, 4);
    }

    public static decimal Calculate(DateOnly hireDate, DateOnly endDate, decimal monthlyWage,
        decimal firstFiveYearsMonthsPerYear = DefaultFirstFiveYearsMonthsPerYear,
        decimal afterFiveYearsMonthsPerYear = DefaultAfterFiveYearsMonthsPerYear,
        decimal maxMonths = DefaultMaxMonths)
    {
        if (monthlyWage < 0m) throw new DomainException("الأجر الشهري لا يكون سالبًا");
        var years = YearsOfService(hireDate, endDate);
        if (years <= 0m) return 0m;

        var firstPart = Math.Min(years, 5m) * Math.Max(0m, firstFiveYearsMonthsPerYear);
        var restPart = Math.Max(0m, years - 5m) * Math.Max(0m, afterFiveYearsMonthsPerYear);
        var months = firstPart + restPart;
        if (maxMonths > 0m) months = Math.Min(months, maxMonths);

        return RoundingPolicy.Money(months * monthlyWage);
    }
}
