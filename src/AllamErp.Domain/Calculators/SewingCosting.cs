using System.Globalization;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;

namespace AllamErp.Domain.Calculators;

/// <summary>
/// بنود ورقة تكلفة الخياطة. دي <b>مفاتيح</b> بنود (زي «أجور المرحلة» أو «المكن»)،
/// مش قيم — مفيش سعر ولا نسبة ولا كمية ثابتة هنا؛ كلها بتدخل من شاشة الأمر.
/// </summary>
public static class SewingCostCategories
{
    /// <summary>القماش — داخل في التكلفة في «لحسابي» بس، ومستبعد في CMT (قماش العميل).</summary>
    public const string Fabric = "fabric";

    /// <summary>أجر مرحلة (قص · خياطة · تشطيب …) — سطر لكل مرحلة باسمها.</summary>
    public const string Stage = "stage";

    /// <summary>المكن: إهلاك لو ملكنا، أو سعر التطبيع لو عند الغير.</summary>
    public const string Machine = "machine";

    /// <summary>الهالك: النسبة اللي المستخدم كتبها × (القماش + الأجور + المكن).</summary>
    public const string Waste = "waste";

    /// <summary>أي مصروف تاني على الأمر (خيط · أزرار · تعبئة · نقل …).</summary>
    public const string Other = "other";

    public static string Label(string? category) => Departments.Normalize(category) switch
    {
        Fabric => "قماش",
        Stage => "أجور مرحلة",
        Machine => "مكن",
        Waste => "هالك",
        Other => "مصاريف تانية",
        _ => "بند"
    };
}

/// <summary>
/// مرحلة على أمر خياطة: الكمية اللي بتتعدي عليها، وسعر المصنعية للقطعة (اللي بيتحاسب عليه العميل)،
/// وأجر العامل للقطعة (اللي بيتدفع)، والوقت المعياري للقطعة بالدقايق.
/// كل رقم من دول مدخل من الشاشة — مفيش واحد منهم ثابت في الكود.
/// </summary>
public sealed record SewingStageInput(
    string StageName,
    int Qty,
    decimal FeePerPiece,
    decimal WagePerPiece,
    decimal MinutesPerPiece);

/// <summary>سطر مرحلة بعد الحساب — بيفضل ظاهر على الشاشة والورقة.</summary>
public sealed record SewingStageCost(
    string StageName,
    int Qty,
    decimal Fee,
    decimal Wage,
    decimal Minutes);

/// <summary>سطر في ورقة تكلفة الأمر. <see cref="Qty"/> كمية البند (قطع/ساعات/دقايق) و<see cref="Amount"/> فلوس.</summary>
public sealed record SewingCostLine(string Category, string Label, string Description, decimal Qty, decimal Amount);

/// <summary>مدخلات حساب أمر الخياطة — كلها من الشاشة، ومفيش قيمة افتراضية محسوبة هنا.</summary>
public sealed record SewingCostingInput(
    OperationMode Mode,
    int Qty,
    decimal SalePricePerPiece,
    decimal TargetMarginPct,
    bool MachineOwned,
    decimal WastePercent,
    decimal MachineRatePerHour,
    decimal MachineMinutes,
    decimal FabricCost,
    decimal OtherCost,
    IReadOnlyList<SewingStageInput> Stages);

/// <summary>نتيجة حساب الأمر: إيراد · تكلفة بالبنود · ربح · هامش · تكلفة وسعر القطعة.</summary>
public sealed record SewingCostingResult(
    OperationMode Mode,
    string ModeLabel,
    bool FabricInCost,
    bool GoodsOwnedByUs,
    int Qty,
    decimal Revenue,
    decimal Fabric,
    decimal Labour,
    decimal Machine,
    decimal Waste,
    decimal Other,
    decimal TotalCost,
    decimal Profit,
    decimal MarginPct,
    decimal UnitCost,
    decimal UnitRevenue,
    decimal TotalMinutes,
    decimal SuggestedPricePerPiece,
    IReadOnlyList<SewingStageCost> StageCosts,
    IReadOnlyList<SewingCostLine> Lines);

/// <summary>
/// خطوة في جدول الربحية: نسبة الربح، والسعر المطلوب للقطعة عند النسبة دي، وإجمالي الأمر وربحه.
/// <see cref="IsTheoretical"/> بتتحط عند ١٠٠٪ — عندها السعر بيقرب من المالانهاية (قسمة على صفر)،
/// فبنعرضها كحد نظري من غير رقم بدل ما نقسم على صفر.
/// </summary>
public sealed record SewingMarginStep(int MarginPct, decimal UnitCost, decimal PricePerPiece,
    decimal OrderRevenue, decimal OrderProfit, bool IsTheoretical);

/// <summary>
/// حساب أمر الخياطة (CMT أو لحسابي) من مدخلات الشاشة بالحرف:
/// <list type="bullet">
/// <item>القماش داخل في التكلفة في «لحسابي» بس — في CMT قماش العميل، فالسطر بيظهر بصفر.</item>
/// <item>الإيراد: في «لحسابي» سعر البيع، وفي CMT مجموع مصنعية المراحل.</item>
/// <item>الهالك = النسبة اللي كتبها المستخدم × (القماش + الأجور + المكن). نسبة صفر = هالك صفر.</item>
/// <item>الفلوس بتتقرب مرة واحدة في السطر (<see cref="RoundingPolicy.Money"/>)، والهامش على سعر البيع.</item>
/// </list>
/// </summary>
public static class SewingCosting
{
    public static SewingCostingResult Compute(SewingCostingInput input)
    {
        var qty = input.Qty < 0 ? 0 : input.Qty;
        var fabricInCost = OperationModes.MaterialsInCost(input.Mode);
        var revenueIsSale = OperationModes.RevenueIsSalePrice(input.Mode);

        var stageCosts = new List<SewingStageCost>();
        var lines = new List<SewingCostLine>();

        // ١) المراحل: كل مرحلة سطر لوحده، والتقريب مرة واحدة في السطر.
        foreach (var stage in input.Stages)
        {
            var stageQty = stage.Qty > 0 ? stage.Qty : qty;
            var fee = RoundingPolicy.Money(stageQty * stage.FeePerPiece);
            var wage = RoundingPolicy.Money(stageQty * stage.WagePerPiece);
            var minutes = RoundingPolicy.Quantity(stageQty * stage.MinutesPerPiece);
            stageCosts.Add(new SewingStageCost(stage.StageName, stageQty, fee, wage, minutes));
        }

        var feesTotal = RoundingPolicy.Money(stageCosts.Sum(s => s.Fee));
        var labour = RoundingPolicy.Money(stageCosts.Sum(s => s.Wage));
        var stageMinutes = RoundingPolicy.Quantity(stageCosts.Sum(s => s.Minutes));

        // ٢) القماش: مستبعد في CMT/الطباعة للغير — السطر بيفضل ظاهر بقيمة صفر عشان المستخدم يشوف السبب.
        var fabric = fabricInCost ? RoundingPolicy.Money(input.FabricCost) : 0m;
        lines.Add(new SewingCostLine(SewingCostCategories.Fabric, SewingCostCategories.Label(SewingCostCategories.Fabric),
            fabricInCost ? "قماش الأمر (لحسابي)" : "قماش العميل — مستبعد من التكلفة", fabricInCost ? qty : 0, fabric));

        // ٣) أجور المراحل — سطر لكل مرحلة باسمها.
        foreach (var stage in stageCosts)
        {
            lines.Add(new SewingCostLine(SewingCostCategories.Stage, SewingCostCategories.Label(SewingCostCategories.Stage),
                $"{stage.StageName} — أجر القطعة × {stage.Qty.ToString("N0", CultureInfo.InvariantCulture)}", stage.Qty, stage.Wage));
        }

        // ٤) المكن: إهلاك ملك أو سعر تطبيع عند الغير — على الدقايق اللي كتبها المستخدم.
        // دقايق المكن زي ما المستخدم كتبها: صفر معناها مفيش مكن على الأمر، مش «هات دقايق المراحل».
        var machineMinutes = RoundingPolicy.Quantity(input.MachineMinutes < 0m ? 0m : input.MachineMinutes);
        var machine = RoundingPolicy.Money(machineMinutes / 60m * input.MachineRatePerHour);
        var machineLabel = input.MachineOwned ? "إهلاك مكن ملك" : "تطبيع عند الغير";
        lines.Add(new SewingCostLine(SewingCostCategories.Machine, SewingCostCategories.Label(SewingCostCategories.Machine),
            $"{machineLabel} — {machineMinutes.ToString("N0", CultureInfo.InvariantCulture)} دقيقة", machineMinutes, machine));

        // ٥) الهالك: نسبة المستخدم على (القماش + الأجور + المكن). مفيش نسبة ثابتة.
        var wasteBase = RoundingPolicy.Money(fabric + labour + machine);
        var waste = input.WastePercent <= 0m
            ? 0m
            : RoundingPolicy.Money(wasteBase * input.WastePercent / 100m);
        lines.Add(new SewingCostLine(SewingCostCategories.Waste, SewingCostCategories.Label(SewingCostCategories.Waste),
            input.WastePercent <= 0m ? "مفيش هالك مسجّل على الأمر" : $"هالك {input.WastePercent.ToString("0.##", CultureInfo.InvariantCulture)}٪ من (قماش + أجور + مكن)",
            input.WastePercent, waste));

        var other = RoundingPolicy.Money(input.OtherCost);
        if (other != 0m)
        {
            lines.Add(new SewingCostLine(SewingCostCategories.Other, SewingCostCategories.Label(SewingCostCategories.Other),
                "مصاريف تانية على الأمر", qty, other));
        }

        var totalCost = RoundingPolicy.Money(fabric + labour + machine + waste + other);

        // ٦) الإيراد: سعر البيع في «لحسابي»، ومصنعية المراحل في CMT.
        var revenue = revenueIsSale
            ? RoundingPolicy.Money(input.SalePricePerPiece * qty)
            : RoundingPolicy.Money(feesTotal > 0m ? feesTotal : input.SalePricePerPiece * qty);

        var profit = RoundingPolicy.Money(revenue - totalCost);
        // أمر ليه تكلفة ومفيش إيراد = خسارة كاملة (‎-١٠٠٪)، مش «هامش ٠٪» — نفس قاعدة باقي الأقسام.
        var margin = revenue > 0m
            ? RoundingPolicy.Percent(profit / revenue * 100m)
            : totalCost > 0m ? -100m : 0m;
        var unitCost = qty > 0 ? RoundingPolicy.Money(totalCost / qty) : 0m;
        var unitRevenue = qty > 0 ? RoundingPolicy.Money(revenue / qty) : 0m;

        return new SewingCostingResult(
            input.Mode,
            OperationModes.TitleAr(input.Mode),
            fabricInCost,
            OperationModes.GoodsOwnedByUs(input.Mode),
            qty,
            revenue,
            fabric,
            labour,
            machine,
            waste,
            other,
            totalCost,
            profit,
            margin,
            unitCost,
            unitRevenue,
            RoundingPolicy.Quantity(machineMinutes),
            SuggestedPricePerPiece(unitCost, input.TargetMarginPct),
            stageCosts,
            lines);
    }

    /// <summary>
    /// جدول الربحية من نسبة لنسبة: لكل هامش، السعر المطلوب للقطعة = التكلفة ÷ (١ − الهامش)،
    /// وإجمالي الأمر والربح بالجنيه. الهامش على **سعر البيع** مش markup على التكلفة.
    /// </summary>
    public static IReadOnlyList<SewingMarginStep> Ladder(decimal unitCost, int qty, int fromPercent = 10,
        int toPercent = 100, int step = 10)
    {
        // الحساب كله في MarginLadderCalculator المشترك — دي واجهة رفيعة عشان الشاشة القديمة تفضل شغالة.
        var ladder = MarginLadderCalculator.Build(unitCost, qty > 0 ? qty : 0, PricingUnits.Piece, step <= 0 ? 10 : step);
        // من غير كمية مفيش «إجمالي أمر» ولا «ربح أمر» — بنعرض سعر الوحدة بس بدل أرقام مضللة.
        var hasQty = qty > 0;
        var orderCost = hasQty ? RoundingPolicy.Money(unitCost * qty) : 0m;

        return ladder.Rows
            .Where(r => r.MarginPct >= fromPercent && r.MarginPct <= toPercent)
            .Select(r => new SewingMarginStep(
                (int)r.MarginPct,
                unitCost,
                r.IsTheoreticalLimit ? 0m : r.PricePerUnit,
                r.IsTheoreticalLimit || !hasQty ? 0m : r.TotalRevenue,
                r.IsTheoreticalLimit || !hasQty ? 0m : RoundingPolicy.Money(r.TotalRevenue - orderCost),
                r.IsTheoreticalLimit))
            .ToList();
    }

    /// <summary>
    /// السعر اللي بيحقّق الهامش المستهدف — الهامش على سعر البيع (مش زيادة على التكلفة):
    /// سعر = تكلفة القطعة ÷ (١ − الهامش٪). هامش ١٠٠٪ أو أكتر مالوش سعر.
    /// </summary>
    public static decimal SuggestedPricePerPiece(decimal unitCost, decimal targetMarginPct)
    {
        if (unitCost <= 0m) return 0m;
        if (targetMarginPct <= 0m) return RoundingPolicy.Money(unitCost);
        // ١٠٠٪ حد نظري: مفيش سعر بيحققه، والشاشة بتعرض «—» بدل رقم وهمي.
        if (targetMarginPct >= 100m) return 0m;
        // نفس معادلة الحاسبة المشتركة (MarginLadderCalculator) — مفيش نسخة تانية للقسم.
        return MarginLadderCalculator.PriceFor(unitCost, targetMarginPct);
    }
}
