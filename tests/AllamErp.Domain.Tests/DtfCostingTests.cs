using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using FluentAssertions;
using Xunit;

namespace AllamErp.Domain.Tests;

/// <summary>
/// محرك تكلفة DTF: نفس معادلات المشروع القديم (الطول الإجمالي ÷ نسبة العيوب، الحبر على المساحة
/// المطبوعة مع الفقد، والبودر على أساس مسجل)، مع بند منفصل لكل مكوّن والهامش من سعر البيع.
/// كل الأرقام في الاختبار مدخلة — مفيش ثابت مخفي في المحرك.
/// </summary>
public class DtfCostingTests
{
    private static DtfCostInput Input(decimal waste = 0m, decimal defect = 0m, bool pressing = false,
        bool machineOwned = true, decimal selling = 100m) => new(
        NetFilmLengthM: 1m, FilmAreaUsedM2: 0.6m, PrintedAreaM2: 0.3m, SheetsCount: 1, TotalTransfers: 10,
        DefectRatePct: defect, FilmPricePerM: 45m, CmykPricePerMl: 0.65m, WhitePricePerMl: 0.8m,
        PowderPricePerG: 0.35m, CmykMlPerM2: 9m, WhiteMlPerM2: 13m, PowderGPerM2: 18m,
        InkLossPct: 0m, PowderLossPct: 0m, PowderOnFilmArea: false, WhiteInkEnabled: true,
        WhiteCoveragePct: 80m, SpeedM2Hr: 12m, PrinterElectricityPerHour: 6.25m,
        PrinterMaintenancePerHour: 9.375m, PrinterDepreciationPerHour: 168m, OutsourcePerHour: 60m,
        MachineOwned: machineOwned, RentPerHour: 0m, OvenCostPerHour: 35m, HandlingMinPerSheet: 5m,
        HandlingMinPerPiece: 0.25m, LaborRatePerHour: 50m, IncludePressing: pressing,
        PressSecondsPerPiece: 15m, PressCostPerHour: 25m, WastePercent: waste, SellingPriceTotal: selling);

    [Fact]
    public void Every_component_gets_its_own_line()
    {
        var result = DtfCosting.Calculate(Input());

        result.Lines.Should().Contain(l => l.Category == DtfCostCategory.Film && l.Amount == 45m);
        result.Lines.Should().Contain(l => l.Category == DtfCostCategory.InkCmyk && l.Amount == 1.755m);
        result.Lines.Should().Contain(l => l.Category == DtfCostCategory.InkWhite && l.Amount == 2.496m);
        result.Lines.Should().Contain(l => l.Category == DtfCostCategory.Powder && l.Amount == 1.89m);
        result.Lines.Should().Contain(l => l.Category == DtfCostCategory.Labour && l.Amount == 6.25m);
        result.Lines.Should().Contain(l => l.Category == DtfCostCategory.Maintenance && l.Amount == 0.4688m);
        result.Lines.Should().Contain(l => l.Category == DtfCostCategory.Machine && l.Amount == 8.40m);
        result.Lines.Should().Contain(l => l.Category == DtfCostCategory.Rent && l.Amount == 0m);
    }

    [Fact]
    public void Totals_add_up_and_margin_comes_from_the_selling_price()
    {
        var result = DtfCosting.Calculate(Input());

        result.MaterialsCost.Should().Be(45m + 1.755m + 2.496m + 1.89m);
        result.TotalCost.Should().Be(result.MaterialsCost + result.LabourCost + result.ExpensesCost + result.WasteCost);
        result.Revenue.Should().Be(100m);
        result.Profit.Should().Be(100m - result.TotalCost);
        result.MarginPct.Should().BeApproximately((100m - result.TotalCost) / 100m * 100m, 0.01m);
        result.IsLoss.Should().BeFalse();
    }

    [Fact]
    public void Defects_and_waste_raise_the_cost()
    {
        var clean = DtfCosting.Calculate(Input());
        var withDefects = DtfCosting.Calculate(Input(defect: 10m));
        var withWaste = DtfCosting.Calculate(Input(waste: 10m));

        withDefects.TotalCost.Should().BeGreaterThan(clean.TotalCost);
        withWaste.TotalCost.Should().BeGreaterThan(clean.TotalCost);
        withWaste.WasteCost.Should().Be(5.1141m);
    }

    /// <summary>
    /// نسبة العيوب صفر = مفيش أي نسبة داخلة التكلفة، والرقم اللي العيوب بتزوّده بيتحسب صفر.
    /// ده الافتراضي اللي البرنامج بيفتح بيه: مفيش نسبة توصل للتكلفة غير اللي المستخدم بيكتبها.
    /// </summary>
    [Fact]
    public void Zero_defect_rate_adds_nothing_and_reports_zero()
    {
        var result = DtfCosting.Calculate(Input());

        result.DefectRatePct.Should().Be(0m);
        result.DefectExtraCost.Should().Be(0m);
        result.MaterialsCost.Should().Be(45m + 1.755m + 2.496m + 1.89m);
    }

    /// <summary>
    /// نسبة العيوب لو المستخدم كتبها بتظهر برقمها: المبلغ اللي بتزوّده فوق الخامات الصافية
    /// لازم يساوي الفرق بين تكلفة الخامات بنسبة وتكلفة الخامات من غيرها — مش رقم مخفي.
    /// </summary>
    [Fact]
    public void Defect_rate_reports_the_money_it_adds_on_top_of_the_clean_materials()
    {
        var clean = DtfCosting.Calculate(Input());
        var withDefects = DtfCosting.Calculate(Input(defect: 10m));

        withDefects.DefectRatePct.Should().Be(10m);
        withDefects.DefectExtraCost.Should().BeGreaterThan(0m);
        withDefects.DefectExtraCost.Should().Be(withDefects.MaterialsCost - clean.MaterialsCost);
        clean.DefectExtraCost.Should().Be(0m);
    }

    [Fact]
    public void Outsourced_machine_replaces_depreciation_with_the_outsource_rate()    {
        var owned = DtfCosting.Calculate(Input(machineOwned: true));
        var outsourced = DtfCosting.Calculate(Input(machineOwned: false));

        owned.Lines.Single(l => l.Category == DtfCostCategory.Machine).Amount.Should().Be(8.40m);
        var outsourcedLine = outsourced.Lines.Single(l => l.Category == DtfCostCategory.Machine);
        outsourcedLine.Amount.Should().Be(3.00m);
        outsourcedLine.Label.Should().Contain("تطبيع");
    }

    [Fact]
    public void Pressing_adds_press_time_and_labour()
    {
        var without = DtfCosting.Calculate(Input(pressing: false));
        var with = DtfCosting.Calculate(Input(pressing: true));

        with.LabourCost.Should().BeGreaterThan(without.LabourCost);
        with.PressMinutes.Should().BeGreaterThan(0m);
        with.Lines.Should().Contain(l => l.Label.Contains("المكبس"));
    }

    [Fact]
    public void A_price_below_cost_is_a_loss()
    {
        var result = DtfCosting.Calculate(Input(selling: 10m));

        result.IsLoss.Should().BeTrue();
        result.Profit.Should().BeNegative();
        result.MarginPct.Should().BeNegative();
    }

    [Fact]
    public void Missing_inputs_are_refused_instead_of_guessed()
    {
        Assert.Throws<DomainException>(() => DtfCosting.Calculate(Input() with { SpeedM2Hr = 0m }));
        Assert.Throws<DomainException>(() => DtfCosting.Calculate(Input() with { TotalTransfers = 0 }));
        Assert.Throws<DomainException>(() => DtfCosting.Calculate(Input() with { DefectRatePct = 100m }));
    }
}

/// <summary>تعشيش فيلم DTF: الرفوف والهوامش والفراغات، وإحصائيات الشيت.</summary>
public class DtfNestingTests
{
    private static DtfNestDesign Design(string name, decimal w, decimal h, int qty, bool rotate = true) =>
        new(name, "ORDER", name, w, h, qty, rotate);

    [Fact]
    public void Fits_four_pieces_in_one_shelf_and_counts_the_margins()
    {
        var result = DtfNesting.Pack(new[] { Design("شعار", 10m, 10m, 4) },
            60m, 1m, 1.5m, 0.5m, 5m);

        result.Sheets.Should().HaveCount(1);
        var sheet = result.Sheets[0];
        sheet.UsableWidthCm.Should().Be(58m);
        sheet.FilmLengthCm.Should().Be(13m);
        result.TotalFilmLengthM.Should().Be(0.13m);
        result.TotalPrintedDesignAreaM2.Should().Be(0.04m);
        result.OverallEfficiencyPct.Should().BeApproximately(51.28m, 0.02m);
        sheet.Placements.Select(p => p.XCm).Should().Equal(1m, 11.5m, 22m, 32.5m);
    }

    [Fact]
    public void Wide_piece_is_rotated_when_allowed_and_refused_when_not()
    {
        var rotated = DtfNesting.Pack(new[] { Design("عريض", 70m, 20m, 1) }, 60m, 1m, 1.5m, 0.5m, 5m);
        rotated.Sheets[0].Placements[0].Rotated.Should().BeTrue();
        rotated.Sheets[0].Placements[0].PlacedWidthCm.Should().Be(20m);

        Assert.Throws<DomainException>(() => DtfNesting.Pack(
            new[] { Design("عريض", 70m, 20m, 1, rotate: false) }, 60m, 1m, 1.5m, 0.5m, 5m));
    }

    [Fact]
    public void Long_job_spills_into_a_second_sheet()
    {
        var result = DtfNesting.Pack(new[] { Design("طويل", 10m, 40m, 12, rotate: false) }, 60m, 1m, 1.5m, 0.5m, 1m);

        result.Sheets.Count.Should().BeGreaterThan(1);
        result.TotalFilmLengthM.Should().BeApproximately(result.Sheets.Sum(s => s.FilmLengthM), 0.001m);
    }

    [Fact]
    public void Two_orders_share_the_sheet_by_design_area()
    {
        var result = DtfNesting.Pack(new[]
        {
            new DtfNestDesign("A", "ORDER-A", "أ", 10m, 10m, 3, true),
            new DtfNestDesign("B", "ORDER-B", "ب", 10m, 10m, 1, true)
        }, 60m, 1m, 1.5m, 0.5m, 5m);

        var shareA = result.OrderShares.Single(s => s.OrderRef == "ORDER-A");
        var shareB = result.OrderShares.Single(s => s.OrderRef == "ORDER-B");
        shareA.ShareFraction.Should().BeApproximately(0.75m, 0.0001m);
        shareB.ShareFraction.Should().BeApproximately(0.25m, 0.0001m);
    }
}
