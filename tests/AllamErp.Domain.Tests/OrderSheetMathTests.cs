using AllamErp.Domain.Calculators;
using FluentAssertions;
using Xunit;

namespace AllamErp.Domain.Tests;

public class OrderSheetMathTests
{
    [Fact]
    public void Variance_is_actual_minus_estimated()
    {
        OrderSheetMath.Variance(1200m, 1000m).Should().Be(200m);
        OrderSheetMath.Variance(800m, 1000m).Should().Be(-200m);
    }

    [Fact]
    public void Variance_percent_is_relative_to_estimated()
    {
        OrderSheetMath.VariancePercent(1200m, 1000m).Should().Be(20m);
        OrderSheetMath.VariancePercent(900m, 1000m).Should().Be(-10m);
    }

    [Fact]
    public void Variance_percent_is_zero_when_nothing_was_estimated()
    {
        OrderSheetMath.VariancePercent(500m, 0m).Should().Be(0m);
    }

    [Fact]
    public void Remaining_after_delivery_never_goes_negative()
    {
        OrderSheetMath.RemainingToDeliver(500, 200).Should().Be(300);
        OrderSheetMath.RemainingToDeliver(500, 620).Should().Be(0);
    }

    [Fact]
    public void Actual_cost_adds_the_lines_to_the_order_extra()
    {
        OrderSheetMath.ActualCost(new[] { 100m, 50.5m }, 25m).Should().Be(175.5m);
    }
}
