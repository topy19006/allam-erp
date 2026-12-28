using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using FluentAssertions;
using Xunit;

namespace AllamErp.Domain.Tests;

/// <summary>
/// أرقام الموارد البشرية المفصلية: مكافأة نهاية الخدمة بحدها القانوني، خصم الغياب حسب الأساس
/// المختار، والإضافي بمعامله. أي رقم هنا غلط معناه فلوس موظف أو فلوس محمد.
/// </summary>
public sealed class HrMoneyNumbersTests
{
    [Fact]
    public void End_of_service_is_capped_at_twenty_four_months()
    {
        // ٢٦ سنة خدمة: ٥×١ + ٢١×١٫٥ = ٣٦٫٥ شهر → الحد ٢٤ شهر → ٢٤ × ١٠٠٠٠
        var amount = EndOfServiceCalculator.Calculate(new DateOnly(2000, 1, 1), new DateOnly(2026, 1, 1), 10000m);
        amount.Should().Be(240000m, "قانون العمل المصري: الحد الأقصى أجر ٢٤ شهر");
    }

    [Fact]
    public void End_of_service_splits_at_five_years()
    {
        // ٧ سنين: ٥×١ + ٢×١٫٥ = ٨ شهور × ١٠٠٠٠
        EndOfServiceCalculator.Calculate(new DateOnly(2019, 1, 1), new DateOnly(2026, 1, 1), 10000m)
            .Should().Be(80000m);

        // ٣ سنين: ٣×١ فقط
        EndOfServiceCalculator.Calculate(new DateOnly(2023, 1, 1), new DateOnly(2026, 1, 1), 10000m)
            .Should().Be(30000m);
    }

    [Fact]
    public void Absence_deduction_uses_the_chosen_basis()
    {
        // ٦٠٠٠ على أساس ٢٦ يوم، غياب يومين → ٦٠٠٠÷٢٦×٢ = ٤٦١٫٥٣٨٥
        // (السياسة بتحفظ ٤ خانات عشرية للوسط الحسابي، والتقفيل النقدي بيتقرّب لخانتين بـCash)
        WageCalculator.AbsenceDeduction(6000m, 2, 26).Should().Be(461.5385m);
        RoundingPolicy.Cash(WageCalculator.AbsenceDeduction(6000m, 2, 26)).Should().Be(461.54m);
        // نفس الراتب على أساس ٣٠ يوم → ٤٠٠
        WageCalculator.AbsenceDeduction(6000m, 2, 30).Should().Be(400m);
    }

    [Fact]
    public void Overtime_uses_the_hourly_rate_and_the_factor()
    {
        // ٦٠٠٠ ÷ ٢٤٠ ساعة = ٢٥/ساعة × ٥ ساعات × ١٫٥ = ١٨٧٫٥٠
        PayrollTaxCalculator.OvertimeAmount(6000m, 5m, 1.5m, 240).Should().Be(187.50m);
        // يوم عطلة بمعامل ٢ → ٢٥٠
        PayrollTaxCalculator.OvertimeAmount(6000m, 5m, 2m, 240).Should().Be(250m);
    }

    [Fact]
    public void Income_tax_matches_the_2024_brackets_for_a_known_salary()
    {
        // ١٠٠٠٠ شهري = ١٢٠٠٠٠ سنوي − إعفاء ٢٠٠٠٠ = ١٠٠٠٠٠ خاضع
        // ٤٠٠٠٠×٠٪ + ١٥٠٠٠×١٠٪ + ١٥٠٠٠×١٥٪ + ٣٠٠٠٠×٢٠٪ = ٠ + ١٥٠٠ + ٢٢٥٠ + ٦٠٠٠ = ٩٧٥٠ سنوي
        var brackets = IncomeTaxCalculator.ParseBrackets(IncomeTaxCalculator.DefaultBrackets);
        var annual = IncomeTaxCalculator.AnnualTax(100000m, brackets);
        annual.Should().Be(9750m);
        IncomeTaxCalculator.MonthlyTax(10000m, 20000m, brackets).Should().Be(812.50m);
    }
}
