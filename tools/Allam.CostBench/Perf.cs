using System.Diagnostics;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;

namespace Allam.CostBench;

/// <summary>
/// قياس السرعة على بيانات واقعية: كل محرك بيتشغّل كذا ألف مرة بعد تسخين،
/// وبناخد أفضل ٣ محاولات. ومعاها مدخلات كبيرة (تعشيش ٥٠٠ تصميم · ١٠٠ لون · جدول هامش بخطوة ٠.٢٥٪).
/// </summary>
public static class Perf
{
    private static readonly DtfCostInput DtfInput = new(
        NetFilmLengthM: 3.2m, FilmAreaUsedM2: 2.4m, PrintedAreaM2: 1.2m, SheetsCount: 4, TotalTransfers: 40,
        DefectRatePct: 3m, FilmPricePerM: 45m, CmykPricePerMl: 0.65m, WhitePricePerMl: 0.8m,
        PowderPricePerG: 0.35m, CmykMlPerM2: 9m, WhiteMlPerM2: 13m, PowderGPerM2: 18m, InkLossPct: 3m,
        PowderLossPct: 2m, PowderOnFilmArea: false, WhiteInkEnabled: true, WhiteCoveragePct: 80m,
        SpeedM2Hr: 12m, PrinterElectricityPerHour: 6.25m, PrinterMaintenancePerHour: 9.375m,
        PrinterDepreciationPerHour: 168m, OutsourcePerHour: 60m, MachineOwned: true, RentPerHour: 12m,
        OvenCostPerHour: 35m, HandlingMinPerSheet: 5m, HandlingMinPerPiece: 0.25m, LaborRatePerHour: 50m,
        IncludePressing: true, PressSecondsPerPiece: 15m, PressCostPerHour: 25m, WastePercent: 2m,
        SellingPriceTotal: 1200m);

    private static readonly SublimationCostInput SubInput = new(
        FabricMetres: 100m, RollWidthCm: 160m, WastePercent: 5m, FabricIsCustomerOwned: false,
        FabricPricePerMetre: 28m, PaperPricePerSqm: 12m, PaperWidthCm: 160m, InkMlPerSqm: 8m,
        InkPricePerLitre: 1200m, ProtectivePaperPricePerSqm: 2m, ElectricityCostPerMetre: 1.5m,
        LabourCostPerMetre: 3m, CuttingPrepCostPerMetre: 1m, MaintenanceCostPerMetre: 0.5m,
        RentCostPerMetre: 2m, MachineOwned: true, DepreciationCostPerMetre: 4m,
        OutsourceCostPerMetre: 9m, SalePricePerMetre: 40m);

    private static readonly PrintingCostInput PrintInput = new(
        QtyRequired: 500, QtyPrinted: 480, DefectQty: 10,
        Colors: Enumerable.Range(1, 3).Select(i => new InkColorInput(
            i, "لون " + i, 300m, 60m, 0.004m, 320m)).ToList(),
        FilmCostPerColor: 35m, EmulsionCostPerScreen: 45m, ColorsCount: 3, ScreensCount: 3,
        PieceWagePerPiece: 2.5m, EnergyPerPiece: 1.25m, SolventPerPiece: 0.4m, OtherVariablePerPiece: 0.35m,
        WasteMaterialsCost: 120m, SalePricePerPiece: 18m);

    private static readonly OperationModeCostInput ModeInput = new(
        OperationMode.OwnAccount, 500m, 18m, 95m, 4.25m, 2.5m, 1.25m, true, 0.75m, 1.4m, 3m);

    private static readonly SewingCostingInput SewInput = new(
        OperationMode.CmtForOthers, 500, 0m, 30m, true, 3m, 60m, 2400m, 0m, 450m,
        new[]
        {
            new SewingStageInput("قص", 500, 2.5m, 1.2m, 0.6m),
            new SewingStageInput("خياطة", 500, 12m, 6.5m, 3.2m),
            new SewingStageInput("تشطيب", 500, 3m, 1.5m, 0.8m)
        });

    private static readonly SilkOrderInput SilkInput = new(
        OperationMode.PrintForOthers, 300, 3m,
        new[] { new SilkInkSpec(1, "أحمر", 1.2m, 320m), new SilkInkSpec(2, "أبيض", 0.8m, 290m) },
        2, 2, 850m, 35m, 45m, 12m, 60m, 40m, 120m, 2.5m, 1.25m, 95m, 18m);

    private static readonly SilkScreenCostingParams CalcInput = new(
        300, 3, 3, 320m, 1.2m, 35m, 45m, 2.5m, 1.25m, 180m, 18m);

    private static readonly IReadOnlyList<DtfNestDesign> Designs = Enumerable.Range(1, 500)
        .Select(i => new DtfNestDesign($"D{i}", "ORD-1", "تصميم " + i,
            20m + (i % 15), 25m + (i % 20), 5 + (i % 40), true)).ToList();

    public static Dictionary<string, object?> Run() => new()
    {
        ["dtf"] = Measure("dtf.calculate", 20000, () => DtfCosting.Calculate(DtfInput)),
        ["dtf_nesting_500"] = Measure("dtf.nesting500", 20, () =>
            DtfNesting.Pack(Designs, 60m, 1m, 1m, 0.5m, 20m)),
        ["sublimation"] = Measure("sub.calculate", 20000, () => SublimationCosting.Calculate(SubInput)),
        ["silk_order"] = Measure("silk.order", 20000, () => SilkOrderCosting.Calculate(SilkInput)),
        ["silk_calc"] = Measure("silk.calc", 20000, () => SilkScreenCosting.Calculate(CalcInput)),
        ["sewing"] = Measure("sew.compute", 20000, () => SewingCosting.Compute(SewInput)),
        ["printing"] = Measure("print.calculate", 20000, () => PrintingCostingService.Calculate(PrintInput)),
        ["printing_100_colours"] = Measure("print.100colours", 200, () =>
            PrintingCostingService.Calculate(PrintInput with
            {
                Colors = Enumerable.Range(1, 100).Select(i => new InkColorInput(
                    i, "لون " + i, 300m, 60m, 0.004m, 320m)).ToList(),
                ColorsCount = 100, ScreensCount = 100
            })),
        ["operation_mode"] = Measure("mode.calculate", 20000, () => OperationModeCosting.Calculate(ModeInput)),
        ["ladder_10"] = Measure("ladder.10rows", 20000, () => MarginLadderCalculator.Build(12.3456m, 250m)),
        ["ladder_400"] = Measure("ladder.400rows", 500, () =>
            MarginLadderCalculator.Build(12.3456m, 250m, null, 0.25m))
    };

    private static Dictionary<string, object?> Measure(string name, int iterations, Action action)
    {
        // بارد: أول تشغيل خالص (JIT + كاش فاضي) — الرقم اللي المستخدم بيشوفه أول مرة.
        var cold = Stopwatch.StartNew();
        action();
        cold.Stop();

        // دافي: تسخين، وبعدين ٣ تشغيلات، والوسيط هو الرقم المعتمد (مش الأفضل — الأفضل بيخفي التذبذب).
        for (var i = 0; i < Math.Min(500, iterations); i++) action();

        var rounds = new List<double>(3);
        for (var round = 0; round < 3; round++)
        {
            var sw = Stopwatch.StartNew();
            for (var i = 0; i < iterations; i++) action();
            sw.Stop();
            rounds.Add(sw.Elapsed.TotalMilliseconds);
        }

        var sorted = rounds.OrderBy(x => x).ToList();
        var median = sorted[1];
        var best = sorted[0];

        return new Dictionary<string, object?>
        {
            ["name"] = name,
            ["iterations"] = iterations,
            ["coldMs"] = Math.Round(cold.Elapsed.TotalMilliseconds, 3),
            ["roundsMs"] = rounds.Select(x => Math.Round(x, 3)).ToList(),
            ["medianMs"] = Math.Round(median, 3),
            ["bestTotalMs"] = Math.Round(best, 3),
            ["usPerOp"] = Math.Round(median * 1000d / iterations, 3),
            ["opsPerSecond"] = Math.Round(iterations / (median / 1000d), 1)
        };
    }
}
