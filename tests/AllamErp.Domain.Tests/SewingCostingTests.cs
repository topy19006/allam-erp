using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace AllamErp.Domain.Tests;

/// <summary>
/// محرك حساب أمر الخياطة: القماش في CMT مستبعد، والإيراد مصنعية المراحل، والهالك من نسبة المستخدم،
/// والهامش على سعر البيع. مفيش رقم ثابت في المحرك — الاختبارات بتثبت إن الحساب ماشي على المدخلات.
/// </summary>
public class SewingCostingTests
{
    private static IReadOnlyList<SewingStageInput> ThreeStages(int qty) => new List<SewingStageInput>
    {
        new("قص", qty, 5m, 3.5m, 1.2m),
        new("خياطة", qty, 12m, 8m, 6.5m),
        new("تشطيب", qty, 7m, 5m, 3m)
    };

    private static SewingCostingInput Cmt(int qty = 100, decimal wastePercent = 0m) =>
        new(OperationMode.CmtForOthers, qty, 0m, 20m, MachineOwned: true, wastePercent,
            MachineRatePerHour: 45m, MachineMinutes: 60m, FabricCost: 1000m, OtherCost: 0m, ThreeStages(qty));

    [Fact]
    public void Cmt_keeps_the_customer_fabric_out_of_the_cost()
    {
        var result = SewingCosting.Compute(Cmt());

        result.FabricInCost.Should().BeFalse();
        result.Fabric.Should().Be(0m);
        result.Lines.Should().ContainSingle(l => l.Category == SewingCostCategories.Fabric && l.Amount == 0m);
    }

    [Fact]
    public void Own_account_puts_the_fabric_in_the_cost()
    {
        var input = Cmt() with { Mode = OperationMode.OwnAccount, SalePricePerPiece = 60m };
        var result = SewingCosting.Compute(input);

        result.FabricInCost.Should().BeTrue();
        result.Fabric.Should().Be(1000m);
        result.Revenue.Should().Be(6000m); // سعر البيع × الكمية، مش مصنعية المراحل
    }

    [Fact]
    public void Cmt_revenue_is_the_sum_of_stage_fees()
    {
        var result = SewingCosting.Compute(Cmt(qty: 100));

        // (5 + 12 + 7) × 100
        result.Revenue.Should().Be(2400m);
        result.UnitRevenue.Should().Be(24m);
    }

    [Fact]
    public void Labour_is_the_sum_of_stage_wages()
    {
        var result = SewingCosting.Compute(Cmt(qty: 100));

        // (3.5 + 8 + 5) × 100
        result.Labour.Should().Be(1650m);
        result.StageCosts.Should().HaveCount(3);
        result.StageCosts[1].Wage.Should().Be(800m);
    }

    [Fact]
    public void Waste_is_zero_until_the_user_writes_a_percent()
    {
        SewingCosting.Compute(Cmt(wastePercent: 0m)).Waste.Should().Be(0m);

        var withWaste = SewingCosting.Compute(Cmt(wastePercent: 10m));
        // 10٪ × (قماش 0 + أجور 1650 + مكن 45)
        withWaste.Waste.Should().Be(169.5m);
    }

    [Fact]
    public void Machine_cost_uses_the_hour_rate_the_user_entered()
    {
        var result = SewingCosting.Compute(Cmt());

        // 60 دقيقة × 45 للساعة
        result.Machine.Should().Be(45m);
    }

    [Fact]
    public void Profit_and_margin_are_computed_on_the_selling_price()
    {
        var result = SewingCosting.Compute(Cmt(qty: 100));

        result.TotalCost.Should().Be(1695m); // 1650 أجور + 45 مكن
        result.Profit.Should().Be(705m);
        result.MarginPct.Should().Be(29.38m); // 705 ÷ 2400
        result.UnitCost.Should().Be(16.95m);
    }

    [Fact]
    public void Suggested_price_gives_the_requested_margin_on_the_selling_price()
    {
        // تكلفة القطعة 16.95 وهامش 20٪ → السعر = 16.95 ÷ 0.8
        SewingCosting.SuggestedPricePerPiece(16.95m, 20m).Should().Be(21.1875m);
        SewingCosting.SuggestedPricePerPiece(16.95m, 0m).Should().Be(16.95m);
        SewingCosting.SuggestedPricePerPiece(16.95m, 100m).Should().Be(0m);
    }

    [Fact]
    public void Money_is_rounded_once_per_line()
    {
        var stages = new List<SewingStageInput> { new("خياطة", 333, 0m, 1.3333m, 0.7777m) };
        var result = SewingCosting.Compute(new SewingCostingInput(OperationMode.CmtForOthers, 333, 0m, 0m,
            MachineOwned: true, WastePercent: 0m, MachineRatePerHour: 0m, MachineMinutes: 0m,
            FabricCost: 0m, OtherCost: 0m, stages));

        result.Labour.Should().Be(443.9889m);   // 333 × 1.3333
        result.StageCosts[0].Minutes.Should().Be(258.974m); // 333 × 0.7777 بمقياس الكمية
        // دقايق المكن = اللي كتبها المستخدم (صفر هنا) — مش دقايق المراحل.
        result.TotalMinutes.Should().Be(0m);
        result.TotalCost.Should().Be(443.9889m);
    }

    [Fact]
    public void A_negative_or_zero_quantity_never_divides_by_zero()
    {
        var result = SewingCosting.Compute(Cmt(qty: 0));

        result.UnitCost.Should().Be(0m);
        result.UnitRevenue.Should().Be(0m);
        // أمر ليه تكلفة (مكن ومصاريف) ومفيش قطع ولا إيراد = خسارة كاملة، مش هامش صفر.
        result.MarginPct.Should().Be(-100m);
    }

    [Fact]
    public void Stage_quantity_defaults_to_the_order_quantity()
    {
        var stages = new List<SewingStageInput> { new("خياطة", 0, 10m, 4m, 1m) };
        var result = SewingCosting.Compute(new SewingCostingInput(OperationMode.CmtForOthers, 50, 0m, 0m,
            MachineOwned: true, WastePercent: 0m, MachineRatePerHour: 0m, MachineMinutes: 0m,
            FabricCost: 0m, OtherCost: 0m, stages));

        result.StageCosts[0].Qty.Should().Be(50);
        result.Revenue.Should().Be(500m);
        result.Labour.Should().Be(200m);
    }

    [Fact]
    public void The_ladder_gives_the_price_for_every_margin_from_10_to_100()
    {
        var ladder = SewingCosting.Ladder(unitCost: 18m, qty: 100);

        ladder.Should().HaveCount(10);
        ladder[0].MarginPct.Should().Be(10);
        ladder[0].PricePerPiece.Should().Be(20m);           // 18 ÷ 0.9
        ladder[0].OrderRevenue.Should().Be(2000m);
        ladder[0].OrderProfit.Should().Be(200m);            // 2000 − 1800
        ladder[4].MarginPct.Should().Be(50);
        ladder[4].PricePerPiece.Should().Be(36m);           // 18 ÷ 0.5
        ladder[8].MarginPct.Should().Be(90);
        ladder[8].PricePerPiece.Should().Be(180m);          // 18 ÷ 0.1
    }

    [Fact]
    public void The_ladder_margin_is_on_the_selling_price_not_a_markup()
    {
        var ladder = SewingCosting.Ladder(unitCost: 100m, qty: 10);

        // ١٠٪ هامش على السعر = ١١١.١١ (مش ١١٠ markup)
        ladder[0].PricePerPiece.Should().Be(111.1111m);
        ladder[0].OrderRevenue.Should().Be(1111.111m);
        ladder[0].OrderProfit.Should().Be(111.111m);
    }

    [Fact]
    public void One_hundred_percent_is_a_theoretical_limit_without_a_division_by_zero()
    {
        var ladder = SewingCosting.Ladder(unitCost: 25m, qty: 50);
        var top = ladder[^1];

        // صف ١٠٠٪ ظاهر في السلّم ومعلّم «حد نظري» — من غير قسمة على صفر.
        top.MarginPct.Should().Be(100);
        top.IsTheoretical.Should().BeTrue();
        top.PricePerPiece.Should().Be(0m, "مفيش سعر عند الحد النظري — الشاشة بتعرض «—»");
    }
}
