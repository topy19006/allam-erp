using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using FluentAssertions;
using Xunit;

namespace AllamErp.Domain.Tests;

/// <summary>
/// أرقام محرك تكلفة السلك سكرين — نفس أمثلة النظام القديم: الكمية الإجمالية، الحبر،
/// إطفاء الشبلونة، نقطة التعادل، وسياسة التقريب.
/// </summary>
public class SilkScreenCostEngineTests
{
    private static SilkColorInput Color(decimal area = 200m, decimal coverage = 50m, decimal deposit = 0.02m,
        decimal pricePerKg = 200m, bool underbase = false, bool special = false,
        SilkScreenMode mode = SilkScreenMode.New, decimal prep = 120m) =>
        new("أحمر", underbase, area, coverage, deposit, pricePerKg, 0m, special, 110, mode, prep);

    private static SilkScreenEngineInput Input(params SilkColorInput[] colors) => new(
        GoodQty: 1000,
        DefectRatePct: 5m,
        InkLossPct: 10m,
        FixedInkPerScreenG: 50m,
        ReclaimCostPerScreen: 15m,
        SetupMinutesPerScreen: 20m,
        PiecesPerHour: 120m,
        MachineCostPerHour: 60m,
        CrewSize: 2,
        LaborRatePerHour: 60m,
        FinishingMinutesPerPiece: 0.5m,
        BlanksSource: SilkBlanksSource.Customer,
        BlankUnitCost: 0m,
        CustomerBlankTolerancePct: 2m,
        OverheadMethod: SilkOverheadMethod.PerPiece,
        OverheadRate: 0.5m,
        IsRush: false,
        RushSurchargePct: 0m,
        SpecialInkSurchargePct: 0m,
        AmortizationMode: SilkAmortizationMode.PerJob,
        PlannedReuses: 1,
        RoundingMode: SilkRoundingMode.JobTotalFirst,
        SellingPricePerPiece: 12m,
        Colors: colors.Length == 0 ? new[] { Color() } : colors,
        Breakpoints: Array.Empty<int>());

    [Fact]
    public void Gross_qty_rounds_up_from_the_good_qty_and_the_defect_rate()
    {
        var result = SilkScreenCostEngine.Calculate(Input());

        // 1000 ÷ 0.95 = 1052.6 → 1053
        result.GrossQty.Should().Be(1053);
        result.SpoiledQty.Should().Be(53);
    }

    [Fact]
    public void Ink_grams_follow_area_coverage_deposit_and_loss()
    {
        var result = SilkScreenCostEngine.Calculate(Input());

        // 1053 × 200 × 0.5 × 0.02 × 1.1 = 2316.6 + 50 ثابت = 2366.6
        result.TotalInkGrams.Should().Be(2366.6m);

        // 2366.6 جم = 2.3666 كجم × 200 = 473.32
        var ink = result.Lines.Single(l => l.Category == "ink");
        ink.Amount.Should().Be(473.32m);
    }

    [Fact]
    public void New_screens_are_charged_once_per_job_and_reused_screens_charge_reclaim_only()
    {
        var fresh = SilkScreenCostEngine.Calculate(Input(Color(mode: SilkScreenMode.New, prep: 120m)));
        var reused = SilkScreenCostEngine.Calculate(Input(Color(mode: SilkScreenMode.Reuse, prep: 120m)));

        // جديد: 120 تجهيز + 15 استرجاع = 135 · معاد: 15 فقط
        fresh.Lines.Single(l => l.Category == "screens").Amount.Should().Be(135m);
        reused.Lines.Single(l => l.Category == "screens").Amount.Should().Be(15m);
    }

    [Fact]
    public void Planned_reuse_amortizes_the_screen_prep_over_the_reuses()
    {
        var input = Input(Color(mode: SilkScreenMode.New, prep: 120m)) with
        {
            AmortizationMode = SilkAmortizationMode.PlannedReuse,
            PlannedReuses = 4
        };

        // 120 ÷ 4 = 30 + 15 استرجاع = 45
        SilkScreenCostEngine.Calculate(input).Lines.Single(l => l.Category == "screens").Amount.Should().Be(45m);
    }

    [Fact]
    public void Setup_and_printing_use_minutes_crew_and_the_hourly_rate()
    {
        var result = SilkScreenCostEngine.Calculate(Input());

        // تجهيز: 20 دقيقة × 2 عمال × 1 ج.م/دقيقة = 40
        result.Lines.Single(l => l.Category == "setup").Amount.Should().Be(40m);

        // طباعة: 1053 ÷ 120 = 8.775 ساعة = 526.5 دقيقة → عمالة 526.5 × 2 × 1 = 1053
        result.Lines.Single(l => l.Category == "printing_labor").Amount.Should().Be(1053m);

        // ماكينة: 526.5 × 1 ج.م/دقيقة = 526.5
        result.Lines.Single(l => l.Category == "machine").Amount.Should().Be(526.5m);
    }

    [Fact]
    public void Customer_blanks_cost_nothing_but_claim_the_spoilage_over_the_tolerance()
    {
        var result = SilkScreenCostEngine.Calculate(Input());

        result.Lines.Single(l => l.Category == "blanks").Amount.Should().Be(0m);
        // سماحية 2% من 1000 = 20 قطعة · الهالك 53 → المطالبة 33
        result.CustomerBlankClaimQty.Should().Be(33);
    }

    [Fact]
    public void Own_blanks_are_charged_on_the_gross_qty()
    {
        var input = Input() with { BlanksSource = SilkBlanksSource.Own, BlankUnitCost = 45m };

        // 1053 × 45 = 47,385
        SilkScreenCostEngine.Calculate(input).Lines.Single(l => l.Category == "blanks").Amount
            .Should().Be(47385m);
    }

    [Fact]
    public void Overhead_is_per_piece_or_a_percentage_of_labor()
    {
        var perPiece = SilkScreenCostEngine.Calculate(Input() with { OverheadMethod = SilkOverheadMethod.PerPiece, OverheadRate = 0.5m });
        perPiece.Lines.Single(l => l.Category == "overhead").Amount.Should().Be(500m);

        var labor = SilkScreenCostEngine.Calculate(Input() with
        {
            OverheadMethod = SilkOverheadMethod.PercentOfLabor,
            OverheadRate = 10m
        });
        // إجمالي العمالة = 40 (تجهيز) + 1053 (طباعة) + 500 (تشطيب 0.5 دقيقة × 1000 × 1) = 1593 → 10% = 159.3
        labor.Lines.Single(l => l.Category == "overhead").Amount.Should().Be(159.3m);
    }

    [Fact]
    public void Break_even_uses_fixed_cost_over_the_contribution_per_piece()
    {
        var result = SilkScreenCostEngine.Calculate(Input() with { SellingPricePerPiece = 12m });

        result.BreakEvenPiecesAtPrice.Should().NotBeNull();
        result.BreakEvenPiecesAtPrice!.Value.Should().BeGreaterThan(0);
        // نقطة التعادل لازم تكون أقل من الكمية الحالية لو الأمر مربح
        if (result.Profit > 0) result.BreakEvenPiecesAtPrice.Value.Should().BeLessThan(result.GoodQty);
    }

    [Fact]
    public void Per_piece_rounding_policy_keeps_every_line_a_multiple_of_the_quantity()
    {
        var result = SilkScreenCostEngine.Calculate(Input() with { RoundingMode = SilkRoundingMode.PerPieceFirst });

        // كل بند = تكلفة القطعة مقرّبة لقرشين × الكمية: القسمة على الكمية لازم تطلع قرشين بالظبط
        foreach (var line in result.Lines)
        {
            Math.Round(line.Amount / result.GoodQty, 2).Should().Be(line.Amount / result.GoodQty);
        }
    }

    [Fact]
    public void Cost_curve_has_one_point_per_breakpoint_and_falls_with_quantity()
    {
        var input = Input() with { Breakpoints = new[] { 500, 1000, 2000 } };

        var result = SilkScreenCostEngine.Calculate(input);

        result.CostCurve.Should().HaveCount(3);
        result.CostCurve.Select(p => p.Qty).Should().ContainInOrder(500, 1000, 2000);
        result.CostCurve.Last().CostPerGoodPiece.Should().BeLessThan(result.CostCurve.First().CostPerGoodPiece);
    }

    [Fact]
    public void Rush_and_special_ink_add_a_surcharge_line()
    {
        var plain = SilkScreenCostEngine.Calculate(Input());
        var rushed = SilkScreenCostEngine.Calculate(Input(Color(special: true)) with
        {
            IsRush = true,
            RushSurchargePct = 15m,
            SpecialInkSurchargePct = 10m
        });

        plain.Lines.Should().NotContain(l => l.Category == "surcharges");
        rushed.Lines.Should().Contain(l => l.Category == "surcharges");
        rushed.TotalCost.Should().BeGreaterThan(plain.TotalCost);
    }

    [Fact]
    public void Missing_or_impossible_inputs_are_rejected_in_arabic()
    {
        var zeroQty = () => SilkScreenCostEngine.Calculate(Input() with { GoodQty = 0 });
        zeroQty.Should().Throw<DomainException>().WithMessage("*الكمية المطلوبة*");

        var noColors = () => SilkScreenCostEngine.Calculate(Input() with { Colors = Array.Empty<SilkColorInput>() });
        noColors.Should().Throw<DomainException>().WithMessage("*لون واحد على الأقل*");

        var badArea = () => SilkScreenCostEngine.Calculate(Input(Color(area: 0m)));
        badArea.Should().Throw<DomainException>().WithMessage("*المساحة*");
    }
}
