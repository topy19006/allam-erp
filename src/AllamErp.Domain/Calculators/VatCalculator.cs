using AllamErp.Domain.Common;

namespace AllamErp.Domain.Calculators;

/// <summary>نتيجة حساب ضريبة القيمة المضافة: الأساس والنسبة والضريبة والإجمالي.</summary>
public readonly record struct VatResult(decimal BaseAmount, decimal RatePct, decimal VatAmount, decimal Total)
{
    /// <summary>الإجمالي ناقص الأساس ناقص الضريبة — لازم يطلع صفر عشان القيد يتوازن.</summary>
    public decimal Residual => RoundingPolicy.Cash(Total - BaseAmount - VatAmount);
}

/// <summary>
/// ضريبة القيمة المضافة (١٤٪ افتراضي): الضريبة بتتحسب على الأساس مش على الإجمالي،
/// وبتتقرب للقرش، والفرق بينها وبين الناتج النظري لازم يفضل أقل من قرش.
/// </summary>
public static class VatCalculator
{
    public const decimal DefaultRatePct = 14m;
    public const decimal Piaster = 0.01m;

    /// <summary>الضريبة النظرية على أساس معروف، مقرّبة للقرش.</summary>
    public static decimal ExpectedVat(decimal baseAmount, decimal ratePct = DefaultRatePct) =>
        RoundingPolicy.Cash(baseAmount * ratePct / 100m);

    /// <summary>ضريبة على أساس معروف: الضريبة = الأساس × النسبة.</summary>
    public static VatResult OnBase(decimal baseAmount, decimal ratePct = DefaultRatePct)
    {
        Validate(baseAmount, ratePct);
        var basis = RoundingPolicy.Cash(baseAmount);
        var vat = ExpectedVat(basis, ratePct);
        return new VatResult(basis, ratePct, vat, RoundingPolicy.Cash(basis + vat));
    }

    /// <summary>
    /// استخراج الأساس من إجمالي شامل الضريبة: الأساس = الإجمالي ÷ (١ + النسبة)،
    /// والضريبة = الإجمالي − الأساس، فالفرق صفر بالقرش مهما كان التقريب.
    /// </summary>
    public static VatResult OnInclusiveTotal(decimal total, decimal ratePct = DefaultRatePct)
    {
        Validate(total, ratePct);
        var gross = RoundingPolicy.Cash(total);
        var basis = ratePct == 0m ? gross : RoundingPolicy.Cash(gross / (1m + ratePct / 100m));
        return new VatResult(basis, ratePct, RoundingPolicy.Cash(gross - basis), gross);
    }

    /// <summary>هل الضريبة دي محسوبة على الأساس فعلًا؟ (الفرق أقل من قرش)</summary>
    public static bool IsTaxOnBase(decimal baseAmount, decimal vatAmount, decimal ratePct = DefaultRatePct) =>
        Math.Abs(vatAmount - ExpectedVat(baseAmount, ratePct)) < Piaster;

    private static void Validate(decimal amount, decimal ratePct)
    {
        if (amount < 0m) throw new DomainException("vat amount cannot be negative");
        if (ratePct < 0m || ratePct > 100m) throw new DomainException("vat rate must be between 0 and 100");
    }
}
