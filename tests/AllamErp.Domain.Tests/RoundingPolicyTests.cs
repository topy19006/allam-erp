using AllamErp.Domain.Common;
using FluentAssertions;
using Xunit;

namespace AllamErp.Domain.Tests;

public class RoundingPolicyTests
{
    [Theory]
    [InlineData(0.005, 0.01)]
    [InlineData(0.015, 0.02)]
    [InlineData(0.0049, 0.00)]
    [InlineData(0.00005, 0.0001)]
    [InlineData(0.0001, 0.0001)]
    [InlineData(-0.005, -0.01)]
    [InlineData(-0.0049, 0.00)]
    public void Money_rounds_midpoint_away_from_zero(decimal input, decimal expected)
    {
        RoundingPolicy.Money(input).Should().Be(expected);
    }

    [Theory]
    [InlineData(1.2345, 1.235)]
    [InlineData(1.2344, 1.234)]
    [InlineData(0.0005, 0.001)]
    public void Quantity_keeps_three_decimals(decimal input, decimal expected)
    {
        RoundingPolicy.Quantity(input).Should().Be(expected);
    }

    [Fact]
    public void Percent_keeps_two_decimals()
    {
        RoundingPolicy.Percent(14.005m).Should().Be(14.01m);
    }
}
