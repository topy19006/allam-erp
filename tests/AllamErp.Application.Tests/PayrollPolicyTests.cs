using AllamErp.Domain.Calculators;
using FluentAssertions;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// سياسة الغياب منقولة من calculate_payroll_net_with_policy — نفس الأرقام المتوقعة.
/// </summary>
public class PayrollPolicyTests
{
    [Theory]
    [InlineData(PayrollPolicy.Fixed26Days, 26)]
    [InlineData(PayrollPolicy.Fixed30Days, 30)]
    [InlineData(PayrollPolicy.CalendarDays, 31)]
    [InlineData(PayrollPolicy.WorkingDays, 22)]
    public void Basis_days_follow_the_policy(string basis, int expected)
    {
        PayrollPolicy.BasisDays(basis, 31, 22).Should().Be(expected);
    }

    [Fact]
    public void Monthly_absence_uses_the_basis_day_rate()
    {
        // راتب 6000 على أساس ٣٠ يوم → اليومية 200، غياب يومين = 400
        var result = PayrollPolicy.CalculateNet("monthly", 6000m, 2, 30, 22,
            PayrollPolicy.Fixed30Days, 0m, 0m, 0m, 0m);

        result.AbsenceDeduction.Should().Be(400m);
        result.NetPay.Should().Be(5600m);
        result.CarriedForwardDebt.Should().Be(0m);
    }

    [Fact]
    public void Full_month_absence_deducts_the_whole_salary()
    {
        var result = PayrollPolicy.CalculateNet("monthly", 6000m, 30, 30, 22,
            PayrollPolicy.Fixed30Days, 0m, 0m, 0m, 0m);

        result.AbsenceDeduction.Should().Be(6000m);
        result.NetPay.Should().Be(0m);
    }

    [Fact]
    public void Negative_net_carries_forward_as_debt()
    {
        // مستحقات 1000، خصم 300، مديونية سابقة 900 → صافي 0 ومديونية 200
        var result = PayrollPolicy.CalculateNet("piece", 0m, 0, 30, 22,
            PayrollPolicy.Fixed30Days, 1000m, 0m, 300m, 900m);

        result.NetPay.Should().Be(0m);
        result.CarriedForwardDebt.Should().Be(200m);
    }

    [Fact]
    public void Piece_worker_has_no_base_salary_or_absence_deduction()
    {
        var result = PayrollPolicy.CalculateNet("stage", 5000m, 4, 30, 22,
            PayrollPolicy.Fixed30Days, 1200m, 100m, 0m, 0m);

        result.BaseSalary.Should().Be(0m);
        result.AbsenceDeduction.Should().Be(0m);
        result.NetPay.Should().Be(1300m);
    }

    /// <summary>
    /// الافتراضي ٢٦ يوم في مكان واحد: القيمة الفاضية والمش معروفة بترجع <see cref="PayrollPolicy.Default"/>،
    /// و«بدون خصم» بتفضل «بدون خصم» مش بتتحول لأيام الشهر.
    /// </summary>
    [Fact]
    public void Default_absence_basis_is_one_constant()
    {
        PayrollPolicy.Default.Should().Be(PayrollPolicy.Fixed26Days);
        PayrollPolicy.Normalize(null).Should().Be(PayrollPolicy.Default);
        PayrollPolicy.Normalize("").Should().Be(PayrollPolicy.Default);
        PayrollPolicy.Normalize("hourly").Should().Be(PayrollPolicy.Default, "مفيش أساس بالساعة في المسير");
        PayrollPolicy.Normalize("none").Should().Be(PayrollPolicy.NoDeduction);
        PayrollPolicy.Normalize("daily").Should().Be(PayrollPolicy.CalendarDays);
        PayrollPolicy.Label("anything").Should().Be(PayrollPolicy.Label(PayrollPolicy.Default));
    }
}
