using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using Xunit;

namespace AllamErp.Domain.Tests;

/// <summary>
/// تسعير السبلميشن بالهامش على سعر البيع: السعر = التكلفة ÷ (١ − الهامش)،
/// والجدول من ١٠٪ لـ١٠٠٪، و١٠٠٪ حد نظري مفيش سعر عنده.
/// </summary>
public sealed class CostMarginPricingTests
{
    [Theory]
    [InlineData(100, 10, 111.1111)]
    [InlineData(100, 20, 125)]
    [InlineData(100, 30, 142.8571)]
    [InlineData(100, 50, 200)]
    public void Price_is_cost_divided_by_one_minus_margin(decimal cost, decimal margin, decimal expected)
    {
        Assert.Equal(expected, CostMarginPricing.PriceForMargin(cost, margin));
    }

    [Fact]
    public void Hundred_percent_margin_is_rejected()
    {
        Assert.Throws<DomainException>(() => CostMarginPricing.PriceForMargin(100m, 100m));
    }

    [Fact]
    public void Ladder_goes_from_ten_to_hundred_by_ten()
    {
        var steps = CostMarginPricing.Build(costPerUnit: 100m, units: 50m);

        Assert.Equal(10, steps.Count);
        Assert.Equal(10, steps[0].MarginPct);
        Assert.Equal(100, steps[^1].MarginPct);
        Assert.Equal(111.1111m, steps[0].PricePerUnit);
        Assert.Equal(RoundingPolicy.Money(steps[0].PricePerUnit * 50m), steps[0].TotalRevenue);

        // الربح بالجنيه = الإيراد × النسبة.
        var expectedProfit = RoundingPolicy.Money(steps[3].TotalRevenue - 100m * 50m);
        Assert.Equal(expectedProfit, steps[3].Profit);
    }

    [Fact]
    public void Profit_at_the_ladder_equals_the_margin_share_of_revenue()
    {
        var step = CostMarginPricing.Build(250m, 10m).First(s => s.MarginPct == 40);
        var marginShare = RoundingPolicy.Money(step.TotalRevenue * 0.40m);
        Assert.InRange(step.Profit, marginShare - 0.05m, marginShare + 0.05m);
    }
}
