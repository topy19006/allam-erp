using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using FluentAssertions;
using Xunit;

namespace AllamErp.Domain.Tests;

/// <summary>
/// حاسبة السلك سكرين: مفيش سعر مخترع في الكود — كل مدخل لازم ييجي من المستخدم،
/// والناقص بيفشل برسالة عربية واضحة.
/// </summary>
public class SilkScreenCostingTests
{
    /// <summary>مدخلات كاملة يكتبها المستخدم — نفس مثال الشاشة القديمة لكن بأرقام صريحة.</summary>
    private static SilkScreenCostingParams Full(decimal sellingPrice = 22m) => new(
        Quantity: 500,
        ColorsCount: 2,
        ScreensCount: 2,
        InkCostPerKg: 350m,
        InkGramsPerPrint: 8m,
        FilmCostPerColor: 50m,
        EmulsionCostPerScreen: 70m,
        LaborCostPerPiece: 3.5m,
        ElectricityCostPerPiece: 0.5m,
        CleaningSolventsCostTotal: 150m,
        SellingPricePerPiece: sellingPrice);

    [Fact]
    public void Full_inputs_compute_the_old_example()
    {
        var r = SilkScreenCosting.Calculate(Full());

        r.InkCostPerPiece.Should().Be(5.60m);         // 8÷1000 × 350 × 2
        r.ScreensPrepCostPerPiece.Should().Be(0.48m); // (50×2 + 70×2) ÷ 500
        r.LaborCostPerPiece.Should().Be(3.50m);
        r.OverheadCostPerPiece.Should().Be(0.80m);    // 0.5 + 150÷500
        r.TotalUnitCost.Should().Be(10.38m);
        r.TotalJobCost.Should().Be(5190.00m);
        r.TotalRevenue.Should().Be(11000.00m);
        r.NetProfit.Should().Be(5810.00m);
    }

    [Fact]
    public void No_inputs_at_all_fails_with_an_arabic_message()
    {
        var act = () => SilkScreenCosting.Calculate(new SilkScreenCostingParams());

        act.Should().Throw<DomainException>()
            .WithMessage("*مدخلات ناقصة*");
    }

    [Fact]
    public void Missing_inputs_are_listed_in_arabic()
    {
        var missing = SilkScreenCosting.MissingInputs(new SilkScreenCostingParams(Quantity: 500, ColorsCount: 1, ScreensCount: 1));

        missing.Should().Contain("سعر كيلو الحبر");
        missing.Should().Contain("جرامات الحبر للقطعة");
        missing.Should().Contain("سعر الفيلم للون");
        // سعر البيع بقى اختياري: الحاسبة بتطلع التكلفة والأسعار المقترحة من غيره.
        missing.Should().NotContain("سعر البيع أو الأجرة للقطعة");
        missing.Should().NotContain("الكمية");
    }

    [Fact]
    public void Without_a_selling_price_it_still_costs_and_suggests_prices()
    {
        var cost = SilkScreenCosting.Calculate(Full() with { SellingPricePerPiece = null });

        cost.HasSellingPrice.Should().BeFalse();
        cost.TotalUnitCost.Should().BeGreaterThan(0m);
        cost.TotalRevenue.Should().Be(0m);
        cost.NetProfit.Should().Be(0m);
        // مفيش سعر بيع = مش متسعّر، مش «هامش ٠٪». الهامش بيبقى null والشاشة بتعرض «—».
        cost.ProfitMarginPercent.Should().BeNull();
        cost.IsLoss.Should().BeFalse();
        cost.RecommendedPrice20.Should().BeGreaterThan(cost.TotalUnitCost);
    }

    [Fact]
    public void Price_below_cost_is_a_loss_and_low_margin_is_flagged()
    {
        SilkScreenCosting.Calculate(Full(8m)).IsLoss.Should().BeTrue();
        var low = SilkScreenCosting.Calculate(Full(12m));
        low.IsLowMargin.Should().BeTrue();
        low.NetProfit.Should().BeGreaterThan(0m);
    }

    [Fact]
    public void Prep_cost_per_piece_drops_with_larger_orders()
    {
        var small = SilkScreenCosting.Calculate(Full() with { Quantity = 100 });
        var large = SilkScreenCosting.Calculate(Full() with { Quantity = 1000 });

        small.ScreensPrepCostPerPiece.Should().Be(2.40m);
        large.ScreensPrepCostPerPiece.Should().Be(0.24m);
    }
}
