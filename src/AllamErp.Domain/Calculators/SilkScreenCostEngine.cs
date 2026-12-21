using AllamErp.Domain.Common;

namespace AllamErp.Domain.Calculators;

public enum SilkBlanksSource
{
    Own,
    Customer
}

public enum SilkScreenMode
{
    New,
    Reuse
}

public enum SilkAmortizationMode
{
    PerJob,
    PlannedReuse
}

public enum SilkRoundingMode
{
    JobTotalFirst,
    PerPieceFirst
}

public enum SilkOverheadMethod
{
    PerPiece,
    PercentOfLabor
}

/// <summary>لون طباعة واحد: استهلاكه وتكلفته وشبلونته.</summary>
public sealed record SilkColorInput(
    string Name,
    bool IsUnderbase,
    decimal AreaCm2,
    decimal CoveragePct,
    decimal DepositGramsPerCm2,
    decimal InkPricePerKg,
    decimal AdditivePct,
    bool IsSpecialInk,
    int MeshCount,
    SilkScreenMode ScreenMode,
    decimal ScreenPrepCost);

/// <summary>مدخلات الحاسبة — نفس مدخلات محرك التكلفة في النظام القديم.</summary>
public sealed record SilkScreenEngineInput(
    int GoodQty,
    decimal DefectRatePct,
    decimal InkLossPct,
    decimal FixedInkPerScreenG,
    decimal ReclaimCostPerScreen,
    decimal SetupMinutesPerScreen,
    decimal PiecesPerHour,
    decimal MachineCostPerHour,
    int CrewSize,
    decimal LaborRatePerHour,
    decimal FinishingMinutesPerPiece,
    SilkBlanksSource BlanksSource,
    decimal BlankUnitCost,
    decimal CustomerBlankTolerancePct,
    SilkOverheadMethod OverheadMethod,
    decimal OverheadRate,
    bool IsRush,
    decimal RushSurchargePct,
    decimal SpecialInkSurchargePct,
    SilkAmortizationMode AmortizationMode,
    int PlannedReuses,
    SilkRoundingMode RoundingMode,
    decimal SellingPricePerPiece,
    IReadOnlyList<SilkColorInput> Colors,
    IReadOnlyList<int> Breakpoints);

/// <summary>بند تكلفة مفصّل بشرح معادلته — زي «كيف تم الحساب» في القديم.</summary>
public sealed record SilkCostLine(string Category, string Description, bool IsFixed, decimal Amount,
    string Formula);

/// <summary>نقطة على منحنى التكلفة: الكمية مقابل تكلفة القطعة.</summary>
public sealed record SilkCostCurvePoint(int Qty, int GrossQty, decimal TotalCost, decimal CostPerGoodPiece,
    decimal FixedPerPiece, decimal VariablePerPiece);

public sealed record SilkScreenEngineResult(
    int GoodQty,
    int GrossQty,
    int SpoiledQty,
    decimal FixedCost,
    decimal VariableCost,
    decimal TotalCost,
    decimal CostPerGoodPiece,
    decimal SetupCostPerPiece,
    int CustomerBlankClaimQty,
    int? BreakEvenPiecesAtPrice,
    decimal SellingTotal,
    decimal Profit,
    decimal ProfitMarginPct,
    decimal TotalInkGrams,
    IReadOnlyList<SilkCostLine> Lines,
    IReadOnlyList<SilkCostCurvePoint> CostCurve);

/// <summary>
/// محرك تكلفة السلك سكرين — منقول حرفيًا من النظام القديم (costEngine.ts).
/// كل الحسابات هنا فقط: الشاشات بتعرض الناتج ومابتحسبش.
/// </summary>
public static class SilkScreenCostEngine
{
    public static SilkScreenEngineResult Calculate(SilkScreenEngineInput input)
    {
        Validate(input);
        var baseResult = CalculateJob(input);

        var points = input.Breakpoints.Where(b => b > 0).Distinct().OrderBy(b => b).ToList();
        var curve = points.Select(bp =>
        {
            var at = CalculateJob(input with { GoodQty = bp });
            return new SilkCostCurvePoint(bp, at.GrossQty, at.TotalCost, at.CostPerGoodPiece,
                Divide(at.FixedCost, bp), Divide(at.VariableCost, bp));
        }).ToList();

        return baseResult with { CostCurve = curve };
    }

    private static SilkScreenEngineResult CalculateJob(SilkScreenEngineInput input)
    {
        var q = input.GoodQty;

        // أ. الكمية الإجمالية = تقريب لأعلى (السليمة ÷ (١ − نسبة العيوب))
        var defectFraction = input.DefectRatePct / 100m;
        var grossQty = (int)Math.Ceiling(q / (1m - defectFraction));
        var spoiledQty = grossQty - q;

        var inkLossFactor = 1m + input.InkLossPct / 100m;
        var screenCount = input.Colors.Count;

        // ب. حبر كل لون = الكمية × المساحة × التغطية × الترسيب × (١+الهالك) + حبر ثابت
        var inkTotal = 0m;
        var totalInkGrams = 0m;
        var hasSpecialInk = false;

        foreach (var color in input.Colors)
        {
            if (color.IsSpecialInk) hasSpecialInk = true;

            var variableGrams = grossQty * color.AreaCm2 * (color.CoveragePct / 100m)
                                * color.DepositGramsPerCm2 * inkLossFactor;
            var colorGrams = variableGrams + input.FixedInkPerScreenG;
            totalInkGrams += colorGrams;

            var colorKg = colorGrams / 1000m;
            inkTotal += colorKg * color.InkPricePerKg * (1m + color.AdditivePct / 100m);
        }

        // ج. الشبلونات: تجهيز الجديد (مُطفأ لو إعادة استخدام مخططة) + استرجاع لكل شبلونة
        var screenPrepTotal = 0m;
        var newScreens = 0;
        foreach (var color in input.Colors)
        {
            if (color.ScreenMode != SilkScreenMode.New) continue;
            newScreens++;
            var amortized = input.AmortizationMode == SilkAmortizationMode.PlannedReuse
                            && input.PlannedReuses > 1
                ? color.ScreenPrepCost / input.PlannedReuses
                : color.ScreenPrepCost;
            screenPrepTotal += amortized;
        }

        var reclaimTotal = screenCount * input.ReclaimCostPerScreen;
        var screensTotal = screenPrepTotal + reclaimTotal;

        // د. التجهيز (ثابت) = دقائق/شبلونة × الشبلونات × الطاقم × أجر/دقيقة
        var laborPerMinute = input.LaborRatePerHour / 60m;
        var setupMinutes = input.SetupMinutesPerScreen * screenCount;
        var setupTotal = setupMinutes * input.CrewSize * laborPerMinute;

        // هـ. الطباعة = (الكمية ÷ قطعة/ساعة) × ٦٠ دقيقة → عمالة + ماكينة
        var printMinutes = grossQty / input.PiecesPerHour * 60m;
        var printLabor = printMinutes * input.CrewSize * laborPerMinute;
        var machinePerMinute = input.MachineCostPerHour / 60m;
        var printMachine = printMinutes * machinePerMinute;

        // و. التشطيب = دقائق/قطعة × الكمية السليمة × أجر/دقيقة
        var finishingMinutes = input.FinishingMinutesPerPiece * q;
        var finishing = finishingMinutes * laborPerMinute;

        // ز. التيشيرتات: ملك المصنع بتكلفتها، وأمانة العميل بصفر + مطالبة بالهالك الزائد
        var blanks = input.BlanksSource == SilkBlanksSource.Own ? input.BlankUnitCost * grossQty : 0m;
        var allowedCustomerSpoil = (int)Math.Ceiling(q * input.CustomerBlankTolerancePct / 100m);
        var customerBlankClaimQty =
            input.BlanksSource == SilkBlanksSource.Customer && spoiledQty > allowedCustomerSpoil
                ? spoiledQty - allowedCustomerSpoil
                : 0;

        // ح. المصاريف غير المباشرة والعلاوات
        var totalLabor = setupTotal + printLabor + finishing;
        var overhead = input.OverheadMethod == SilkOverheadMethod.PercentOfLabor
            ? totalLabor * input.OverheadRate / 100m
            : q * input.OverheadRate;

        var subtotal = inkTotal + screensTotal + setupTotal + printLabor + printMachine + finishing + blanks + overhead;

        var rush = input.IsRush ? subtotal * input.RushSurchargePct / 100m : 0m;
        var specialInk = hasSpecialInk ? inkTotal * input.SpecialInkSurchargePct / 100m : 0m;

        decimal LineTotal(decimal value) => input.RoundingMode == SilkRoundingMode.PerPieceFirst
            ? RoundingPolicy.Cash(value / q) * q
            : RoundingPolicy.Cash(value);

        var lines = new List<SilkCostLine>
        {
            new("screens", "تجهيز واسترجاع الشبلونات", true, LineTotal(screensTotal),
                $"جديد: {newScreens} شبلونة ({AmortizationLabel(input.AmortizationMode)}) + استرجاع {screenCount} × {Money(input.ReclaimCostPerScreen)}"),
            new("setup", "تجهيز وضبط الماكينة (Setup)", true, LineTotal(setupTotal),
                $"{Num(setupMinutes, 1)} دقيقة × {input.CrewSize} عمال × {Num(laborPerMinute, 2)} ج.م/دقيقة"),
            new("ink", "الأحبار والإضافات", false, LineTotal(inkTotal),
                $"إجمالي {Num(totalInkGrams, 1)} جم ({grossQty} قطعة × مساحة وتغطية وكثافة + {Num(input.FixedInkPerScreenG, 0)} جم/لون)"),
            new("printing_labor", "عمالة السحب والطباعة", false, LineTotal(printLabor),
                $"{Num(printMinutes, 1)} دقيقة ({grossQty} ÷ {Num(input.PiecesPerHour, 0)}/س) × {input.CrewSize} عمال"),
            new("machine", "تشغيل الماكينة والمجفف/الفلاش", false, LineTotal(printMachine),
                $"{Num(printMinutes, 1)} دقيقة × {Num(machinePerMinute, 2)} ج.م/دقيقة"),
            new("finishing", "الفحص والتطبيق والتعبئة", false, LineTotal(finishing),
                $"{q} قطعة × {Num(input.FinishingMinutesPerPiece, 2)} دقيقة × {Num(laborPerMinute, 2)} ج.م/دقيقة"),
            new("blanks", BlanksLabel(input.BlanksSource, customerBlankClaimQty), false, LineTotal(blanks),
                input.BlanksSource == SilkBlanksSource.Own
                    ? $"{grossQty} قطعة (شامل الهالك) × {Money(input.BlankUnitCost)} ج.م"
                    : $"أمانة عميل بدون تكلفة (سماحية {Num(input.CustomerBlankTolerancePct, 0)}% = {allowedCustomerSpoil} قطعة)"),
            new("overhead", "المصاريف غير المباشرة", false, LineTotal(overhead),
                input.OverheadMethod == SilkOverheadMethod.PercentOfLabor
                    ? $"{Num(input.OverheadRate, 0)}% من إجمالي العمالة"
                    : $"{q} قطعة × {Money(input.OverheadRate)} ج.م")
        };

        if (rush > 0m || specialInk > 0m)
        {
            lines.Add(new SilkCostLine("surcharges", "علاوات (استعجال / أحبار خاصة)", false,
                LineTotal(rush + specialInk),
                $"استعجال {(input.IsRush ? Num(input.RushSurchargePct, 0) : "0")}% + حبر خاص {(hasSpecialInk ? Num(input.SpecialInkSurchargePct, 0) : "0")}%"));
        }

        var fixedCost = lines.Where(l => l.IsFixed).Sum(l => l.Amount);
        var variableCost = lines.Where(l => !l.IsFixed).Sum(l => l.Amount);
        var totalCost = fixedCost + variableCost;

        var costPerGoodPiece = RoundingPolicy.Cash(totalCost / q);
        var setupCostPerPiece = RoundingPolicy.Cash(setupTotal / q);

        var sellingTotal = RoundingPolicy.Cash(input.SellingPricePerPiece * q);
        var profit = sellingTotal - totalCost;
        var marginPct = sellingTotal == 0m
            ? 0m
            : RoundingPolicy.Round(profit / sellingTotal * 100m, 2);

        // نقطة التعادل = الثابت ÷ (سعر القطعة − المتغير/قطعة)
        var variablePerPiece = variableCost / q;
        var contribution = input.SellingPricePerPiece - variablePerPiece;
        int? breakEven = contribution > 0m
            ? (int)Math.Ceiling(fixedCost / contribution)
            : null;

        return new SilkScreenEngineResult(q, grossQty, spoiledQty, fixedCost, variableCost, totalCost,
            costPerGoodPiece, setupCostPerPiece, customerBlankClaimQty, breakEven, sellingTotal, profit,
            marginPct, RoundingPolicy.Round(totalInkGrams, 1), lines, Array.Empty<SilkCostCurvePoint>());
    }

    private static void Validate(SilkScreenEngineInput input)
    {
        if (input.GoodQty <= 0)
            throw new DomainException("يجب أن تكون الكمية المطلوبة أكبر من صفر");
        if (input.DefectRatePct < 0m || input.DefectRatePct >= 100m)
            throw new DomainException("نسبة الهالك/العيوب يجب أن تكون بين ٠ وأقل من ١٠٠%");
        if (input.PiecesPerHour <= 0m)
            throw new DomainException("معدل إنتاج الماكينة (قطعة/ساعة) يجب أن يكون أكبر من صفر");
        if (input.LaborRatePerHour < 0m)
            throw new DomainException("معدل أجر العمالة بالساعة غير صالح");
        if (input.CrewSize <= 0)
            throw new DomainException("عدد أفراد الطاقم يجب أن يكون أكبر من صفر");
        if (input.Colors.Count == 0)
            throw new DomainException("يجب إضافة لون واحد على الأقل للتسعير");

        foreach (var c in input.Colors)
        {
            if (c.AreaCm2 <= 0m || c.CoveragePct < 0m || c.DepositGramsPerCm2 <= 0m)
                throw new DomainException($"بيانات المساحة أو التغطية أو الكثافة ناقصة أو غير صالحة للون ({c.Name})");
            if (c.InkPricePerKg < 0m)
                throw new DomainException($"سعر الحبر غير صالح للون ({c.Name})");
        }
    }

    private static decimal Divide(decimal value, int by) => by == 0 ? 0m : RoundingPolicy.Cash(value / by);

    private static string BlanksLabel(SilkBlanksSource source, int claimQty) =>
        source == SilkBlanksSource.Own
            ? "خامات التيشيرتات (ملك المصنع)"
            : claimQty > 0
                ? $"تيشيرتات عميل (أمانة - مطالبة هالك زائد {claimQty} قطعة)"
                : "تيشيرتات عميل (أمانة - كمية فقط)";

    private static string AmortizationLabel(SilkAmortizationMode mode) =>
        mode == SilkAmortizationMode.PlannedReuse ? "إعادة استخدام مخططة" : "على الأمر";

    private static string Num(decimal value, int decimals) =>
        Math.Round(value, decimals, MidpointRounding.AwayFromZero)
            .ToString("N" + decimals, System.Globalization.CultureInfo.InvariantCulture);

    private static string Money(decimal value) => Num(value, 2);
}
