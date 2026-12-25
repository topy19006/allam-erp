using AllamErp.Domain.Common;

namespace AllamErp.Domain.Calculators;

/// <summary>شريحة ضريبة: الحد الأعلى للدخل السنوي ونسبتها. الحد صفر معناه «ما فوق كده».</summary>
public sealed record TaxBracket(decimal UpTo, decimal RatePct);

/// <summary>
/// ضريبة كسب العمل على الدخل السنوي بشرائح تصاعدية. الشرائح والإعفاء الشخصي بيتقروا من
/// الإعدادات (بتتغير بقانون)، والقيم الافتراضية هي شرائح القانون المصري الحالية.
/// </summary>
public static class IncomeTaxCalculator
{
    public const string DefaultBrackets = PayrollStatutoryDefaults.BracketsSpec;
    public const decimal DefaultAnnualExemption = PayrollStatutoryDefaults.AnnualExemption;

    /// <summary>«حد:نسبة,حد:نسبة» — الحد صفر في آخر شريحة معناه بلا حد.</summary>
    public static IReadOnlyList<TaxBracket> ParseBrackets(string? spec)
    {
        var text = string.IsNullOrWhiteSpace(spec) ? DefaultBrackets : spec;
        var brackets = new List<TaxBracket>();
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var pieces = part.Split(':', StringSplitOptions.TrimEntries);
            if (pieces.Length != 2) throw new DomainException($"شريحة ضريبة غير صحيحة: {part}");
            if (!decimal.TryParse(pieces[0], System.Globalization.NumberStyles.Number,
                    System.Globalization.CultureInfo.InvariantCulture, out var upTo) || upTo < 0m)
                throw new DomainException($"حد شريحة غير صحيح: {part}");
            if (!decimal.TryParse(pieces[1], System.Globalization.NumberStyles.Number,
                    System.Globalization.CultureInfo.InvariantCulture, out var rate) || rate < 0m || rate > 100m)
                throw new DomainException($"نسبة شريحة غير صحيحة: {part}");
            brackets.Add(new TaxBracket(upTo, rate));
        }

        if (brackets.Count == 0) throw new DomainException("مفيش شرائح ضريبة");
        return brackets.OrderBy(b => b.UpTo == 0m ? decimal.MaxValue : b.UpTo).ToList();
    }

    /// <summary>الضريبة السنوية على دخل سنوي خاضع (بعد الإعفاء الشخصي).</summary>
    public static decimal AnnualTax(decimal annualTaxableIncome, IReadOnlyList<TaxBracket> brackets)
    {
        if (annualTaxableIncome <= 0m) return 0m;

        var tax = 0m;
        var lower = 0m;
        foreach (var bracket in brackets)
        {
            var upper = bracket.UpTo == 0m ? decimal.MaxValue : bracket.UpTo;
            if (annualTaxableIncome <= lower) break;

            var slice = Math.Min(annualTaxableIncome, upper) - lower;
            if (slice > 0m) tax += slice * bracket.RatePct / 100m;
            lower = upper;
            if (upper == decimal.MaxValue) break;
        }

        return RoundingPolicy.Money(tax);
    }

    /// <summary>ضريبة الشهر = ضريبة الدخل السنوي المكافئ ÷ ١٢، بعد الإعفاء الشخصي السنوي.</summary>
    public static decimal MonthlyTax(decimal monthlyGross, decimal annualExemption, IReadOnlyList<TaxBracket> brackets)
    {
        if (monthlyGross <= 0m) return 0m;
        var annual = monthlyGross * 12m;
        var taxable = Math.Max(0m, annual - Math.Max(0m, annualExemption));
        return RoundingPolicy.Money(AnnualTax(taxable, brackets) / 12m);
    }
}
