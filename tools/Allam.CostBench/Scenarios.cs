using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;

namespace Allam.CostBench;

/// <summary>
/// سيناريوهات محرك DTF: أمر واقعي (٤٠ قطعة · ٣٫٢ متر فيلم)، ونفس الأمر بعيوب وهالك،
/// وتطبيع عند الغير، وكبس، وسعر صفر، وخسارة، وأرقام كسرية، وأرقام كبيرة، وأصغر أمر ممكن.
/// كل سيناريو بيطبع مدخلاته مع نتيجته عشان المرجع المستقل (reference/check.py) يحسبها تاني.
/// </summary>
public static class DtfScenarios
{
    private static DtfCostInput Input(
        decimal netFilm = 3.2m,
        decimal filmArea = 2.4m,
        decimal printedArea = 1.2m,
        int sheets = 4,
        int transfers = 40,
        decimal defect = 0m,
        decimal waste = 0m,
        bool owned = true,
        bool pressing = false,
        decimal selling = 1200m,
        bool white = true,
        bool blanksOurs = false,
        decimal blankUnit = 0m) => new(
        NetFilmLengthM: netFilm,
        FilmAreaUsedM2: filmArea,
        PrintedAreaM2: printedArea,
        SheetsCount: sheets,
        TotalTransfers: transfers,
        DefectRatePct: defect,
        FilmPricePerM: 45m,
        CmykPricePerMl: 0.65m,
        WhitePricePerMl: 0.8m,
        PowderPricePerG: 0.35m,
        CmykMlPerM2: 9m,
        WhiteMlPerM2: 13m,
        PowderGPerM2: 18m,
        InkLossPct: 3m,
        PowderLossPct: 2m,
        PowderOnFilmArea: false,
        WhiteInkEnabled: white,
        WhiteCoveragePct: 80m,
        SpeedM2Hr: 12m,
        PrinterElectricityPerHour: 6.25m,
        PrinterMaintenancePerHour: 9.375m,
        PrinterDepreciationPerHour: 168m,
        OutsourcePerHour: 60m,
        MachineOwned: owned,
        RentPerHour: 12m,
        OvenCostPerHour: 35m,
        HandlingMinPerSheet: 5m,
        HandlingMinPerPiece: 0.25m,
        LaborRatePerHour: 50m,
        IncludePressing: pressing,
        PressSecondsPerPiece: 15m,
        PressCostPerHour: 25m,
        WastePercent: waste,
        SellingPriceTotal: selling,
        BlanksAreOurs: blanksOurs,
        BlankUnitCost: blankUnit);

    public static Dictionary<string, object?> Run() => new()
    {
        ["base"] = Scenario("dtf.base", Input()),
        ["defect5"] = Scenario("dtf.defect5", Input(defect: 5m)),
        ["waste10"] = Scenario("dtf.waste10", Input(waste: 10m)),
        ["outsource"] = Scenario("dtf.outsource", Input(owned: false)),
        ["pressing"] = Scenario("dtf.pressing", Input(pressing: true)),
        ["white_off"] = Scenario("dtf.white_off", Input(white: false)),
        ["blanks_ours"] = Scenario("dtf.blanks_ours", Input(blanksOurs: true, blankUnit: 55m)),
        ["zero_price"] = Scenario("dtf.zero_price", Input(selling: 0m)),
        ["loss"] = Scenario("dtf.loss", Input(selling: 150m)),
        ["decimals"] = Scenario("dtf.decimals", Input(
            netFilm: 3.3333m, filmArea: 2.7183m, printedArea: 1.4142m, transfers: 37, defect: 2.5m,
            waste: 1.75m, selling: 1137.77m)),
        ["large"] = Scenario("dtf.large", Input(
            netFilm: 8000m, filmArea: 6000m, printedArea: 3000m, sheets: 9000, transfers: 100000,
            defect: 3m, waste: 2m, selling: 1500000m)),
        ["tiny"] = Scenario("dtf.tiny", Input(
            netFilm: 0.01m, filmArea: 0.005m, printedArea: 0.002m, sheets: 1, transfers: 1, selling: 0.5m)),
        ["zero_qty"] = Scenario("dtf.zero_qty", Input(transfers: 0)),
        ["negative_price"] = Scenario("dtf.negative_price", Input(selling: -100m)),
        ["huge_numbers"] = Scenario("dtf.huge_numbers", Input(
            netFilm: 1_000_000_000m, transfers: 1_000_000, selling: 1_000_000_000_000m))
    };

    private static Dictionary<string, object?> Scenario(string name, DtfCostInput input) =>
        Bench.Run(name, () =>
        {
            var result = Map(DtfCosting.Calculate(input));
            result["input"] = InputMap(input);
            return result;
        });

    private static Dictionary<string, object?> InputMap(DtfCostInput i) => new()
    {
        ["netFilm"] = i.NetFilmLengthM,
        ["filmArea"] = i.FilmAreaUsedM2,
        ["printedArea"] = i.PrintedAreaM2,
        ["sheets"] = i.SheetsCount,
        ["transfers"] = i.TotalTransfers,
        ["defect"] = i.DefectRatePct,
        ["filmPrice"] = i.FilmPricePerM,
        ["cmykPrice"] = i.CmykPricePerMl,
        ["whitePrice"] = i.WhitePricePerMl,
        ["powderPrice"] = i.PowderPricePerG,
        ["cmykMlPerM2"] = i.CmykMlPerM2,
        ["whiteMlPerM2"] = i.WhiteMlPerM2,
        ["powderGPerM2"] = i.PowderGPerM2,
        ["inkLoss"] = i.InkLossPct,
        ["powderLoss"] = i.PowderLossPct,
        ["powderOnFilmArea"] = i.PowderOnFilmArea,
        ["white"] = i.WhiteInkEnabled,
        ["whiteCoverage"] = i.WhiteCoveragePct,
        ["speed"] = i.SpeedM2Hr,
        ["elecPerHour"] = i.PrinterElectricityPerHour,
        ["maintPerHour"] = i.PrinterMaintenancePerHour,
        ["deprPerHour"] = i.PrinterDepreciationPerHour,
        ["outsourcePerHour"] = i.OutsourcePerHour,
        ["owned"] = i.MachineOwned,
        ["rentPerHour"] = i.RentPerHour,
        ["ovenPerHour"] = i.OvenCostPerHour,
        ["minPerSheet"] = i.HandlingMinPerSheet,
        ["minPerPiece"] = i.HandlingMinPerPiece,
        ["labourRate"] = i.LaborRatePerHour,
        ["pressing"] = i.IncludePressing,
        ["pressSeconds"] = i.PressSecondsPerPiece,
        ["pressPerHour"] = i.PressCostPerHour,
        ["wastePct"] = i.WastePercent,
        ["selling"] = i.SellingPriceTotal,
        ["blanksOurs"] = i.BlanksAreOurs,
        ["blankUnit"] = i.BlankUnitCost
    };

    private static Dictionary<string, object?> Map(DtfCostResult r) => new()
    {
        ["materials"] = r.MaterialsCost,
        ["labour"] = r.LabourCost,
        ["expenses"] = r.ExpensesCost,
        ["waste"] = r.WasteCost,
        ["fixed"] = r.FixedCost,
        ["variable"] = r.VariableCost,
        ["total"] = r.TotalCost,
        ["costPerTransfer"] = r.CostPerTransfer,
        ["costPerMeter"] = r.CostPerMeter,
        ["costPerCm2"] = r.CostPerCm2,
        ["grossFilmLength"] = r.GrossFilmLengthM,
        ["cmykMl"] = r.CmykMl,
        ["whiteMl"] = r.WhiteMl,
        ["powderG"] = r.PowderG,
        ["printMinutes"] = r.PrintMinutes,
        ["pressMinutes"] = r.PressMinutes,
        ["revenue"] = r.Revenue,
        ["profit"] = r.Profit,
        ["marginPct"] = r.MarginPct,
        ["isLoss"] = r.IsLoss,
        ["pricePerTransfer"] = r.PricePerTransfer,
        ["variablePerTransfer"] = r.VariablePerTransfer,
        ["breakEvenQty"] = r.BreakEvenQty,
        ["minimumPricePerTransfer"] = r.MinimumPricePerTransfer,
        ["defectExtraCost"] = r.DefectExtraCost,
        ["lines"] = r.Lines.Select(l => new Dictionary<string, object?>
        {
            ["category"] = l.Category,
            ["amount"] = l.Amount,
            ["isFixed"] = l.IsFixed,
            ["basis"] = l.Basis
        }).ToList()
    };
}

/// <summary>
/// سيناريوهات السبليميشن: ١٠٠ متر على رول ١٦٠، وعميل جايب قماشه، ورول ورق أضيق من القماش،
/// وهالك صفر/١٠٠، وأرقام كسرية وكبيرة، وحاسبة الربحية اللي بتحوّل مقاس التصميم لمتر.
/// </summary>
public static class SublimationScenarios
{
    private static SublimationCostInput Input(
        decimal metres = 100m,
        decimal rollWidth = 160m,
        decimal waste = 5m,
        bool customerFabric = false,
        decimal paperWidth = 160m,
        decimal sale = 40m,
        bool owned = true) => new(
        FabricMetres: metres,
        RollWidthCm: rollWidth,
        WastePercent: waste,
        FabricIsCustomerOwned: customerFabric,
        FabricPricePerMetre: 28m,
        PaperPricePerSqm: 12m,
        PaperWidthCm: paperWidth,
        InkMlPerSqm: 8m,
        InkPricePerLitre: 1200m,
        ProtectivePaperPricePerSqm: 2m,
        ElectricityCostPerMetre: 1.5m,
        LabourCostPerMetre: 3m,
        CuttingPrepCostPerMetre: 1m,
        MaintenanceCostPerMetre: 0.5m,
        RentCostPerMetre: 2m,
        MachineOwned: owned,
        DepreciationCostPerMetre: 4m,
        OutsourceCostPerMetre: 9m,
        SalePricePerMetre: sale);

    public static Dictionary<string, object?> Run() => new()
    {
        ["base"] = Scenario("sub.base", Input()),
        ["no_waste"] = Scenario("sub.no_waste", Input(waste: 0m)),
        ["waste10"] = Scenario("sub.waste10", Input(waste: 10m)),
        ["customer_fabric"] = Scenario("sub.customer_fabric", Input(customerFabric: true)),
        ["narrow_paper"] = Scenario("sub.narrow_paper", Input(paperWidth: 60m)),
        ["outsource"] = Scenario("sub.outsource", Input(owned: false)),
        ["zero_price"] = Scenario("sub.zero_price", Input(sale: 0m)),
        ["decimals"] = Scenario("sub.decimals", Input(
            metres: 133.333m, rollWidth: 157.5m, waste: 4.25m, sale: 37.77m)),
        ["large"] = Scenario("sub.large", Input(metres: 250000m, sale: 60m)),
        ["tiny"] = Scenario("sub.tiny", Input(metres: 0.5m, sale: 45m)),
        ["zero_metres"] = Scenario("sub.zero_metres", Input(metres: 0m)),
        ["negative_sale"] = Scenario("sub.negative_sale", Input(sale: -5m)),
        ["profitability"] = Bench.Run("sub.profitability", () => MapProfit(SublimationProfitabilityCalculator.Calculate(
            Input(metres: 1m), new SublimationProfitabilityInput(
                Pieces: 500, DesignWidthCm: 30m, DesignLengthCm: 40m, RollWidthCm: 160m,
                SalePricePerPiece: 45m, SetupCostPerOrder: 300m)))),
        ["profitability_narrow"] = Bench.Run("sub.profitability_narrow", () =>
            MapProfit(SublimationProfitabilityCalculator.Calculate(
                Input(metres: 1m), new SublimationProfitabilityInput(
                    Pieces: 200, DesignWidthCm: 30m, DesignLengthCm: 40m, RollWidthCm: 160m,
                    SalePricePerPiece: 20m, SetupCostPerOrder: 0m))))
    };

    private static Dictionary<string, object?> Scenario(string name, SublimationCostInput input) =>
        Bench.Run(name, () =>
        {
            var result = Map(SublimationCosting.Calculate(input));
            result["input"] = new Dictionary<string, object?>
            {
                ["metres"] = input.FabricMetres,
                ["rollWidth"] = input.RollWidthCm,
                ["wastePct"] = input.WastePercent,
                ["customerFabric"] = input.FabricIsCustomerOwned,
                ["fabricPrice"] = input.FabricPricePerMetre,
                ["paperPrice"] = input.PaperPricePerSqm,
                ["paperWidth"] = input.PaperWidthCm,
                ["inkMlPerSqm"] = input.InkMlPerSqm,
                ["inkPerLitre"] = input.InkPricePerLitre,
                ["protectivePrice"] = input.ProtectivePaperPricePerSqm,
                ["elecPerMetre"] = input.ElectricityCostPerMetre,
                ["labourPerMetre"] = input.LabourCostPerMetre,
                ["cuttingPerMetre"] = input.CuttingPrepCostPerMetre,
                ["maintPerMetre"] = input.MaintenanceCostPerMetre,
                ["rentPerMetre"] = input.RentCostPerMetre,
                ["owned"] = input.MachineOwned,
                ["deprPerMetre"] = input.DepreciationCostPerMetre,
                ["outsourcePerMetre"] = input.OutsourceCostPerMetre,
                ["salePerMetre"] = input.SalePricePerMetre
            };
            return result;
        });

    private static Dictionary<string, object?> Map(SublimationCostResult r) => new()
    {
        ["billableMetres"] = r.BillableMetres,
        ["consumedMetres"] = r.ConsumedMetres,
        ["wasteMetres"] = r.WasteMetres,
        ["materials"] = r.MaterialsCost,
        ["labour"] = r.LabourCost,
        ["expenses"] = r.ExpensesCost,
        ["waste"] = r.WasteCost,
        ["fabric"] = r.FabricCost,
        ["total"] = r.TotalCost,
        ["costPerMetre"] = r.CostPerMetre,
        ["revenue"] = r.Revenue,
        ["profit"] = r.Profit,
        ["marginPct"] = r.MarginPct,
        ["costIfFabricOwned"] = r.CostIfFabricOwned,
        ["fabricOwnedDelta"] = r.FabricOwnedDelta,
        ["lines"] = r.Lines.Select(l => new Dictionary<string, object?>
        {
            ["key"] = l.Key,
            ["bucket"] = l.Bucket.ToString(),
            ["perMetre"] = l.PerMetre,
            ["total"] = l.Total,
            ["excluded"] = l.IsExcluded
        }).ToList()
    };

    private static Dictionary<string, object?> MapProfit(SublimationProfitability r) => new()
    {
        ["pieces"] = r.Pieces,
        ["metresPerPiece"] = r.MetresPerPiece,
        ["totalMetres"] = r.TotalMetres,
        ["costPerPiece"] = r.CostPerPiece,
        ["totalCost"] = r.TotalCost,
        ["setup"] = r.SetupCost,
        ["revenue"] = r.Revenue,
        ["profit"] = r.Profit,
        ["marginPct"] = r.MarginPct,
        ["variableCostPerPiece"] = r.VariableCostPerPiece,
        ["contributionPerPiece"] = r.ContributionPerPiece,
        ["breakEvenPieces"] = r.BreakEvenPieces,
        ["hasBreakEven"] = r.HasBreakEven,
        ["minimumPricePerPiece"] = r.MinimumPricePerPiece
    };
}

/// <summary>
/// سيناريوهات السلك سكرين: الحاسبة القديمة (١١ مدخل) وورقة تكلفة الأمر الجديدة (بنود بند بند)،
/// لحسابي وطباعة للغير، وكسور وأرقام كبيرة وسعر صفر ومدخل ناقص.
/// </summary>
public static class SilkScenarios
{
    private static SilkScreenCostingParams Params(
        int qty = 300,
        decimal? price = 18m,
        decimal grams = 1.2m,
        decimal labor = 2.5m,
        decimal electricity = 1.25m,
        decimal solvents = 180m,
        int colors = 3,
        int screens = 3) => new(
        Quantity: qty,
        ColorsCount: colors,
        ScreensCount: screens,
        InkCostPerKg: 320m,
        InkGramsPerPrint: grams,
        FilmCostPerColor: 35m,
        EmulsionCostPerScreen: 45m,
        LaborCostPerPiece: labor,
        ElectricityCostPerPiece: electricity,
        CleaningSolventsCostTotal: solvents,
        SellingPricePerPiece: price);

    private static SilkOrderInput Order(OperationMode mode = OperationMode.PrintForOthers, int qty = 300,
        decimal waste = 3m, decimal revenue = 18m) => new(
        Mode: mode,
        Quantity: qty,
        WastePercent: waste,
        Inks: new[]
        {
            new SilkInkSpec(1, "أحمر", 1.2m, 320m),
            new SilkInkSpec(2, "أبيض", 0.8m, 290m),
            new SilkInkSpec(3, "أسود", 0.6m, 310m)
        },
        ColorsCount: 3,
        ScreensCount: 3,
        ScreenCostPerScreen: 850m,
        FilmCostPerColor: 35m,
        EmulsionCostPerScreen: 45m,
        SensitizerCostPerScreen: 12m,
        BlockerCostTotal: 60m,
        BenzineCostTotal: 40m,
        SolventCostTotal: 120m,
        LabourCostPerPiece: 2.5m,
        ElectricityCostPerPiece: 1.25m,
        BlanksCostPerPiece: 95m,
        UnitRevenuePerPiece: revenue);

    public static Dictionary<string, object?> Run() => new()
    {
        ["calc_base"] = Bench.Run("silk.calc_base", () => MapCalc(SilkScreenCosting.Calculate(Params()))),
        ["calc_zero_price"] = Bench.Run("silk.calc_zero_price", () =>
            MapCalc(SilkScreenCosting.Calculate(Params(price: 0m)))),
        ["calc_no_price"] = Bench.Run("silk.calc_no_price", () =>
            MapCalc(SilkScreenCosting.Calculate(Params(price: null)))),
        ["calc_no_qty"] = Bench.Run("silk.calc_no_qty", () =>
            MapCalc(SilkScreenCosting.Calculate(Params(qty: 0)))),
        ["calc_decimals"] = Bench.Run("silk.calc_decimals", () => MapCalc(SilkScreenCosting.Calculate(
            Params(qty: 137, price: 17.777m, grams: 0.333m, labor: 2.3456m, electricity: 0.9876m,
                solvents: 133.33m)))),
        ["calc_large"] = Bench.Run("silk.calc_large", () => MapCalc(SilkScreenCosting.Calculate(
            Params(qty: 100000, price: 25m)))),
        ["order_others"] = Bench.Run("silk.order_others", () =>
            MapOrder(SilkOrderCosting.Calculate(Order()))),
        ["order_own"] = Bench.Run("silk.order_own", () =>
            MapOrder(SilkOrderCosting.Calculate(Order(OperationMode.OwnAccount)))),
        ["order_no_waste"] = Bench.Run("silk.order_no_waste", () =>
            MapOrder(SilkOrderCosting.Calculate(Order(waste: 0m)))),
        ["order_zero_qty"] = Bench.Run("silk.order_zero_qty", () =>
            MapOrder(SilkOrderCosting.Calculate(Order(qty: 0)))),
        ["order_zero_revenue"] = Bench.Run("silk.order_zero_revenue", () =>
            MapOrder(SilkOrderCosting.Calculate(Order(revenue: 0m)))),
        ["order_decimals"] = Bench.Run("silk.order_decimals", () => MapOrder(SilkOrderCosting.Calculate(
            Order(qty: 137, waste: 2.5m, revenue: 17.777m))))
    };

    private static Dictionary<string, object?> MapCalc(SilkScreenProfitability r) => new()
    {
        ["inkPerPiece"] = r.InkCostPerPiece,
        ["prepPerPiece"] = r.ScreensPrepCostPerPiece,
        ["labourPerPiece"] = r.LaborCostPerPiece,
        ["overheadPerPiece"] = r.OverheadCostPerPiece,
        ["unitCost"] = r.TotalUnitCost,
        ["jobCost"] = r.TotalJobCost,
        ["revenue"] = r.TotalRevenue,
        ["profit"] = r.NetProfit,
        ["profitPerPiece"] = r.ProfitPerPiece,
        ["marginPct"] = r.ProfitMarginPercent,
        ["breakEven"] = r.BreakEvenPrice,
        ["price20"] = r.RecommendedPrice20,
        ["price30"] = r.RecommendedPrice30,
        ["price50"] = r.RecommendedPrice50
    };

    private static Dictionary<string, object?> MapOrder(SilkOrderSheet s) => new()
    {
        ["materials"] = s.Materials,
        ["labour"] = s.Labour,
        ["overhead"] = s.Overhead,
        ["waste"] = s.Waste,
        ["total"] = s.TotalCost,
        ["unitCost"] = s.UnitCost,
        ["revenue"] = s.Revenue,
        ["profit"] = s.Profit,
        ["marginPct"] = s.MarginPercent,
        ["breakEvenUnitPrice"] = s.BreakEvenUnitPrice,
        ["isLoss"] = s.IsLoss,
        ["blanksInCost"] = s.BlanksInCost,
        ["materialsUnits"] = s.MaterialsUnits,
        ["totalUnits"] = s.TotalCostUnits,
        ["revenueUnits"] = s.RevenueUnits,
        ["lines"] = s.Lines.Select(l => new Dictionary<string, object?>
        {
            ["kind"] = l.Kind.ToString(),
            ["title"] = l.TitleAr,
            ["isFixed"] = l.IsFixed,
            ["totalUnits"] = l.TotalUnits,
            ["perPieceUnits"] = l.PerPieceUnits,
            ["total"] = l.Total
        }).ToList()
    };
}

/// <summary>
/// سيناريوهات الخياطة: تصنيع للغير (٣ مراحل)، ولحسابي (قماش داخل التكلفة)، وتطبيع، وهالك،
/// وسعر مستهدف ٣٠٪ و١٠٠٪، وكمية صفر.
/// </summary>
public static class SewingScenarios
{
    private static SewingCostingInput Input(
        OperationMode mode = OperationMode.CmtForOthers,
        int qty = 500,
        decimal sale = 0m,
        decimal target = 30m,
        bool owned = true,
        decimal waste = 3m,
        decimal fabric = 0m) => new(
        Mode: mode,
        Qty: qty,
        SalePricePerPiece: sale,
        TargetMarginPct: target,
        MachineOwned: owned,
        WastePercent: waste,
        MachineRatePerHour: owned ? 60m : 45m,
        MachineMinutes: 2400m,
        FabricCost: fabric,
        OtherCost: 450m,
        Stages: new[]
        {
            new SewingStageInput("قص", qty, 2.5m, 1.2m, 0.6m),
            new SewingStageInput("خياطة", qty, 12m, 6.5m, 3.2m),
            new SewingStageInput("تشطيب", qty, 3m, 1.5m, 0.8m)
        });

    public static Dictionary<string, object?> Run() => new()
    {
        ["cmt"] = Bench.Run("sew.cmt", () => Map(SewingCosting.Compute(Input()))),
        ["own"] = Bench.Run("sew.own", () =>
            Map(SewingCosting.Compute(Input(OperationMode.OwnAccount, sale: 120m, fabric: 22000m)))),
        ["outsource"] = Bench.Run("sew.outsource", () => Map(SewingCosting.Compute(Input(owned: false)))),
        ["no_waste"] = Bench.Run("sew.no_waste", () => Map(SewingCosting.Compute(Input(waste: 0m)))),
        ["target100"] = Bench.Run("sew.target100", () => Map(SewingCosting.Compute(Input(target: 100m)))),
        ["zero_qty"] = Bench.Run("sew.zero_qty", () => Map(SewingCosting.Compute(Input(qty: 0)))),
        ["decimals"] = Bench.Run("sew.decimals", () => Map(SewingCosting.Compute(
            Input(qty: 333, waste: 2.5m, fabric: 0m) with { MachineMinutes = 777.77m }))),
        ["ladder"] = Bench.Run("sew.ladder", () =>
        {
            var steps = SewingCosting.Ladder(18.75m, 500);
            return new Dictionary<string, object?>
            {
                ["count"] = steps.Count,
                ["first"] = steps.Count > 0 ? steps[0].PricePerPiece : 0m,
                ["last"] = steps.Count > 0 ? steps[^1].PricePerPiece : 0m,
                ["rows"] = steps.Select(s => new Dictionary<string, object?>
                {
                    ["marginPct"] = s.MarginPct,
                    ["price"] = s.PricePerPiece,
                    ["orderRevenue"] = s.OrderRevenue,
                    ["theoretical"] = s.IsTheoretical
                }).ToList()
            };
        })
    };

    private static Dictionary<string, object?> Map(SewingCostingResult r) => new()
    {
        ["revenue"] = r.Revenue,
        ["fabric"] = r.Fabric,
        ["labour"] = r.Labour,
        ["machine"] = r.Machine,
        ["waste"] = r.Waste,
        ["other"] = r.Other,
        ["total"] = r.TotalCost,
        ["profit"] = r.Profit,
        ["marginPct"] = r.MarginPct,
        ["unitCost"] = r.UnitCost,
        ["unitRevenue"] = r.UnitRevenue,
        ["suggestedPrice"] = r.SuggestedPricePerPiece,
        ["lines"] = r.Lines.Select(l => new Dictionary<string, object?>
        {
            ["category"] = l.Category,
            ["amount"] = l.Amount
        }).ToList()
    };
}

/// <summary>
/// سيناريوهات طباعة السلك (الحاسبة الأساسية اللي بتجمع الحبر من المساحة)، ونوع التشغيل،
/// وحاسبة الهامش العكسية (من التكلفة لسعر البيع) — اللي محمد طلبها بنص كلامه.
/// </summary>
public static class PrintingScenarios
{
    private static PrintingCostInput Printing(int required = 500, int printed = 480, int defects = 10,
        int colors = 3, decimal sale = 18m) => new(
        QtyRequired: required,
        QtyPrinted: printed,
        DefectQty: defects,
        Colors: Enumerable.Range(1, colors).Select(i => new InkColorInput(
            i, "لون " + i, PrintAreaCm2: 300m, CoveragePct: 60m, GramsPerCm2: 0.004m, InkPricePerKg: 320m)).ToList(),
        FilmCostPerColor: 35m,
        EmulsionCostPerScreen: 45m,
        ColorsCount: colors,
        ScreensCount: colors,
        PieceWagePerPiece: 2.5m,
        EnergyPerPiece: 1.25m,
        SolventPerPiece: 0.4m,
        OtherVariablePerPiece: 0.35m,
        WasteMaterialsCost: 120m,
        SalePricePerPiece: sale);

    private static OperationModeCostInput Mode(OperationMode mode) => new(
        Mode: mode,
        Qty: 500m,
        PricePerUnit: 18m,
        CustomerGoodsPerUnit: 95m,
        MaterialsPerUnit: 4.25m,
        LabourPerUnit: 2.5m,
        DirectExpensesPerUnit: 1.25m,
        MachineOwned: true,
        MachineDepreciationPerUnit: 0.75m,
        MachineOutsourcePerUnit: 1.4m,
        WastePercent: 3m);

    public static Dictionary<string, object?> Run() => new()
    {
        ["printing_base"] = Scenario("print.base", Printing()),
        ["printing_more_printed"] = Scenario("print.more_printed", Printing(required: 500, printed: 540)),
        ["printing_nothing_printed"] = Scenario("print.nothing_printed", Printing(required: 500, printed: 0, defects: 0)),
        ["printing_defects_over"] = Scenario("print.defects_over", Printing(printed: 100, defects: 150)),
        ["printing_ten_colors"] = Scenario("print.ten_colors", Printing(colors: 10)),
        ["printing_zero_sale"] = Scenario("print.zero_sale", Printing(sale: 0m)),
        ["printing_decimals"] = Scenario("print.decimals",
            Printing(required: 137, printed: 133, defects: 3, sale: 17.777m)),
        ["mode_own"] = Bench.Run("mode.own", () => MapMode(OperationModeCosting.Calculate(Mode(OperationMode.OwnAccount)))),
        ["mode_print_others"] = Bench.Run("mode.print_others", () =>
            MapMode(OperationModeCosting.Calculate(Mode(OperationMode.PrintForOthers)))),
        ["mode_cmt"] = Bench.Run("mode.cmt", () =>
            MapMode(OperationModeCosting.Calculate(Mode(OperationMode.CmtForOthers)))),
        ["mode_large_qty"] = Bench.Run("mode.large_qty", () =>
            MapMode(OperationModeCosting.Calculate(Mode(OperationMode.OwnAccount) with { Qty = 100000m }))),
        ["ladder_base"] = Bench.Run("ladder.base", () => MapLadder(
            MarginLadderCalculator.Build(12.3456m, 250m, PricingUnits.Piece))),
        ["ladder_extra"] = Bench.Run("ladder.extra", () => MapLadder(
            MarginLadderCalculator.Build(12.3456m, 250m, PricingUnits.Metre, 10m, 99m, new[] { 15m, 25m, 33m }))),
        ["ladder_zero_cost"] = Bench.Run("ladder.zero_cost", () => MapLadder(
            MarginLadderCalculator.Build(0m, 250m))),
        ["ladder_huge_cost"] = Bench.Run("ladder.huge_cost", () => MapLadder(
            MarginLadderCalculator.Build(1_000_000_000m, 1000m))),
        ["ladder_fine_step"] = Bench.Run("ladder.fine_step", () => MapLadder(
            MarginLadderCalculator.Build(12.3456m, 1m, null, 0.25m))),
        ["price_for"] = Bench.Run("ladder.price_for", () => new Dictionary<string, object?>
        {
            ["m30"] = MarginLadderCalculator.PriceFor(12.3456m, 30m),
            ["m99"] = MarginLadderCalculator.PriceFor(12.3456m, 99m),
            ["m100"] = MarginLadderCalculator.PriceFor(12.3456m, 100m),
            ["m150"] = MarginLadderCalculator.PriceFor(12.3456m, 150m),
            ["m0"] = MarginLadderCalculator.PriceFor(12.3456m, 0m),
            ["zero_cost"] = MarginLadderCalculator.PriceFor(0m, 30m)
        })
    };

    private static Dictionary<string, object?> Scenario(string name, PrintingCostInput input) =>
        Bench.Run(name, () =>
        {
            var result = MapPrint(PrintingCostingService.Calculate(input));
            result["input"] = new Dictionary<string, object?>
            {
                ["required"] = input.QtyRequired,
                ["printed"] = input.QtyPrinted,
                ["defects"] = input.DefectQty,
                ["filmPerColor"] = input.FilmCostPerColor,
                ["emulsionPerScreen"] = input.EmulsionCostPerScreen,
                ["colorsCount"] = input.ColorsCount,
                ["screensCount"] = input.ScreensCount,
                ["wage"] = input.PieceWagePerPiece,
                ["energy"] = input.EnergyPerPiece,
                ["solvent"] = input.SolventPerPiece,
                ["other"] = input.OtherVariablePerPiece,
                ["wasteMaterials"] = input.WasteMaterialsCost,
                ["sale"] = input.SalePricePerPiece,
                ["colors"] = input.Colors.Select(c => new Dictionary<string, object?>
                {
                    ["area"] = c.PrintAreaCm2,
                    ["coverage"] = c.CoveragePct,
                    ["gramsPerCm2"] = c.GramsPerCm2,
                    ["inkPrice"] = c.InkPricePerKg,
                    ["directGrams"] = c.DirectGramsPer1000Pieces
                }).ToList()
            };
            return result;
        });

    private static Dictionary<string, object?> MapPrint(PrintingCostResult r) => new()
    {
        ["inkPerPiece"] = r.InkCostPerPiece,
        ["fixedSetup"] = r.FixedSetupCost,
        ["variablePerPiece"] = r.VariableCostPerPiece,
        ["inkTotal"] = r.InkTotalCost,
        ["variableTotal"] = r.VariableTotal,
        ["waste"] = r.WasteMaterialsCost,
        ["total"] = r.TotalCost,
        ["goodQty"] = r.GoodQty,
        ["costPerGoodPiece"] = r.CostPerGoodPiece,
        ["breakEvenQty"] = r.BreakEvenQty,
        ["marginPerPiece"] = r.EstimatedMarginPerPiece,
        ["marginPct"] = r.EstimatedMarginPct
    };

    private static Dictionary<string, object?> MapMode(OperationModeCostResult r) => new()
    {
        ["costPerUnit"] = r.CostPerUnit,
        ["totalCost"] = r.TotalCost,
        ["revenue"] = r.Revenue,
        ["profit"] = r.Profit,
        ["marginPct"] = r.MarginPct,
        ["customerGoodsPerUnit"] = r.CustomerGoodsPerUnit,
        ["excludedCustomerGoodsPerUnit"] = r.ExcludedCustomerGoodsPerUnit,
        ["machinePerUnit"] = r.MachinePerUnit,
        ["wastePerUnit"] = r.WastePerUnit
    };

    private static Dictionary<string, object?> MapLadder(MarginLadder l) => new()
    {
        ["costPerUnit"] = l.CostPerUnit,
        ["quantity"] = l.Quantity,
        ["maxSafeMarginPct"] = l.MaxSafeMarginPct,
        ["note"] = l.Note,
        ["rows"] = l.Rows.Select(r => new Dictionary<string, object?>
        {
            ["marginPct"] = r.MarginPct,
            ["price"] = r.PricePerUnit,
            ["profitPerUnit"] = r.ProfitPerUnit,
            ["totalRevenue"] = r.TotalRevenue,
            ["totalProfit"] = r.TotalProfit,
            ["theoretical"] = r.IsTheoreticalLimit
        }).ToList()
    };
}
