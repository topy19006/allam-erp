using AllamErp.Domain.Common;

namespace AllamErp.Domain.Calculators;

/// <summary>تصنيف بنود التكلفة اللي بيتجمع عليها ربح القسم.</summary>
public enum CostBucket
{
    Materials = 1,
    Labour = 2,
    Expenses = 3,
    Waste = 4
}

/// <summary>
/// مدخلات تكلفة أمر سبليميشن. كل رقم فيها بإدخال من المستخدم — مفيش أي سعر أو نسبة ثابتة في الكود.
/// الوحدة متر طول قماش، وعرض الرول بالسنتيمتر.
/// </summary>
public sealed record SublimationCostInput(
    // طول القماش بالمتر — الكمية اللي بتتسلّم.
    decimal FabricMetres,
    // عرض الرول بالسنتيمتر.
    decimal RollWidthCm,
    // نسبة الهالك اللي بتتضاف على استهلاك الخامات.
    decimal WastePercent,
    // القماش بتاع العميل: سطر بصفر ومستبعد من التكلفة والفاتورة.
    bool FabricIsCustomerOwned,
    // سعر متر القماش — بيتحسب في التكلفة لما القماش بتاعنا، وبيتعرض كمقارنة لما يكون بتاع العميل.
    decimal FabricPricePerMetre,
    // سعر متر مربع ورق السبليميشن.
    decimal PaperPricePerSqm,
    // عرض رول الورق بالسنتيمتر — لو أضيق من القماش بيحتاج أكتر من متر ورق لكل متر قماش.
    decimal PaperWidthCm,
    // استهلاك الحبر بالمليلتر لكل متر مربع.
    decimal InkMlPerSqm,
    // سعر لتر الحبر.
    decimal InkPricePerLitre,
    // سعر متر مربع ورق الحماية.
    decimal ProtectivePaperPricePerSqm,
    // كهرباء المتر.
    decimal ElectricityCostPerMetre,
    // أجر العمالة للمتر.
    decimal LabourCostPerMetre,
    // قص وتجهيز للمتر.
    decimal CuttingPrepCostPerMetre,
    // صيانة للمتر.
    decimal MaintenanceCostPerMetre,
    // إيجار للمتر (أو نصيب المتر من الإيجار الشهري).
    decimal RentCostPerMetre,
    // الماكنة ملكنا ولا تطبيع.
    bool MachineOwned,
    // إهلاك المتر — بيتحسب لما الماكنة ملكنا.
    decimal DepreciationCostPerMetre,
    // تكلفة التطبيع للمتر — بيتحسب لما الماكنة مش ملكنا.
    decimal OutsourceCostPerMetre,
    // سعر بيع المتر.
    decimal SalePricePerMetre);

/// <summary>بند واحد في ورقة التكلفة، بيتعرض على الشاشة لوحده.</summary>
public sealed record SublimationCostLineResult(
    string Key,
    string Label,
    CostBucket Bucket,
    decimal PerMetre,
    decimal Total,
    string Basis,
    bool IsExcluded = false);

public sealed record SublimationCostResult(
    IReadOnlyList<SublimationCostLineResult> Lines,
    decimal BillableMetres,
    decimal ConsumedMetres,
    decimal WasteMetres,
    decimal MaterialsCost,
    decimal LabourCost,
    decimal ExpensesCost,
    decimal WasteCost,
    decimal FabricCost,
    decimal TotalCost,
    decimal CostPerMetre,
    decimal Revenue,
    decimal Profit,
    decimal MarginPct,
    // تكلفة الأمر لو القماش كان بتاعنا، والفرق بين التكلفتين للمقارنة على الشاشة.
    decimal CostIfFabricOwned,
    decimal FabricOwnedDelta);

/// <summary>
/// محرك تكلفة السبليميشن: كل الحساب المالي للقسم بيمر من هنا، ومفيش أي رقم ثابت في الكود.
/// الخامات بتتحسب على المتر المستهلك (المتر المطلوب + الهالك)، والعمالة والمصاريف على المتر المسلَّم.
/// </summary>
public static class SublimationCosting
{
    public const string PaperKey = "paper";
    public const string InkKey = "ink";
    public const string ProtectiveKey = "protective";
    public const string FabricKey = "fabric";
    public const string ElectricityKey = "electricity";
    public const string LabourKey = "labour";
    public const string CuttingKey = "cutting";
    public const string MaintenanceKey = "maintenance";
    public const string RentKey = "rent";
    public const string DepreciationKey = "depreciation";
    public const string OutsourceKey = "outsource";
    public const string WasteKey = "waste";

    public static SublimationCostResult Calculate(SublimationCostInput input)
    {
        if (input.FabricMetres <= 0m)
            throw new DomainException("طول القماش بالمتر لازم يكون أكبر من صفر");
        if (input.RollWidthCm <= 0m)
            throw new DomainException("عرض الرول بالسنتيمتر لازم يكون أكبر من صفر");
        if (input.WastePercent < 0m || input.WastePercent > 100m)
            throw new DomainException("نسبة الهالك لازم تكون بين 0 و100");
        if (input.PaperWidthCm < 0m || input.PaperPricePerSqm < 0m || input.InkMlPerSqm < 0m
            || input.InkPricePerLitre < 0m || input.ProtectivePaperPricePerSqm < 0m)
            throw new DomainException("مدخلات الخامات مالهاش قيمة سالبة");
        if (input.ElectricityCostPerMetre < 0m || input.LabourCostPerMetre < 0m || input.CuttingPrepCostPerMetre < 0m
            || input.MaintenanceCostPerMetre < 0m || input.RentCostPerMetre < 0m
            || input.DepreciationCostPerMetre < 0m || input.OutsourceCostPerMetre < 0m
            || input.FabricPricePerMetre < 0m || input.SalePricePerMetre < 0m)
            throw new DomainException("مدخلات التكلفة والسعر مالهاش قيمة سالبة");

        var metres = RoundingPolicy.Quantity(input.FabricMetres);
        var wasteMetres = RoundingPolicy.Quantity(metres * input.WastePercent / 100m);
        var consumedMetres = RoundingPolicy.Quantity(metres + wasteMetres);
        var areaSqmPerMetre = input.RollWidthCm / 100m;

        // الورق: لو رول الورق أضيق من القماش، كل متر قماش بياخد أكتر من متر ورق.
        var paperMetresPerFabricMetre = input.PaperWidthCm <= 0m
            ? 0m
            : Math.Max(1m, Math.Ceiling(input.RollWidthCm / input.PaperWidthCm));
        var paperPerMetre = RoundingPolicy.Money(paperMetresPerFabricMetre * (input.PaperWidthCm / 100m)
                                                 * input.PaperPricePerSqm);
        var inkPerMetre = RoundingPolicy.Money(areaSqmPerMetre * input.InkMlPerSqm / 1000m * input.InkPricePerLitre);
        var protectivePerMetre = RoundingPolicy.Money(areaSqmPerMetre * input.ProtectivePaperPricePerSqm);

        var fabricIncluded = !input.FabricIsCustomerOwned;
        var fabricPerMetre = RoundingPolicy.Money(input.FabricPricePerMetre);

        var machinePerMetre = input.MachineOwned
            ? RoundingPolicy.Money(input.DepreciationCostPerMetre)
            : RoundingPolicy.Money(input.OutsourceCostPerMetre);

        // الخامات بتتحسب على المتر المسلَّم، والمتر الهالك ليه سطر لوحده تحت.
        // قبل كده كانت بتتحسب على المتر المستهلك (اللي فيه الهالك) والهالك بيتزود تاني،
        // فكل أمر كان بيتحمّل الهالك مرتين — ٤٫٢٪ زيادة في التكلفة عند هالك ٥٪.
        var lines = new List<SublimationCostLineResult>
        {
            new(PaperKey, "ورق سبليميشن", CostBucket.Materials, paperPerMetre,
                RoundingPolicy.Money(paperPerMetre * metres), "للمتر المسلَّم + الهالك تحت"),
            new(InkKey, "حبر", CostBucket.Materials, inkPerMetre,
                RoundingPolicy.Money(inkPerMetre * metres), "للمتر المسلَّم + الهالك تحت"),
            new(ProtectiveKey, "ورق حماية", CostBucket.Materials, protectivePerMetre,
                RoundingPolicy.Money(protectivePerMetre * metres), "للمتر المسلَّم + الهالك تحت"),
            new(FabricKey, fabricIncluded ? "قماش (بتاعنا)" : "قماش العميل — مستبعد",
                CostBucket.Materials, fabricPerMetre,
                fabricIncluded ? RoundingPolicy.Money(fabricPerMetre * metres) : 0m,
                fabricIncluded ? "للمتر المسلَّم + الهالك تحت" : "مستبعد من التكلفة والفاتورة",
                IsExcluded: !fabricIncluded),
            new(LabourKey, "عمالة", CostBucket.Labour, RoundingPolicy.Money(input.LabourCostPerMetre),
                RoundingPolicy.Money(input.LabourCostPerMetre * metres), "للمتر المسلَّم"),
            new(CuttingKey, "قص وتجهيز", CostBucket.Labour, RoundingPolicy.Money(input.CuttingPrepCostPerMetre),
                RoundingPolicy.Money(input.CuttingPrepCostPerMetre * metres), "للمتر المسلَّم"),
            new(ElectricityKey, "كهرباء", CostBucket.Expenses, RoundingPolicy.Money(input.ElectricityCostPerMetre),
                RoundingPolicy.Money(input.ElectricityCostPerMetre * metres), "للمتر المسلَّم"),
            new(MaintenanceKey, "صيانة", CostBucket.Expenses, RoundingPolicy.Money(input.MaintenanceCostPerMetre),
                RoundingPolicy.Money(input.MaintenanceCostPerMetre * metres), "للمتر المسلَّم"),
            new(RentKey, "إيجار", CostBucket.Expenses, RoundingPolicy.Money(input.RentCostPerMetre),
                RoundingPolicy.Money(input.RentCostPerMetre * metres), "للمتر المسلَّم"),
            input.MachineOwned
                ? new SublimationCostLineResult(DepreciationKey, "إهلاك الماكنة", CostBucket.Expenses, machinePerMetre,
                    RoundingPolicy.Money(machinePerMetre * metres), "للمتر المسلَّم")
                : new SublimationCostLineResult(OutsourceKey, "تطبيع (ماكنة غيرنا)", CostBucket.Expenses, machinePerMetre,
                    RoundingPolicy.Money(machinePerMetre * metres), "للمتر المسلَّم")
        };

        // الهالك: خامات المتر المستهلك × المتر الهالك. القماش بتاع العميل مش على حسابنا.
        var wasteablePerMetre = paperPerMetre + inkPerMetre + protectivePerMetre
                                + (fabricIncluded ? fabricPerMetre : 0m);
        var wasteCost = RoundingPolicy.Money(wasteablePerMetre * wasteMetres);
        lines.Add(new SublimationCostLineResult(WasteKey, "هالك", CostBucket.Waste,
            RoundingPolicy.Money(wasteablePerMetre), wasteCost, "خامات المتر الهالك"));

        var materials = RoundingPolicy.Money(lines.Where(l => l.Bucket == CostBucket.Materials).Sum(l => l.Total));
        var labour = RoundingPolicy.Money(lines.Where(l => l.Bucket == CostBucket.Labour).Sum(l => l.Total));
        var expenses = RoundingPolicy.Money(lines.Where(l => l.Bucket == CostBucket.Expenses).Sum(l => l.Total));
        var fabricCost = RoundingPolicy.Money(fabricIncluded ? fabricPerMetre * consumedMetres : 0m);
        var total = RoundingPolicy.Money(materials + labour + expenses + wasteCost);

        var revenue = RoundingPolicy.Money(input.SalePricePerMetre * metres);
        var profit = RoundingPolicy.Money(revenue - total);
        // أمر ليه تكلفة ومفيش إيراد = خسارة كاملة، زي السلك سكرين — مش «هامش ٠٪».
        var margin = revenue > 0m
            ? RoundingPolicy.Percent(profit / revenue * 100m)
            : total > 0m ? -100m : 0m;

        // «التكلفة لو القماش كان بتاعنا» بتتضاف لما القماش بتاع العميل بس؛ لما القماش بتاعنا
        // التكلفة أصلاً فيه، وكانت بتتحسب عليه تاني (ضعف تمن القماش في الرقم ده).
        var fabricOwnedTotal = fabricIncluded
            ? total
            : RoundingPolicy.Money(total + fabricPerMetre * consumedMetres);
        // الفرق = تمن القماش المستهلك. الشاشة بتقوله بالناقص لما القماش بتاعنا
        // («كانت التكلفة نزلت كذا») وبالزيادة لما يكون بتاع العميل.
        var delta = RoundingPolicy.Money(fabricPerMetre * consumedMetres);

        return new SublimationCostResult(
            lines, metres, consumedMetres, wasteMetres,
            materials, labour, expenses, wasteCost, fabricCost, total,
            RoundingPolicy.Money(total / metres),
            revenue, profit, margin, fabricOwnedTotal, delta);
    }
}
