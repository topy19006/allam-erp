using System.Globalization;
using AllamErp.Domain.Common;
using FluentAssertions;
using Xunit;

namespace AllamErp.Domain.Tests;

public class RoundingPolicyTests
{
    private static decimal D(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("0.00005", "0.0001")]
    [InlineData("0.00004", "0.0000")]
    [InlineData("0.00015", "0.0002")]
    [InlineData("-0.00005", "-0.0001")]
    [InlineData("0.0050", "0.0050")]
    public void Money_keeps_four_decimals_and_rounds_away_from_zero(string input, string expected)
    {
        RoundingPolicy.Money(D(input)).Should().Be(D(expected));
    }

    [Theory]
    [InlineData("0.005", "0.01")]
    [InlineData("0.015", "0.02")]
    [InlineData("0.0049", "0.00")]
    [InlineData("-0.005", "-0.01")]
    [InlineData("-0.0049", "0.00")]
    public void Cash_rounds_to_the_currency_unit_away_from_zero(string input, string expected)
    {
        RoundingPolicy.Cash(D(input)).Should().Be(D(expected));
    }

    [Theory]
    [InlineData("1.2345", "1.235")]
    [InlineData("1.2344", "1.234")]
    [InlineData("0.0005", "0.001")]
    public void Quantity_keeps_three_decimals(string input, string expected)
    {
        RoundingPolicy.Quantity(D(input)).Should().Be(D(expected));
    }

    [Fact]
    public void Percent_keeps_two_decimals()
    {
        RoundingPolicy.Percent(D("14.005")).Should().Be(D("14.01"));
    }
}
