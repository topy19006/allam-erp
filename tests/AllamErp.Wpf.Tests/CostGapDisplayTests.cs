using AllamErp.Application.Services;
using AllamErp.Wpf.ViewModels;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// تكلفة مش مسجلة مش صفر. الصنف اللي متكلفته مسجلة كان بيطلع ربحه مساوي لإيراده
/// وهامشه ١٠٠٪ — رقم واثق وهو غلط. الشاشة دلوقتي بتقول «مش مسجلة» وتحط الهامش «—».
/// </summary>
public sealed class CostGapDisplayTests
{
    private static SalesItemRow Item(decimal revenue, decimal cost, decimal revenueWithoutCost) =>
        new("صنف اختبار", 10m, revenue, cost, revenue - cost,
            revenue > 0m ? (revenue - cost) / revenue * 100m : 0m, revenueWithoutCost);

    private static SalesCustomerRow Customer(decimal revenue, decimal cost, decimal revenueWithoutCost) =>
        new(1, "C-1", "عميل اختبار", "فرد", revenue, 0m, revenue, cost, revenue - cost,
            revenue > 0m ? (revenue - cost) / revenue * 100m : 0m, 1, revenueWithoutCost);

    [Fact]
    public void Item_without_recorded_cost_shows_not_recorded_and_no_margin()
    {
        var row = new SalesItemRowItem(Item(1000m, 0m, 1000m));

        row.CostMissing.Should().BeTrue();
        row.CostLabel.Should().Be(SalesItemRowItem.CostGapText, "التكلفة صفر مش رقم، دي تكلفة مش مسجلة");
        row.PctLabel.Should().Be("—", "الهامش مش معروف — ١٠٠٪ رقم واثق وهو غلط");
        row.PctLabel.Should().NotBe("١٠٠٫٠٪");
        row.Tone.Should().Be("neutral", "مش ربح أخضر وهو مش معروف");
    }

    [Fact]
    public void Item_with_recorded_cost_keeps_its_numbers()
    {
        var row = new SalesItemRowItem(Item(1000m, 700m, 0m));

        row.CostMissing.Should().BeFalse();
        row.CostLabel.Should().NotBe(SalesItemRowItem.CostGapText);
        row.PctLabel.Should().Contain("%", "النسبة بتتعرض بعلامة النسبة");
        row.PctLabel.Should().NotBe("—");
        row.Tone.Should().Be("success");
    }

    [Fact]
    public void Item_with_partly_recorded_cost_is_flagged_too()
    {
        // صنفين: واحد بتكلفة وواحد من غيرها — السطر كله بيتحط عليه العلامة.
        var row = new SalesItemRowItem(Item(1000m, 200m, 400m));

        row.CostMissing.Should().BeTrue();
        row.PctLabel.Should().Be("—");
    }

    [Fact]
    public void Customer_row_without_recorded_cost_shows_no_margin()
    {
        var missing = new SalesCustomerRowItem(Customer(5000m, 0m, 5000m));
        missing.CostMissing.Should().BeTrue();
        missing.PctLabel.Should().Be("—");

        var known = new SalesCustomerRowItem(Customer(5000m, 3000m, 0m));
        known.CostMissing.Should().BeFalse();
        known.PctLabel.Should().NotBe("—");
    }
}
