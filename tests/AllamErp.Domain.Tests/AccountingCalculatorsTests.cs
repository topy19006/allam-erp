using AllamErp.Domain.Calculators;
using FluentAssertions;
using Xunit;

namespace AllamErp.Domain.Tests;

/// <summary>حسابات القسم ٢: ضريبة كسب العمل، مكافأة نهاية الخدمة، وتحقق المبالغ.</summary>
public class AccountingCalculatorsTests
{
    private static readonly IReadOnlyList<TaxBracket> Brackets =
        IncomeTaxCalculator.ParseBrackets(IncomeTaxCalculator.DefaultBrackets);

    [Theory]
    [InlineData(0, 0)]
    [InlineData(20000, 0)]     // أقل من الإعفاء
    [InlineData(40000, 0)]     // أول شريحة ٠٪
    [InlineData(50000, 1000)]  // ١٠٠٠٠ × ١٠٪
    [InlineData(200000, 29750)]
    [InlineData(500000, 99750)]
    public void Annual_tax_follows_the_progressive_brackets(decimal taxable, decimal expected)
    {
        IncomeTaxCalculator.AnnualTax(taxable, Brackets).Should().Be(expected);
    }

    [Fact]
    public void Monthly_tax_is_the_annual_tax_twelfth_after_the_personal_exemption()
    {
        // ٦٠٠٠ شهري = ٧٢٠٠٠ سنوي − ٢٠٠٠٠ إعفاء = ٥٢٠٠٠ خاضع
        IncomeTaxCalculator.MonthlyTax(6000m, 20000m, Brackets).Should().Be(100m);
        IncomeTaxCalculator.MonthlyTax(1500m, 20000m, Brackets).Should().Be(0m);
        IncomeTaxCalculator.MonthlyTax(0m, 20000m, Brackets).Should().Be(0m);
    }

    [Fact]
    public void Tax_brackets_can_be_overridden_from_settings_and_reject_bad_input()
    {
        var custom = IncomeTaxCalculator.ParseBrackets("10000:0,0:20");
        IncomeTaxCalculator.AnnualTax(20000m, custom).Should().Be(2000m);

        var act = () => IncomeTaxCalculator.ParseBrackets("abc");
        act.Should().Throw<Exception>();
    }

    [Theory]
    [InlineData("2016-01-01", "2026-01-01", 6000, 75000)] // ١٠ سنوات: ٥ × ١ + ٥ × ١٫٥ = ١٢٫٥ شهر
    [InlineData("2024-01-01", "2026-01-01", 6000, 12000)] // سنتين
    [InlineData("2020-01-01", "2026-01-01", 6000, 39000)] // ٦ سنوات: ٥ + ١٫٥ = ٦٫٥ شهر
    public void End_of_service_pays_one_month_then_one_and_a_half(string hire, string end, decimal wage,
        decimal expected)
    {
        var amount = EndOfServiceCalculator.Calculate(DateOnly.Parse(hire), DateOnly.Parse(end), wage);
        amount.Should().Be(expected);
    }

    [Fact]
    public void End_of_service_is_capped_at_the_maximum_months()
    {
        // ٣٠ سنة × ١٫٥ = ٤٥ شهر، بس الحد الأقصى ٢٤ شهر
        var amount = EndOfServiceCalculator.Calculate(new DateOnly(1996, 1, 1), new DateOnly(2026, 1, 1), 5000m);
        amount.Should().Be(120000m);
    }

    [Fact]
    public void Years_of_service_counts_full_months_only()
    {
        EndOfServiceCalculator.YearsOfService(new DateOnly(2025, 1, 15), new DateOnly(2026, 1, 14)).Should().Be(0.9167m);
        EndOfServiceCalculator.YearsOfService(new DateOnly(2025, 1, 15), new DateOnly(2026, 1, 15)).Should().Be(1m);
    }

    [Fact]
    public void Amount_policy_rejects_zero_negative_over_limit_and_unconfirmed_large_amounts()
    {
        AmountPolicy.Validate(0m).Should().Contain(AmountPolicy.ZeroOrNegative);
        AmountPolicy.Validate(-5m).Should().Contain(AmountPolicy.Negative);
        AmountPolicy.Validate(1500m, maxAmount: 1000m).Should().ContainSingle();
        AmountPolicy.Validate(900m, confirmThreshold: 500m).Should().ContainSingle();
        AmountPolicy.Validate(900m, confirmThreshold: 500m, confirmed: true).Should().BeEmpty();
        AmountPolicy.Validate(100m).Should().BeEmpty();
        AmountPolicy.Validate(0m, allowZero: true).Should().BeEmpty();
    }
}
