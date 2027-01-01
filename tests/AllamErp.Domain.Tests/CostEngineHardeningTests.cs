using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace AllamErp.Domain.Tests;

/// <summary>
/// جولة تقوية محرك التكلفة: كل اختبار هنا بيقفل عيب اتقاس بالمرجع المستقل
/// (tools/Allam.CostBench/reference/check.py) قبل ما يتصلح — عشان مايرجعش تاني.
/// </summary>
public class CostEngineHardeningTests
{
    private static DtfCostInput Dtf(
        int transfers = 40,
        decimal selling = 1200m,
        decimal defect = 0m,
        decimal waste = 0m,
        bool pressing = false,
        decimal sheets = 4m) => new(
        NetFilmLengthM: 3.2m, FilmAreaUsedM2: 2.4m, PrintedAreaM2: 1.2m, SheetsCount: (int)sheets,
        TotalTransfers: transfers, DefectRatePct: defect, FilmPricePerM: 45m, CmykPricePerMl: 0.65m,
        WhitePricePerMl: 0.8m, PowderPricePerG: 0.35m, CmykMlPerM2: 9m, WhiteMlPerM2: 13m,
        PowderGPerM2: 18m, InkLossPct: 3m, PowderLossPct: 2m, PowderOnFilmArea: false,
        WhiteInkEnabled: true, WhiteCoveragePct: 80m, SpeedM2Hr: 12m, PrinterElectricityPerHour: 6.25m,
        PrinterMaintenancePerHour: 9.375m, PrinterDepreciationPerHour: 168m, OutsourcePerHour: 60m,
        MachineOwned: true, RentPerHour: 12m, OvenCostPerHour: 35m, HandlingMinPerSheet: 5m,
        HandlingMinPerPiece: 0.25m, LaborRatePerHour: 50m, IncludePressing: pressing,
        PressSecondsPerPiece: 15m, PressCostPerHour: 25m, WastePercent: waste,
        SellingPriceTotal: selling);

    private static SublimationCostInput Sub(decimal waste = 5m, bool customerFabric = false) => new(
        FabricMetres: 100m, RollWidthCm: 160m, WastePercent: waste, FabricIsCustomerOwned: customerFabric,
        FabricPricePerMetre: 28m, PaperPricePerSqm: 12m, PaperWidthCm: 160m, InkMlPerSqm: 8m,
        InkPricePerLitre: 1200m, ProtectivePaperPricePerSqm: 2m, ElectricityCostPerMetre: 1.5m,
        LabourCostPerMetre: 3m, CuttingPrepCostPerMetre: 1m, MaintenanceCostPerMetre: 0.5m,
        RentCostPerMetre: 2m, MachineOwned: true, DepreciationCostPerMetre: 4m,
        OutsourceCostPerMetre: 9m, SalePricePerMetre: 40m);

    [Fact]
    public void Dtf_lines_add_up_to_the_total_and_press_electricity_is_charged()
    {
        var result = DtfCosting.Calculate(Dtf(pressing: true));

        result.Lines.Sum(l => l.Amount).Should().Be(result.TotalCost);
        var otherExpenses = result.MaintenanceAndMachineAndRent();
        result.ExpensesCost.Should().Be(result.ElectricityCostTotal() + otherExpenses);
        result.ExpensesCost.Should().BeGreaterThan(0m);
        result.TotalCost.Should().Be(result.MaterialsCost + result.LabourCost + result.ExpensesCost + result.WasteCost);
        (result.FixedCost + result.VariableCost).Should().Be(result.TotalCost);
    }

    [Fact]
    public void Dtf_fixed_cost_is_the_order_setup_only_so_break_even_is_honest()
    {
        var small = DtfCosting.Calculate(Dtf());
        var large = DtfCosting.Calculate(Dtf(transfers: 100000, selling: 1500000m));

        // كل بنود DTF بتتحرك مع الكمية؛ الثابت هو مناولة شيتات الأمر بس.
        small.BreakEvenQty.Should().Be(1);
        large.BreakEvenQty.Should().BeLessThan(100000);
        large.FixedCost.Should().BeLessThan(large.TotalCost / 10m);
    }

    [Fact]
    public void Dtf_rejects_a_negative_selling_price()
    {
        var act = () => DtfCosting.Calculate(Dtf(selling: -100m));
        act.Should().Throw<DomainException>().WithMessage("*سعر البيع*");
    }

    [Fact]
    public void Dtf_zero_revenue_is_a_full_loss_not_a_zero_margin()
    {
        var result = DtfCosting.Calculate(Dtf(selling: 0m));

        result.Profit.Should().BeLessThan(0m);
        result.MarginPct.Should().Be(-100m);
        result.IsLoss.Should().BeTrue();
    }

    [Fact]
    public void Dtf_cost_per_cm2_uses_the_printed_area_that_was_paid_for()
    {
        var result = DtfCosting.Calculate(Dtf(defect: 10m));

        var paidCm2 = result.GrossPrintedAreaM2 * 10000m;
        result.CostPerCm2.Should().Be(Math.Round(result.TotalCost / paidCm2, 6, MidpointRounding.AwayFromZero));
    }

    [Fact]
    public void Sublimation_waste_is_charged_once()
    {
        var withWaste = SublimationCosting.Calculate(Sub(waste: 5m));
        var withoutWaste = SublimationCosting.Calculate(Sub(waste: 0m));

        // ٥٪ هالك = ٥٪ زيادة على الخامات بس، مش على الخامات مرتين.
        withWaste.TotalCost.Should().Be(withoutWaste.TotalCost + withWaste.WasteCost);
        withWaste.MaterialsCost.Should().Be(withoutWaste.MaterialsCost);
        withWaste.Lines.Sum(l => l.Total).Should().Be(withWaste.TotalCost);
    }

    [Fact]
    public void Sublimation_never_adds_the_fabric_twice_when_it_is_ours()
    {
        var ours = SublimationCosting.Calculate(Sub());
        var customers = SublimationCosting.Calculate(Sub(customerFabric: true));

        // القماش بتاعنا: التكلفة أصلاً فيه، فـ«لو كان بتاعنا» = التكلفة نفسها (مش التكلفة + القماش).
        ours.CostIfFabricOwned.Should().Be(ours.TotalCost);
        // والفرق اللي الشاشة بتقوله = تمن القماش المستهلك في الحالتين.
        ours.FabricOwnedDelta.Should().Be(customers.FabricOwnedDelta);
        (customers.CostIfFabricOwned - customers.TotalCost).Should().Be(customers.FabricOwnedDelta);
    }

    [Fact]
    public void Sublimation_zero_revenue_is_a_full_loss()
    {
        var result = SublimationCosting.Calculate(Sub() with { SalePricePerMetre = 0m });
        result.MarginPct.Should().Be(-100m);
    }

    [Fact]
    public void Margin_ladder_does_not_emit_rows_above_the_safe_margin()
    {
        var ladder = MarginLadderCalculator.Build(12.3456m, 1m, null, 0.25m);

        ladder.Rows.Should().OnlyContain(r => r.MarginPct <= ladder.MaxSafeMarginPct || r.IsTheoreticalLimit);
        ladder.Rows.Count(r => r.MarginPct == ladder.MaxSafeMarginPct).Should().Be(1);
        ladder.Rows[^1].IsTheoreticalLimit.Should().BeTrue();
    }

    [Fact]
    public void Operation_mode_total_cost_is_not_the_rounded_unit_cost_times_quantity()
    {
        var input = new OperationModeCostInput(OperationMode.OwnAccount, 100000m, 18m, 95m, 4.255m, 2.5m, 1.25m,
            true, 0.75m, 1.4m, 3m);
        var result = OperationModeCosting.Calculate(input);

        var exactUnit = 95m + 4.255m + (95m + 4.255m) * 3m / 100m + 0.75m + 2.5m + 1.25m;
        result.TotalCost.Should().Be(RoundingPolicy.Money(exactUnit * 100000m));
    }

    [Fact]
    public void Printing_and_sewing_zero_revenue_are_a_full_loss()
    {
        var print = PrintingCostingService.Calculate(new PrintingCostInput(
            QtyRequired: 500, QtyPrinted: 480, DefectQty: 10,
            Colors: new[] { new InkColorInput(1, "أسود", 300m, 60m, 0.004m, 320m) },
            FilmCostPerColor: 35m, EmulsionCostPerScreen: 45m, ColorsCount: 1, ScreensCount: 1,
            PieceWagePerPiece: 2.5m, EnergyPerPiece: 1.25m, SolventPerPiece: 0.4m,
            OtherVariablePerPiece: 0.35m, WasteMaterialsCost: 120m, SalePricePerPiece: 0m));
        print.EstimatedMarginPct.Should().Be(-100m);

        // «لحسابي» بالإيراد صفر: في CMT الإيراد بيجي من أجور المراحل، فالحالة دي مش صفر إيراد.
        var sewing = SewingCosting.Compute(new SewingCostingInput(OperationMode.OwnAccount, 100, 0m, 30m,
            true, 0m, 60m, 120m, 0m, 0m, new[] { new SewingStageInput("خياطة", 100, 12m, 6m, 3m) }));
        sewing.MarginPct.Should().Be(-100m);
    }

    [Fact]
    public void Silk_screen_calculator_works_without_a_selling_price()
    {
        var cost = SilkScreenCosting.Calculate(new SilkScreenCostingParams(
            Quantity: 300, ColorsCount: 3, ScreensCount: 3, InkCostPerKg: 320m, InkGramsPerPrint: 1.2m,
            FilmCostPerColor: 35m, EmulsionCostPerScreen: 45m, LaborCostPerPiece: 2.5m,
            ElectricityCostPerPiece: 1.25m, CleaningSolventsCostTotal: 180m, SellingPricePerPiece: null));

        cost.HasSellingPrice.Should().BeFalse();
        cost.TotalUnitCost.Should().BeGreaterThan(0m);
        cost.TotalJobCost.Should().BeGreaterThan(0m);
        cost.TotalRevenue.Should().Be(0m);
        cost.NetProfit.Should().Be(0m);
        // مفيش سعر بيع = مش متسعّر، مش «هامش ٠٪». الهامش بيبقى null والشاشة بتعرض «—».
        cost.ProfitMarginPercent.Should().BeNull();
        cost.IsLoss.Should().BeFalse();
        // الأسعار المقترحة بتتحسب من التكلفة — دي فايدة الحاسبة من غير سعر.
        cost.RecommendedPrice30.Should().BeGreaterThan(cost.TotalUnitCost);
        SilkScreenCosting.MissingInputs(new SilkScreenCostingParams(
            Quantity: 300, ColorsCount: 3, ScreensCount: 3, InkCostPerKg: 320m, InkGramsPerPrint: 1.2m,
            FilmCostPerColor: 35m, EmulsionCostPerScreen: 45m, LaborCostPerPiece: 2.5m,
            ElectricityCostPerPiece: 1.25m, CleaningSolventsCostTotal: 180m, SellingPricePerPiece: null))
            .Should().BeEmpty();
    }

    [Fact]
    public void Dtf_and_silk_keep_four_decimals_inside_the_calculation()
    {
        // ورقة التكلفة والقيد لازم يطلعوا نفس الرقم: التقريب ٢ خانة للعرض بس.
        var dtf = DtfCosting.Calculate(Dtf());
        dtf.Lines.Sum(l => l.Amount).Should().Be(dtf.TotalCost);
        var fractional = dtf.Lines.Where(l => l.Amount != Math.Round(l.Amount, 2, MidpointRounding.AwayFromZero)).ToList();
        fractional.Should().NotBeEmpty("فيه بنود بتطلع كسور في الخانة الثالثة والرابعة");

        var silk = SilkScreenCosting.Calculate(new SilkScreenCostingParams(
            Quantity: 137, ColorsCount: 3, ScreensCount: 3, InkCostPerKg: 320m, InkGramsPerPrint: 0.333m,
            FilmCostPerColor: 35m, EmulsionCostPerScreen: 45m, LaborCostPerPiece: 2.3456m,
            ElectricityCostPerPiece: 0.9876m, CleaningSolventsCostTotal: 133.33m, SellingPricePerPiece: 17.777m));
        silk.TotalUnitCost.Should().Be(Math.Round(silk.TotalUnitCost, 4, MidpointRounding.AwayFromZero));
        (silk.TotalUnitCost * 10000m % 1m).Should().Be(0m);
    }}

internal static class DtfResultExtensions
{
    public static decimal ElectricityCostTotal(this DtfCostResult result) =>
        result.Lines.Where(l => l.Category == DtfCostCategory.Electricity).Sum(l => l.Amount);

    public static decimal MaintenanceAndMachineAndRent(this DtfCostResult result) =>
        result.Lines.Where(l => l.Category is DtfCostCategory.Maintenance or DtfCostCategory.Machine
            or DtfCostCategory.Rent).Sum(l => l.Amount);
}