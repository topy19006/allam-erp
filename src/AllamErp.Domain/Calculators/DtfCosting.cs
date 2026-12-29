using AllamErp.Domain.Common;

namespace AllamErp.Domain.Calculators;

/// <summary>بنود تكلفة أمر DTF — البند اللي بيتعرض في ورقة التكلفة وبيتجمّع في أرباح القسم.</summary>
public static class DtfCostCategory
{
    public const string Film = "film";
    public const string InkCmyk = "ink_cmyk";
    public const string InkWhite = "ink_white";
    public const string Powder = "powder";
    public const string Labour = "labour";
    public const string Electricity = "electricity";
    public const string Maintenance = "maintenance";
    public const string Machine = "machine";
    public const string Rent = "rent";
    public const string Waste = "waste";
    /// <summary>صرف خامات فعلي من مخزن القسم (سند صرف مرحّل) — بيدخل في مواد الأمر.</summary>
    public const string MaterialIssue = "material_issue";
    /// <summary>القطعة نفسها لما تكون بتاعتنا (مش أمانة عميل) — بتدخل في مواد الأمر.</summary>
    public const string Blank = "blank";

    public static readonly string[] Materials = { Film, InkCmyk, InkWhite, Powder, Blank };
    public static readonly string[] Expenses = { Electricity, Maintenance, Machine, Rent };

    public static string Label(string category) => category switch
    {
        Film => "فيلم",
        InkCmyk => "حبر ألوان (CMYK)",
        InkWhite => "حبر أبيض",
        Powder => "بودر",
        Labour => "عمالة",
        Electricity => "كهرباء",
        Maintenance => "صيانة",
        Machine => "إهلاك أو تطبيع",
        Rent => "إيجار",
        Waste => "هالك",
        MaterialIssue => "صرف خامات فعلي",
        Blank => "القطعة/القماش (بتاعنا)",
        _ => category
    };
}

/// <summary>
/// مدخلات محرك تكلفة DTF. كل رقم هنا جاي من إعدادات القسم أو بيانات الطابعة/الخامة/الأمر —
/// مفيش أي رقم ثابت في الكود، والمحرك بيرفض يشتغل لو رقم أساسي ناقص.
/// </summary>
public sealed record DtfCostInput(
    decimal NetFilmLengthM,
    decimal FilmAreaUsedM2,
    decimal PrintedAreaM2,
    int SheetsCount,
    int TotalTransfers,
    decimal DefectRatePct,
    decimal FilmPricePerM,
    decimal CmykPricePerMl,
    decimal WhitePricePerMl,
    decimal PowderPricePerG,
    decimal CmykMlPerM2,
    decimal WhiteMlPerM2,
    decimal PowderGPerM2,
    decimal InkLossPct,
    decimal PowderLossPct,
    bool PowderOnFilmArea,
    bool WhiteInkEnabled,
    decimal WhiteCoveragePct,
    decimal SpeedM2Hr,
    decimal PrinterElectricityPerHour,
    decimal PrinterMaintenancePerHour,
    decimal PrinterDepreciationPerHour,
    decimal OutsourcePerHour,
    bool MachineOwned,
    decimal RentPerHour,
    decimal OvenCostPerHour,
    decimal HandlingMinPerSheet,
    decimal HandlingMinPerPiece,
    decimal LaborRatePerHour,
    bool IncludePressing,
    decimal PressSecondsPerPiece,
    decimal PressCostPerHour,
    decimal WastePercent,
    decimal SellingPriceTotal,
    bool BlanksAreOurs = false,
    decimal BlankUnitCost = 0m);

public sealed record DtfCostLine(string Category, string Label, string Basis, decimal Amount, bool IsFixed);

/// <summary>نتيجة تكلفة الأمر كاملة — الورقة بتتعرض من هنا، ومفيش حساب في الشاشة.</summary>
public sealed record DtfCostResult(
    IReadOnlyList<DtfCostLine> Lines,
    decimal MaterialsCost,
    decimal LabourCost,
    decimal ExpensesCost,
    decimal WasteCost,
    decimal FixedCost,
    decimal VariableCost,
    decimal TotalCost,
    decimal CostPerTransfer,
    decimal CostPerMeter,
    decimal CostPerCm2,
    decimal GrossFilmLengthM,
    decimal GrossPrintedAreaM2,
    decimal CmykMl,
    decimal WhiteMl,
    decimal PowderG,
    decimal PrintMinutes,
    decimal PressMinutes,
    decimal Revenue,
    decimal Profit,
    decimal MarginPct,
    bool IsLoss,
    bool IsLowMargin,
    decimal PricePerTransfer,
    decimal VariablePerTransfer,
    /// <summary>أقل كمية تغطي التكاليف. null يعني السعر مش بيغطي التكلفة المتغيرة — مفيش تعادل.</summary>
    int? BreakEvenQty,
    /// <summary>أقل سعر للقطعة عند الكمية الحالية (هامش صفر).</summary>
    decimal MinimumPricePerTransfer,
    decimal MinimumPriceTotal,
    /// <summary>نسبة العيوب المطبقة فعلًا (من إعدادات القسم) — صفر يعني مفيش نسبة داخلة التكلفة.</summary>
    decimal DefectRatePct = 0m,
    /// <summary>اللي نسبة العيوب زوّدته فوق خامات الأمر الصافية — بيظهر على الشاشة، مش مستخبي في الأرقام.</summary>
    decimal DefectExtraCost = 0m);

/// <summary>
/// محرك تكلفة DTF — منقول من `costEngine.ts` في المشروع القديم بنفس المعادلات:
/// الطول الإجمالي = الصافي ÷ (١ − نسبة العيوب)، والحبر والبودر على المساحة المطبوعة مع فقد مسجل،
/// وتكلفة التشغيل بالساعة من كهرباء وصيانة وإهلاك (أو تطبيع) وإيجار.
/// الجديد: كل بند بيتعرض لوحده (فيلم · حبر · بودر · عمالة · كهرباء · صيانة · إهلاك/تطبيع · إيجار · هالك)،
/// والهامش بيتحسب من سعر البيع (هامش حقيقي على البيع مش زيادة على التكلفة).
/// </summary>
public static class DtfCosting
{
    /// <summary>حد الهامش الضعيف — أقل من ٢٠٪ زي باقي الأقسام.</summary>
    public const decimal LowMarginThresholdPct = 20m;

    public static DtfCostResult Calculate(DtfCostInput input)
    {
        if (input.TotalTransfers <= 0) throw new DomainException("عدد القطع لازم يكون أكبر من صفر.");
        if (input.NetFilmLengthM <= 0m) throw new DomainException("طول الفيلم لازم يكون أكبر من صفر.");
        if (input.SpeedM2Hr <= 0m) throw new DomainException("سرعة الطابعة (م²/ساعة) لازم تكون أكبر من صفر.");
        if (input.DefectRatePct < 0m || input.DefectRatePct >= 100m)
            throw new DomainException("نسبة العيوب لازم تكون بين صفر وأقل من ١٠٠٪.");
        if (input.WastePercent < 0m) throw new DomainException("نسبة الهالك لا تكون سالبة.");
        if (input.WhiteCoveragePct < 0m || input.WhiteCoveragePct > 100m)
            throw new DomainException("تغطية الحبر الأبيض لازم تكون بين صفر و١٠٠٪.");
        // سعر سالب أو تكلفة سالبة مش «خصم» — دي غلطة إدخال، والورقة كلها بتبقى غلط لو عدّت.
        if (input.SellingPriceTotal < 0m)
            throw new DomainException("سعر البيع مالهوش قيمة سالبة.");
        if (input.FilmPricePerM < 0m || input.CmykPricePerMl < 0m || input.WhitePricePerMl < 0m
            || input.PowderPricePerG < 0m || input.CmykMlPerM2 < 0m || input.WhiteMlPerM2 < 0m
            || input.PowderGPerM2 < 0m || input.InkLossPct < 0m || input.PowderLossPct < 0m
            || input.PrinterElectricityPerHour < 0m || input.PrinterMaintenancePerHour < 0m
            || input.PrinterDepreciationPerHour < 0m || input.OutsourcePerHour < 0m
            || input.RentPerHour < 0m || input.OvenCostPerHour < 0m || input.LaborRatePerHour < 0m
            || input.BlankUnitCost < 0m)
            throw new DomainException("مدخلات التكلفة مالهاش قيمة سالبة.");

        var grossFactor = 1m / (1m - input.DefectRatePct / 100m);
        var grossFilmLengthM = input.NetFilmLengthM * grossFactor;
        var grossPrintedAreaM2 = input.PrintedAreaM2 * grossFactor;
        var grossFilmAreaM2 = input.FilmAreaUsedM2 * grossFactor;

        var inkLossFactor = 1m + input.InkLossPct / 100m;
        var powderLossFactor = 1m + input.PowderLossPct / 100m;

        // ١. الفيلم: الطول الإجمالي × سعر المتر.
        var filmCost = Round(grossFilmLengthM * input.FilmPricePerM);

        // ٢. حبر الألوان: المساحة المطبوعة × استهلاك المتر × فقد الحبر.
        var cmykMl = grossPrintedAreaM2 * input.CmykMlPerM2 * inkLossFactor;
        var cmykCost = Round(cmykMl * input.CmykPricePerMl);

        // ٣. الحبر الأبيض: المساحة المطبوعة × نسبة التغطية × استهلاك المتر × الفقد.
        var whiteCoverage = input.WhiteInkEnabled ? input.WhiteCoveragePct / 100m : 0m;
        var whiteMl = grossPrintedAreaM2 * whiteCoverage * input.WhiteMlPerM2 * inkLossFactor;
        var whiteCost = Round(whiteMl * input.WhitePricePerMl);

        // ٤. البودر: على مساحة المطبوع أو مساحة الفيلم حسب الإعداد، مع فقد البودر.
        var powderBasisM2 = input.PowderOnFilmArea ? grossFilmAreaM2 : grossPrintedAreaM2;
        var powderG = powderBasisM2 * input.PowderGPerM2 * powderLossFactor;
        var powderCost = Round(powderG * input.PowderPricePerG);

        // ٤-ب. القطعة نفسها لما تكون بتاعتنا: بتتحسب في المواد، وأمانة العميل بتتحسب صفر.
        var blankCost = input.BlanksAreOurs
            ? Round(input.BlankUnitCost * input.TotalTransfers)
            : 0m;

        // ٥. الهالك المدخل: نسبة على خامات الأمر (فيلم + حبر + بودر).
        var wasteCost = Round((filmCost + cmykCost + whiteCost + powderCost) * input.WastePercent / 100m);

        // ٦. زمن الطباعة بالساعات من مساحة الفيلم ÷ سرعة الطابعة.
        var printHours = grossFilmAreaM2 / input.SpeedM2Hr;
        var printMinutes = printHours * 60m;

        var electricityCost = Round(printHours * input.PrinterElectricityPerHour);
        var maintenanceCost = Round(printHours * input.PrinterMaintenancePerHour);
        var machineCost = Round(printHours *
            (input.MachineOwned ? input.PrinterDepreciationPerHour : input.OutsourcePerHour));
        var rentCost = Round(printHours * input.RentPerHour);

        // ٧. العمالة: مناولة الشيتات (ثابتة على الأمر) + مناولة القطع (بتزيد مع عدد القطع).
        var setupMinutes = input.SheetsCount * input.HandlingMinPerSheet;
        var handlingMinutes = setupMinutes + input.TotalTransfers * input.HandlingMinPerPiece;
        var labourCost = Round(handlingMinutes / 60m * input.LaborRatePerHour);
        // الجزء الثابت من العمالة بس هو اللي بيتغطى من فرق السعر في نقطة التعادل،
        // مش العمالة كلها: مناولة القطع بتزيد مع كل قطعة.
        var labourFixedCost = Round(setupMinutes / 60m * input.LaborRatePerHour);

        // ٨. الكبس (اختياري) والفرن: الفرن بيمشي مع زمن الطباعة، والكبس بعدد القطع.
        var ovenCost = Round(printHours * input.OvenCostPerHour);
        decimal pressCost = 0m;
        decimal pressLabour = 0m;
        decimal pressMinutes = 0m;
        if (input.IncludePressing)
        {
            var grossPieces = Math.Ceiling(input.TotalTransfers * grossFactor);
            pressMinutes = grossPieces * input.PressSecondsPerPiece / 60m;
            pressCost = Round(pressMinutes / 60m * input.PressCostPerHour);
            pressLabour = Round(pressMinutes / 60m * input.LaborRatePerHour);
            labourCost += pressLabour;
        }

        // الكهرباء = الطابعة + الفرن (لو الفرن ليه سعر ساعة مسجل).
        // المكبس ليه سطر لوحده تحت، فمش بنزوّده هنا تاني — كان بيتعرض في الورقة
        // ومن غير ما يدخل الإجمالي، فبقى داخل في المصاريف بسطر واحد.
        electricityCost += ovenCost;

        var lines = new List<DtfCostLine>
        {
            new(DtfCostCategory.Film, DtfCostCategory.Label(DtfCostCategory.Film),
                $"{grossFilmLengthM:0.###} م × {input.FilmPricePerM:0.##} ج.م/م", filmCost, false),
            new(DtfCostCategory.InkCmyk, DtfCostCategory.Label(DtfCostCategory.InkCmyk),
                $"{cmykMl:0.#} مل × {input.CmykPricePerMl:0.####} ج.م/مل", cmykCost, false),
            new(DtfCostCategory.InkWhite, DtfCostCategory.Label(DtfCostCategory.InkWhite),
                input.WhiteInkEnabled
                    ? $"{whiteMl:0.#} مل × {input.WhitePricePerMl:0.####} ج.م/مل (تغطية {input.WhiteCoveragePct:0.#}٪)"
                    : "الحبر الأبيض مقفول على الأمر",
                whiteCost, false),
            new(DtfCostCategory.Powder, DtfCostCategory.Label(DtfCostCategory.Powder),
                $"{powderG:0.#} جم × {input.PowderPricePerG:0.####} ج.م/جم", powderCost, false),
            new(DtfCostCategory.Blank, DtfCostCategory.Label(DtfCostCategory.Blank),
                input.BlanksAreOurs
                    ? $"{input.TotalTransfers} قطعة × {input.BlankUnitCost:0.##} ج.م"
                    : "القطع أمانة عميل — مفيش تكلفة خامة علينا",
                blankCost, false),
            new(DtfCostCategory.Waste, DtfCostCategory.Label(DtfCostCategory.Waste),
                $"{input.WastePercent:0.##}٪ من خامات الأمر", wasteCost, false),
            new(DtfCostCategory.Labour, DtfCostCategory.Label(DtfCostCategory.Labour),
                input.IncludePressing
                    ? $"{handlingMinutes:0.#} د مناولة + {pressMinutes:0.#} د كبس × {input.LaborRatePerHour:0.##} ج.م/س"
                    : $"{handlingMinutes:0.#} دقيقة مناولة × {input.LaborRatePerHour:0.##} ج.م/ساعة",
                labourCost, false),
            new(DtfCostCategory.Electricity, DtfCostCategory.Label(DtfCostCategory.Electricity),
                $"{printHours:0.###} ساعة × {input.PrinterElectricityPerHour:0.##} ج.م/س", electricityCost, false),
            new(DtfCostCategory.Maintenance, DtfCostCategory.Label(DtfCostCategory.Maintenance),
                $"{printHours:0.###} ساعة × {input.PrinterMaintenancePerHour:0.##} ج.م/س", maintenanceCost, false),
            new(DtfCostCategory.Machine, input.MachineOwned ? "إهلاك الطابعة" : "تطبيع (تشغيل عند الغير)",
                $"{printHours:0.###} ساعة × {(input.MachineOwned ? input.PrinterDepreciationPerHour : input.OutsourcePerHour):0.##} ج.م/س",
                machineCost, false),
            new(DtfCostCategory.Rent, DtfCostCategory.Label(DtfCostCategory.Rent),
                $"{printHours:0.###} ساعة × {input.RentPerHour:0.##} ج.م/س", rentCost, false)
        };

        if (input.IncludePressing && pressCost > 0m)
        {
            lines.Add(new DtfCostLine(DtfCostCategory.Electricity, "كهرباء المكبس",
                $"{pressMinutes:0.#} دقيقة × {input.PressCostPerHour:0.##} ج.م/س", pressCost, false));
        }

        var materials = filmCost + cmykCost + whiteCost + powderCost + blankCost;
        var labour = labourCost;
        var expenses = electricityCost + pressCost + maintenanceCost + machineCost + rentCost;
        var waste = wasteCost;
        var totalCost = materials + labour + expenses + waste;

        // الثابت الحقيقي = اللي مش بيتغير لما الكمية تتغير. في DTF كله بيتحرك مع مساحة الفيلم
        // والقطع، إلا مناولة الشيتات — عشان كده نقطة التعادل كانت بتطلع ٣ قطع لأمر ٤٠ قطعة،
        // و١٤٥٦٩ قطعة لأمر ١٠٠ ألف. دلوقتي الثابت هو مناولة الشيتات بس.
        var fixedCost = labourFixedCost;
        var variableCost = totalCost - fixedCost;

        var costPerTransfer = Round(totalCost / input.TotalTransfers);
        var costPerMeter = grossFilmLengthM > 0m ? Round(totalCost / grossFilmLengthM) : 0m;
        var totalCm2 = grossPrintedAreaM2 * 10000m;
        var costPerCm2 = totalCm2 > 0m ? Round(totalCost / totalCm2, 6) : 0m;

        var revenue = Round(input.SellingPriceTotal);
        var profit = Round(revenue - totalCost);
        // أمر ليه تكلفة ومفيش إيراد = خسارة كاملة (‎-١٠٠٪) زي باقي الأقسام، مش «هامش ٠٪».
        var marginPct = revenue > 0m
            ? Round((revenue - totalCost) / revenue * 100m, 2)
            : totalCost > 0m ? -100m : 0m;

        var pricePerTransfer = Round(revenue / input.TotalTransfers);
        var variablePerTransfer = Round(variableCost / input.TotalTransfers);

        // التعادل: الكمية اللي بعدها التكلفة الثابتة بتتغطى من فرق (السعر − التكلفة المتغيرة).
        int? breakEvenQty = null;
        var contribution = pricePerTransfer - variablePerTransfer;
        if (contribution > 0m)
        {
            var qty = Math.Ceiling(fixedCost / contribution);
            breakEvenQty = qty > int.MaxValue ? int.MaxValue : (int)qty;
        }
        else if (fixedCost <= 0m)
        {
            breakEvenQty = 0;
        }

        var minimumPricePerTransfer = Round(totalCost / input.TotalTransfers);

        // العيوب بتزوّد كميات الفيلم والحبر والبودر. الرقم اللي بتزوّده بيتحسب هنا
        // وبيطلع مع النتيجة عشان الشاشة تقوله؛ الهالك اللي المستخدم بيكتبه سطر تاني لوحده.
        var defectExtraCost = 0m;
        if (input.DefectRatePct > 0m)
        {
            var netFilm = Round(input.NetFilmLengthM * input.FilmPricePerM);
            var netCmyk = Round(input.PrintedAreaM2 * input.CmykMlPerM2 * inkLossFactor * input.CmykPricePerMl);
            var netWhite = Round(input.PrintedAreaM2 *
                (input.WhiteInkEnabled ? input.WhiteCoveragePct / 100m : 0m) *
                input.WhiteMlPerM2 * inkLossFactor * input.WhitePricePerMl);
            var netPowderBasis = input.PowderOnFilmArea ? input.FilmAreaUsedM2 : input.PrintedAreaM2;
            var netPowder = Round(netPowderBasis * input.PowderGPerM2 * powderLossFactor * input.PowderPricePerG);
            defectExtraCost = Round(filmCost + cmykCost + whiteCost + powderCost
                                    - (netFilm + netCmyk + netWhite + netPowder));
        }

        return new DtfCostResult(lines, materials, labour, expenses, waste, fixedCost, variableCost,
            totalCost, costPerTransfer, costPerMeter, costPerCm2, Round(grossFilmLengthM, 4),
            Round(grossPrintedAreaM2, 4), Round(cmykMl, 2), Round(whiteMl, 2), Round(powderG, 2),
            Round(printMinutes, 2), Round(pressMinutes, 2), revenue, profit, marginPct,
            profit < 0m, revenue > 0m && marginPct < LowMarginThresholdPct,
            pricePerTransfer, variablePerTransfer, breakEvenQty, minimumPricePerTransfer, totalCost,
            input.DefectRatePct, defectExtraCost);
    }

    /// <summary>
    /// تقريب جوه الحساب ٤ خانات (نفس Money اللي القيود والفواتير بتستخدمه)، و٢ خانة للعرض بس.
    /// كان بيقرّب ٢ هنا، فورقة التكلفة كانت تفرق عن القيد بالقرش.
    /// </summary>
    private static decimal Round(decimal value) => RoundingPolicy.Money(value);

    private static decimal Round(decimal value, int decimals) => RoundingPolicy.Round(value, decimals);
}
