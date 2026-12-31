using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;

namespace Allam.CostBench;

/// <summary>
/// سيناريوهات التغطية الكاملة: الأقسام اللي ملهاش مرجع مستقل قبل كده (السلك سكرين بالحاسبة
/// والورقة، الخياطة، نوع التشغيل، ربحية السبليميشن) + حالات صعبة (أرقام كبيرة، كسور، تقريب
/// على نصف القرش، مدخلات سالبة، كمية صفر). كل سيناريو بيطبع مدخلاته كاملة مع نتيجته،
/// فالمرجع (reference/check_ext.py) بيحسبها من الصفر ومش بياخد أي رقم من المحرك.
/// </summary>
public static class HardScenarios
{
    public static Dictionary<string, object?> Run() => new()
    {
        // ── السلك سكرين: الحاسبة (١١ مدخل) ────────────────────────────────
        ["silkcalc_base"] = Calc("silkcalc.base", new SilkScreenCostingParams(300, 3, 3, 320m, 1.2m, 35m, 45m, 2.5m, 1.25m, 180m, 18m)),
        ["silkcalc_one_piece"] = Calc("silkcalc.one_piece", new SilkScreenCostingParams(1, 4, 4, 320m, 1.2m, 35m, 45m, 2.5m, 1.25m, 180m, 18m)),
        ["silkcalc_more_screens"] = Calc("silkcalc.more_screens", new SilkScreenCostingParams(120, 2, 5, 310m, 0.9m, 35m, 45m, 2.2m, 1.1m, 90m, 15m)),
        ["silkcalc_round_half"] = Calc("silkcalc.round_half", new SilkScreenCostingParams(200, 2, 2, 333.333m, 1.005m, 35.555m, 45.555m, 2.005m, 1.005m, 100.005m, 9.995m)),
        ["silkcalc_huge"] = Calc("silkcalc.huge", new SilkScreenCostingParams(1_000_000, 6, 6, 400m, 2m, 50m, 60m, 3m, 2m, 5000m, 25m)),
        ["silkcalc_no_price"] = Calc("silkcalc.no_price", new SilkScreenCostingParams(300, 3, 3, 320m, 1.2m, 35m, 45m, 2.5m, 1.25m, 180m, null)),
        ["silkcalc_price_below_cost"] = Calc("silkcalc.below_cost", new SilkScreenCostingParams(300, 3, 3, 320m, 1.2m, 35m, 45m, 2.5m, 1.25m, 180m, 4m)),
        ["silkcalc_missing"] = Bench.Run("silkcalc.missing", () =>
        {
            var r = SilkScreenCosting.Calculate(new SilkScreenCostingParams(300, 3, 3, null, 1.2m, 35m, 45m, 2.5m, 1.25m, 180m, 18m));
            return new Dictionary<string, object?> { ["unitCost"] = r.TotalUnitCost };
        }),

        // ── السلك سكرين: ورقة تكلفة الأمر (وحدات ١/١٠٠٠٠) ──────────────────
        ["silkorder_others"] = Order("silkorder.others", SilkOrder(OperationMode.PrintForOthers)),
        ["silkorder_own"] = Order("silkorder.own", SilkOrder(OperationMode.OwnAccount)),
        ["silkorder_cmt"] = Order("silkorder.cmt", SilkOrder(OperationMode.CmtForOthers)),
        ["silkorder_no_waste"] = Order("silkorder.no_waste", SilkOrder(OperationMode.OwnAccount, waste: 0m)),
        ["silkorder_round_half"] = Order("silkorder.round_half", SilkOrder(OperationMode.OwnAccount,
            qty: 7, waste: 2.5m, screen: 850.00005m, labour: 2.00005m, blanks: 95.00015m, revenue: 17.7775m)),
        ["silkorder_huge"] = Order("silkorder.huge", SilkOrder(OperationMode.OwnAccount,
            qty: 1_000_000, screen: 5000m, labour: 3m, blanks: 120m, revenue: 200m)),
        ["silkorder_negative_screen"] = Order("silkorder.negative_screen", SilkOrder(OperationMode.OwnAccount,
            screen: -850m)),
        ["silkorder_negative_ink"] = Order("silkorder.negative_ink", SilkOrder(OperationMode.OwnAccount) with
        {
            Inks = new[] { new SilkInkSpec(1, "أحمر", -1.2m, 320m) }
        }),
        ["silkorder_negative_waste"] = Order("silkorder.negative_waste", SilkOrder(OperationMode.OwnAccount, waste: -3m)),
        ["silkorder_zero_qty"] = Order("silkorder.zero_qty", SilkOrder(OperationMode.OwnAccount, qty: 0)),
        ["silkorder_zero_revenue"] = Order("silkorder.zero_revenue", SilkOrder(OperationMode.OwnAccount, revenue: 0m)),
        ["silkorder_one_piece"] = Order("silkorder.one_piece", SilkOrder(OperationMode.OwnAccount, qty: 1)),

        // ── الخياطة ───────────────────────────────────────────────────────
        ["sew_cmt"] = Sew("sew.cmt", SewingInput(OperationMode.CmtForOthers)),
        ["sew_own"] = Sew("sew.own", SewingInput(OperationMode.OwnAccount, sale: 120m, fabric: 22000m)),
        ["sew_outsource"] = Sew("sew.outsource", SewingInput(OperationMode.CmtForOthers, owned: false)),
        ["sew_no_waste"] = Sew("sew.no_waste", SewingInput(OperationMode.CmtForOthers, waste: 0m)),
        ["sew_waste_half"] = Sew("sew.waste_half", SewingInput(OperationMode.OwnAccount, waste: 2.5m, fabric: 12345.678m)),
        ["sew_target100"] = Sew("sew.target100", SewingInput(OperationMode.OwnAccount, sale: 120m, fabric: 22000m, target: 100m)),
        ["sew_target0"] = Sew("sew.target0", SewingInput(OperationMode.OwnAccount, sale: 120m, fabric: 22000m, target: 0m)),
        ["sew_zero_qty"] = Sew("sew.zero_qty", SewingInput(OperationMode.CmtForOthers, qty: 0)),
        ["sew_no_price"] = Sew("sew.no_price", SewingInput(OperationMode.OwnAccount, sale: 0m, fabric: 22000m)),
        ["sew_huge"] = Sew("sew.huge", SewingInput(OperationMode.OwnAccount, qty: 1_000_000, sale: 120m, fabric: 50_000_000m)),
        ["sew_stage_qty_override"] = Sew("sew.stage_qty", SewingInput(OperationMode.CmtForOthers) with
        {
            Stages = new[]
            {
                new SewingStageInput("قص", 500, 2.5m, 1.2m, 0.6m),
                new SewingStageInput("خياطة", 480, 12m, 6.5m, 3.2m),
                new SewingStageInput("تشطيب", 0, 3m, 1.5m, 0.8m)
            }
        }),

        // ── نوع التشغيل ───────────────────────────────────────────────────
        ["mode_own"] = Mode("mode.own", ModeInput(OperationMode.OwnAccount)),
        ["mode_print_others"] = Mode("mode.print_others", ModeInput(OperationMode.PrintForOthers)),
        ["mode_cmt"] = Mode("mode.cmt", ModeInput(OperationMode.CmtForOthers)),
        ["mode_round_half"] = Mode("mode.round_half", ModeInput(OperationMode.OwnAccount) with
        {
            Qty = 333m, PricePerUnit = 17.7775m, CustomerGoodsPerUnit = 95.0005m, MaterialsPerUnit = 4.2505m,
            LabourPerUnit = 2.0005m, DirectExpensesPerUnit = 1.0005m, MachineDepreciationPerUnit = 0.7505m,
            WastePercent = 3.3333m
        }),
        ["mode_huge_qty"] = Mode("mode.huge_qty", ModeInput(OperationMode.OwnAccount) with { Qty = 10_000_000m }),
        ["mode_negative"] = Mode("mode.negative", ModeInput(OperationMode.OwnAccount) with { MaterialsPerUnit = -1m }),
        ["mode_negative_waste"] = Mode("mode.negative_waste", ModeInput(OperationMode.OwnAccount) with { WastePercent = -2m }),
        ["mode_zero_qty"] = Mode("mode.zero_qty", ModeInput(OperationMode.OwnAccount) with { Qty = 0m }),

        // ── ربحية السبليميشن (مقاس التصميم → متر) ─────────────────────────
        ["subprofit_base"] = Profit("subprofit.base", SubCost(), ProfitInput()),
        ["subprofit_no_setup"] = Profit("subprofit.no_setup", SubCost(), ProfitInput(setup: 0m)),
        ["subprofit_loss"] = Profit("subprofit.loss", SubCost(), ProfitInput(sale: 5m)),
        ["subprofit_short_design"] = Profit("subprofit.short", SubCost(), ProfitInput(length: 12.5m, pieces: 1000)),
        ["subprofit_wide_roll"] = Profit("subprofit.wide", SubCost(rollWidth: 200m, paperWidth: 200m), ProfitInput(rollWidth: 200m)),
        ["subprofit_design_too_wide"] = Profit("subprofit.too_wide", SubCost(), ProfitInput(width: 180m)),
        ["subprofit_zero_pieces"] = Profit("subprofit.zero_pieces", SubCost(), ProfitInput(pieces: 0))
    };

    // ────────────────────────────────────────────────────────────── helpers
    private static Dictionary<string, object?> Calc(string name, SilkScreenCostingParams p) =>
        Bench.Run(name, () =>
        {
            var r = SilkScreenCosting.Calculate(p);
            return new Dictionary<string, object?>
            {
                ["input"] = new Dictionary<string, object?>
                {
                    ["qty"] = p.Quantity,
                    ["colors"] = p.ColorsCount,
                    ["screens"] = p.ScreensCount,
                    ["inkPerKg"] = p.InkCostPerKg,
                    ["grams"] = p.InkGramsPerPrint,
                    ["film"] = p.FilmCostPerColor,
                    ["emulsion"] = p.EmulsionCostPerScreen,
                    ["labour"] = p.LaborCostPerPiece,
                    ["electricity"] = p.ElectricityCostPerPiece,
                    ["solvents"] = p.CleaningSolventsCostTotal,
                    ["price"] = p.SellingPricePerPiece
                },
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
                ["price40"] = r.RecommendedPrice40,
                ["price50"] = r.RecommendedPrice50,
                ["hasPrice"] = r.HasSellingPrice,
                ["isLoss"] = r.IsLoss
            };
        });

    private static SilkOrderInput SilkOrder(OperationMode mode, int qty = 300, decimal waste = 3m,
        decimal screen = 850m, decimal labour = 2.5m, decimal blanks = 95m, decimal revenue = 18m) => new(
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
        ScreenCostPerScreen: screen,
        FilmCostPerColor: 35m,
        EmulsionCostPerScreen: 45m,
        SensitizerCostPerScreen: 12m,
        BlockerCostTotal: 60m,
        BenzineCostTotal: 40m,
        SolventCostTotal: 120m,
        LabourCostPerPiece: labour,
        ElectricityCostPerPiece: 1.25m,
        BlanksCostPerPiece: blanks,
        UnitRevenuePerPiece: revenue);

    private static Dictionary<string, object?> Order(string name, SilkOrderInput input) =>
        Bench.Run(name, () =>
        {
            var s = SilkOrderCosting.Calculate(input);
            return new Dictionary<string, object?>
            {
                ["input"] = new Dictionary<string, object?>
                {
                    ["mode"] = input.Mode.ToString(),
                    ["qty"] = input.Quantity,
                    ["wastePct"] = input.WastePercent,
                    ["inks"] = input.Inks.Select(i => new Dictionary<string, object?>
                    {
                        ["no"] = i.ColorNo,
                        ["name"] = i.Name,
                        ["grams"] = i.GramsPerPiece,
                        ["priceKg"] = i.PricePerKg
                    }).ToList(),
                    ["colorsCount"] = input.ColorsCount,
                    ["screensCount"] = input.ScreensCount,
                    ["screenCost"] = input.ScreenCostPerScreen,
                    ["filmCost"] = input.FilmCostPerColor,
                    ["emulsionCost"] = input.EmulsionCostPerScreen,
                    ["sensitizerCost"] = input.SensitizerCostPerScreen,
                    ["blocker"] = input.BlockerCostTotal,
                    ["benzine"] = input.BenzineCostTotal,
                    ["solvent"] = input.SolventCostTotal,
                    ["labour"] = input.LabourCostPerPiece,
                    ["electricity"] = input.ElectricityCostPerPiece,
                    ["blanks"] = input.BlanksCostPerPiece,
                    ["revenue"] = input.UnitRevenuePerPiece
                },
                ["materialsUnits"] = s.MaterialsUnits,
                ["labourUnits"] = s.LabourUnits,
                ["overheadUnits"] = s.OverheadUnits,
                ["wasteUnits"] = s.WasteUnits,
                ["totalUnits"] = s.TotalCostUnits,
                ["unitCostUnits"] = s.UnitCostUnits,
                ["revenueUnits"] = s.RevenueUnits,
                ["profitUnits"] = s.ProfitUnits,
                ["marginPct"] = s.MarginPercent,
                ["blanksInCost"] = s.BlanksInCost,
                ["breakdownMatches"] = s.BreakdownMatchesTotal,
                ["colorsCost"] = s.ColorsCost,
                ["screensCost"] = s.ScreensCost,
                ["otherMaterialsCost"] = s.OtherMaterialsCost,
                ["lines"] = s.Lines.Select(l => new Dictionary<string, object?>
                {
                    ["kind"] = l.Kind.ToString(),
                    ["isFixed"] = l.IsFixed,
                    ["totalUnits"] = l.TotalUnits,
                    ["perPieceUnits"] = l.PerPieceUnits
                }).ToList()
            };
        });

    private static SewingCostingInput SewingInput(OperationMode mode, int qty = 500, decimal sale = 0m,
        decimal target = 30m, bool owned = true, decimal waste = 3m, decimal fabric = 0m) => new(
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

    private static Dictionary<string, object?> Sew(string name, SewingCostingInput input) =>
        Bench.Run(name, () =>
        {
            var r = SewingCosting.Compute(input);
            return new Dictionary<string, object?>
            {
                ["input"] = new Dictionary<string, object?>
                {
                    ["mode"] = input.Mode.ToString(),
                    ["qty"] = input.Qty,
                    ["sale"] = input.SalePricePerPiece,
                    ["target"] = input.TargetMarginPct,
                    ["owned"] = input.MachineOwned,
                    ["wastePct"] = input.WastePercent,
                    ["machineRate"] = input.MachineRatePerHour,
                    ["machineMinutes"] = input.MachineMinutes,
                    ["fabric"] = input.FabricCost,
                    ["other"] = input.OtherCost,
                    ["stages"] = input.Stages.Select(s => new Dictionary<string, object?>
                    {
                        ["name"] = s.StageName,
                        ["qty"] = s.Qty,
                        ["fee"] = s.FeePerPiece,
                        ["wage"] = s.WagePerPiece,
                        ["minutes"] = s.MinutesPerPiece
                    }).ToList()
                },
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
                ["totalMinutes"] = r.TotalMinutes,
                ["fabricInCost"] = r.FabricInCost,
                ["lines"] = r.Lines.Select(l => new Dictionary<string, object?>
                {
                    ["category"] = l.Category,
                    ["amount"] = l.Amount
                }).ToList()
            };
        });

    private static OperationModeCostInput ModeInput(OperationMode mode) => new(
        Mode: mode, Qty: 500m, PricePerUnit: 18m, CustomerGoodsPerUnit: 95m, MaterialsPerUnit: 4.25m,
        LabourPerUnit: 2.5m, DirectExpensesPerUnit: 1.25m, MachineOwned: true,
        MachineDepreciationPerUnit: 0.75m, MachineOutsourcePerUnit: 1.4m, WastePercent: 3m);

    private static Dictionary<string, object?> Mode(string name, OperationModeCostInput input) =>
        Bench.Run(name, () =>
        {
            var r = OperationModeCosting.Calculate(input);
            return new Dictionary<string, object?>
            {
                ["input"] = new Dictionary<string, object?>
                {
                    ["mode"] = input.Mode.ToString(),
                    ["qty"] = input.Qty,
                    ["price"] = input.PricePerUnit,
                    ["customerGoods"] = input.CustomerGoodsPerUnit,
                    ["materials"] = input.MaterialsPerUnit,
                    ["labour"] = input.LabourPerUnit,
                    ["expenses"] = input.DirectExpensesPerUnit,
                    ["owned"] = input.MachineOwned,
                    ["depr"] = input.MachineDepreciationPerUnit,
                    ["outsource"] = input.MachineOutsourcePerUnit,
                    ["wastePct"] = input.WastePercent
                },
                ["costPerUnit"] = r.CostPerUnit,
                ["totalCost"] = r.TotalCost,
                ["revenue"] = r.Revenue,
                ["profit"] = r.Profit,
                ["marginPct"] = r.MarginPct,
                ["customerGoodsPerUnit"] = r.CustomerGoodsPerUnit,
                ["excludedCustomerGoodsPerUnit"] = r.ExcludedCustomerGoodsPerUnit,
                ["excludedValue"] = r.ExcludedValue,
                ["machinePerUnit"] = r.MachinePerUnit,
                ["wastePerUnit"] = r.WastePerUnit,
                ["machineDifferencePerUnit"] = r.MachineDifferencePerUnit
            };
        });

    private static SublimationCostInput SubCost(decimal rollWidth = 160m, decimal paperWidth = 160m) => new(
        FabricMetres: 1m, RollWidthCm: rollWidth, WastePercent: 5m, FabricIsCustomerOwned: false,
        FabricPricePerMetre: 28m, PaperPricePerSqm: 12m, PaperWidthCm: paperWidth, InkMlPerSqm: 8m,
        InkPricePerLitre: 1200m, ProtectivePaperPricePerSqm: 2m, ElectricityCostPerMetre: 1.5m,
        LabourCostPerMetre: 3m, CuttingPrepCostPerMetre: 1m, MaintenanceCostPerMetre: 0.5m,
        RentCostPerMetre: 2m, MachineOwned: true, DepreciationCostPerMetre: 4m,
        OutsourceCostPerMetre: 9m, SalePricePerMetre: 40m);

    private static SublimationProfitabilityInput ProfitInput(int pieces = 500, decimal width = 30m,
        decimal length = 40m, decimal rollWidth = 160m, decimal sale = 45m, decimal setup = 300m) =>
        new(pieces, width, length, rollWidth, sale, setup);

    private static Dictionary<string, object?> Profit(string name, SublimationCostInput costInput,
        SublimationProfitabilityInput input) =>
        Bench.Run(name, () =>
        {
            var r = SublimationProfitabilityCalculator.Calculate(costInput, input);
            return new Dictionary<string, object?>
            {
                ["input"] = new Dictionary<string, object?>
                {
                    ["pieces"] = input.Pieces,
                    ["designWidth"] = input.DesignWidthCm,
                    ["designLength"] = input.DesignLengthCm,
                    ["rollWidth"] = input.RollWidthCm,
                    ["sale"] = input.SalePricePerPiece,
                    ["setup"] = input.SetupCostPerOrder,
                    ["cost"] = new Dictionary<string, object?>
                    {
                        ["rollWidth"] = costInput.RollWidthCm,
                        ["wastePct"] = costInput.WastePercent,
                        ["customerFabric"] = costInput.FabricIsCustomerOwned,
                        ["fabricPrice"] = costInput.FabricPricePerMetre,
                        ["paperPrice"] = costInput.PaperPricePerSqm,
                        ["paperWidth"] = costInput.PaperWidthCm,
                        ["inkMlPerSqm"] = costInput.InkMlPerSqm,
                        ["inkPerLitre"] = costInput.InkPricePerLitre,
                        ["protectivePrice"] = costInput.ProtectivePaperPricePerSqm,
                        ["elecPerMetre"] = costInput.ElectricityCostPerMetre,
                        ["labourPerMetre"] = costInput.LabourCostPerMetre,
                        ["cuttingPerMetre"] = costInput.CuttingPrepCostPerMetre,
                        ["maintPerMetre"] = costInput.MaintenanceCostPerMetre,
                        ["rentPerMetre"] = costInput.RentCostPerMetre,
                        ["owned"] = costInput.MachineOwned,
                        ["deprPerMetre"] = costInput.DepreciationCostPerMetre,
                        ["outsourcePerMetre"] = costInput.OutsourceCostPerMetre
                    }
                },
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
        });
}
