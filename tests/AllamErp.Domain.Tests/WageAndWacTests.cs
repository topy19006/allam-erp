using AllamErp.Domain.Calculators;
using FluentAssertions;
using Xunit;

namespace AllamErp.Domain.Tests;

public class WageAndWacTests
{
    [Fact]
    public void Piece_wage_uses_good_quantity()
    {
        WageCalculator.PieceWage(100, 10, 2m, deductDefects: false).Should().Be(200m);
    }

    [Fact]
    public void Piece_wage_can_deduct_defects_when_enabled()
    {
        WageCalculator.PieceWage(100, 10, 2m, deductDefects: true).Should().Be(180m);
    }

    [Fact]
    public void Piece_wage_never_goes_negative()
    {
        WageCalculator.PieceWage(5, 20, 3m, deductDefects: true).Should().Be(0m);
    }

    [Fact]
    public void Payroll_net_subtracts_deductions()
    {
        WageCalculator.PayrollNet(5000m, 800m, 100m, 300m, 200m, 500m, 150m, 50m).Should().Be(5700m);
    }

    [Fact]
    public void Payroll_net_is_floored_at_zero()
    {
        WageCalculator.PayrollNet(1000m, 0m, 0m, 0m, 0m, 900m, 500m, 0m).Should().Be(0m);
    }

    [Fact]
    public void Absence_deduction_is_prorated()
    {
        WageCalculator.AbsenceDeduction(6000m, 2, 30).Should().Be(400m);
    }

    [Fact]
    public void Weighted_average_blends_old_stock_with_new_receipt()
    {
        WacCalculator.NewAverage(100m, 10m, 50m, 13m).Should().Be(11m);
    }

    [Fact]
    public void Weighted_average_of_empty_stock_is_the_incoming_cost()
    {
        WacCalculator.NewAverage(0m, 0m, 40m, 12.5m).Should().Be(12.5m);
    }

    [Fact]
    public void Weighted_average_with_zero_total_quantity_is_zero()
    {
        WacCalculator.NewAverage(0m, 0m, 0m, 0m).Should().Be(0m);
    }
}
