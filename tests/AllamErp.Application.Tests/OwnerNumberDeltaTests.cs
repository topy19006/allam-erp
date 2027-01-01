using AllamErp.Application.Services.Insights;
using FluentAssertions;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// لوحة المالك: كل كارت كان بيكتب «▲100.0%» لما الشهر اللي فات مالوش رقم. النسبة دي مالهاش
/// أساس — مفيش مقارنة أصلًا — والصح إن الكارت يقول إن مفيش شهر سابق بدل ما يخترع زيادة ١٠٠٪.
/// </summary>
public sealed class OwnerNumberDeltaTests
{
    [Fact]
    public void Zero_previous_month_has_no_percentage()
    {
        var number = new OwnerNumber("sales", "المبيعات", Value: 85_000m, Previous: 0m);

        number.HasBaseline.Should().BeFalse("الشهر اللي فات مفيش فيه مبيعات، فمفيش نسبة تتقارن");
        number.DeltaPct.Should().Be(0m);
        number.DeltaLabel.Should().Be(OwnerNumber.NoBaselineLabel);
        number.DeltaLabel.Should().NotContain("▲");
        number.DeltaLabel.Should().NotContain("100");
    }

    [Fact]
    public void Empty_month_on_both_sides_has_no_percentage_either()
    {
        var number = new OwnerNumber("profit", "الربح", Value: 0m, Previous: 0m);

        number.HasBaseline.Should().BeFalse();
        number.DeltaLabel.Should().Be(OwnerNumber.NoBaselineLabel);
    }

    [Fact]
    public void A_real_baseline_still_shows_the_arrow_and_the_percentage()
    {
        var up = new OwnerNumber("sales", "المبيعات", Value: 1_200m, Previous: 1_000m);
        up.HasBaseline.Should().BeTrue();
        up.DeltaPct.Should().Be(20m);
        up.DeltaLabel.Should().Contain("▲").And.Contain("20.0");

        var down = new OwnerNumber("sales", "المبيعات", Value: 800m, Previous: 1_000m);
        down.DeltaPct.Should().Be(-20m);
        down.DeltaLabel.Should().Contain("▼").And.Contain("20.0");
    }
}
