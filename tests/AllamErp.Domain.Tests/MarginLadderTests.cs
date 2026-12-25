using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace AllamErp.Domain.Tests;

/// <summary>
/// حاسبة الهامش: المستخدم بيدخل التكلفة والبرنامج بيطلّع السعر المطلوب.
/// القاعدة اللي محمد حددها (٢٠ ديسمبر): الهامش نسبة من **سعر البيع** مش markup على التكلفة.
/// </summary>
public class MarginLadderTests
{
    [Fact]
    public void Price_is_cost_divided_by_one_minus_margin()
    {
        // تكلفة ٧٠ وهامش ٣٠٪ → ٧٠ ÷ ٠٫٧ = ١٠٠ (مش ٧٠ × ١٫٣ = ٩١)
        MarginLadderCalculator.PriceFor(70m, 30m).Should().Be(100m);
        MarginLadderCalculator.PriceFor(100m, 50m).Should().Be(200m);
        MarginLadderCalculator.PriceFor(106.42m, 10m).Should().Be(118.2444m);
    }

    [Fact]
    public void The_row_reports_price_profit_and_order_totals()
    {
        var row = MarginLadderCalculator.Row(70m, 160m, 30m, MarginLadderCalculator.MaxSafeMarginPct);

        row.MarginPct.Should().Be(30m);
        row.PricePerUnit.Should().Be(100m);
        row.ProfitPerUnit.Should().Be(30m);
        row.TotalRevenue.Should().Be(16000m, "١٦٠ وحدة × ١٠٠");
        row.TotalProfit.Should().Be(4800m, "١٦٠ × ٣٠");
        row.IsTheoreticalLimit.Should().BeFalse();
    }

    [Fact]
    public void The_ladder_runs_from_ten_to_one_hundred_by_tens()
    {
        var ladder = MarginLadderCalculator.Build(50m, 1m, PricingUnits.Piece);

        ladder.Rows.Select(r => r.MarginPct).Should().Equal(
            new decimal[] { 10, 20, 30, 40, 50, 60, 70, 80, 90, 100 });
    }

    [Fact]
    public void One_hundred_percent_is_capped_and_flagged_not_infinite()
    {
        var ladder = MarginLadderCalculator.Build(50m, 1m, PricingUnits.Metre);
        var last = ladder.Rows[^1];

        last.IsTheoreticalLimit.Should().BeTrue();
        last.MarginPct.Should().Be(100m, "صف ١٠٠٪ ظاهر ومعلّم «حد نظري»");
        last.PricePerUnit.Should().Be(0m, "مفيش سعر عند ١٠٠٪ — الشاشة بتعرض «—»");
        last.PricePerUnit.Should().BeLessThan(decimal.MaxValue);
        ladder.Note.Should().NotBeNull("لازم تنبيه إن ١٠٠٪ حد أقصى نظري");
    }

    [Fact]
    public void A_custom_margin_can_be_added_to_the_ladder()
    {
        var ladder = MarginLadderCalculator.Build(100m, 1m, PricingUnits.Piece, extraMarginsPct: new[] { 15m, 33m });

        ladder.Rows.Select(r => r.MarginPct).Should().Contain(15m).And.Contain(33m);
        ladder.Rows.Single(r => r.MarginPct == 15m).PricePerUnit.Should().Be(117.6471m);
        ladder.Rows.Select(r => r.MarginPct).Should().BeInAscendingOrder();
    }

    [Fact]
    public void Zero_cost_gives_zero_price_and_negative_cost_is_clamped()
    {
        MarginLadderCalculator.PriceFor(0m, 30m).Should().Be(0m);
        MarginLadderCalculator.Row(-10m, 1m, 30m, 99m).PricePerUnit.Should().Be(0m);
    }

    [Fact]
    public void Quantity_defaults_to_one_and_never_divides_by_zero()
    {
        var ladder = MarginLadderCalculator.Build(100m, 0m, PricingUnits.Piece);
        ladder.Quantity.Should().Be(1m);
        ladder.Rows.All(r => r.TotalRevenue == r.PricePerUnit).Should().BeTrue();
    }

    [Fact]
    public void Units_follow_the_department_and_the_heading_names_the_unit()
    {
        PricingUnits.ForDepartment(Departments.Sewing).Should().Be(PricingUnits.Piece);
        PricingUnits.ForDepartment(Departments.Silk).Should().Be(PricingUnits.Piece);
        PricingUnits.ForDepartment(Departments.Dtf).Should().Be(PricingUnits.Metre, "محمد: الـDTF بيتحسب بالمتر بردو");
        PricingUnits.ForDepartment(Departments.Sub).Should().Be(PricingUnits.Metre);

        PricingUnits.PriceHeading(PricingUnits.Metre).Should().Be("سعر المتر المطلوب");
        PricingUnits.PriceHeading(PricingUnits.Piece).Should().Be("سعر القطعة المطلوب");
        PricingUnits.ProfitHeading(PricingUnits.Metre).Should().Be("الربح في المتر");
    }

    [Fact]
    public void The_ladder_carries_the_unit_so_nobody_mixes_metres_and_pieces()
    {
        var ladder = MarginLadderCalculator.Build(85m, 640m, PricingUnits.ForDepartment(Departments.Sub));

        ladder.Unit.Should().Be("متر");
        ladder.PriceHeading.Should().Be("سعر المتر المطلوب");
        ladder.Rows.Single(r => r.MarginPct == 20m).TotalRevenue
            .Should().Be(MarginLadderCalculator.Row(85m, 640m, 20m, 99m).TotalRevenue);
    }

    [Fact]
    public void Markup_on_cost_is_not_the_same_number_and_is_not_used()
    {
        var marginPrice = MarginLadderCalculator.PriceFor(100m, 25m);
        var markupPrice = 100m * 1.25m;

        marginPrice.Should().Be(133.3333m);
        marginPrice.Should().NotBe(markupPrice, "الهامش على سعر البيع مش markup على التكلفة");
    }

    [Fact]
    public void Price_for_100_percent_returns_the_safe_cap_not_zero()
    {
        // ١٠٠٪ مش سعر حقيقي (قسمة على صفر) — لازم ترجع سعر أقصى نسبة آمنة (٩٩٪)، مش صفر.
        var capped = MarginLadderCalculator.PriceFor(100m, 99m);

        MarginLadderCalculator.PriceFor(100m, 100m).Should().Be(capped);
        MarginLadderCalculator.PriceFor(100m, 140m).Should().Be(capped);
        MarginLadderCalculator.PriceFor(100m, 100m).Should().BeGreaterThan(0m, "سعر صفر معناه بيع ببلاش");
    }

    [Fact]
    public void Ladder_row_for_100_percent_is_the_theoretical_limit_without_a_price()
    {
        var row = MarginLadderCalculator.Row(85m, 640m, 100m, MarginLadderCalculator.MaxSafeMarginPct);

        row.IsTheoreticalLimit.Should().BeTrue();
        row.PricePerUnit.Should().Be(0m);
        row.TotalRevenue.Should().Be(0m);
    }
}
