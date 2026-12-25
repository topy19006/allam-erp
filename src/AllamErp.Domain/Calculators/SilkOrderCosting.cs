using AllamErp.Domain.Entities;

namespace AllamErp.Domain.Calculators;

/// <summary>
/// مقياس الفلوس في ورقة تكلفة الأقسام: عدد صحيح بوحدة ١/١٠٠٠٠ جنيه (محمد: «الفلوس أعداد صحيحة»).
/// كل سطر بيتقرّب مرة واحدة عند تحويله للوحدة دي، ومفيش كسور عشرية بتتنقل بين السطور.
/// </summary>
public static class SilkMoney
{
    /// <summary>عدد الوحدات في الجنيه الواحد.</summary>
    public const int Scale = 10_000;

    public static long Units(decimal amount) =>
        (long)Math.Round(amount * Scale, 0, MidpointRounding.AwayFromZero);

    public static decimal Amount(long units) => units / (decimal)Scale;
}

/// <summary>نوع بند التكلفة — البنود اللي محمد بيدخلها بنفسه في قسم السلك سكرين.</summary>
public enum SilkCostKind
{
    /// <summary>حبر بلاستزول (فوم · رابر · مائي) بالكيلو، والقطعة بتاخد جرامات.</summary>
    Ink = 0,
    /// <summary>شبلونة: عدد الألوان × سعر الشبلونة (تكلفة ثابتة على الأمر).</summary>
    Screen = 1,
    /// <summary>فيلم لكل لون.</summary>
    Film = 2,
    /// <summary>إيمولشن لكل شبلونة.</summary>
    Emulsion = 3,
    /// <summary>سنسيتايزر لكل شبلونة.</summary>
    Sensitizer = 4,
    /// <summary>بلاكر مانع هجرة — للبوليستر.</summary>
    Blocker = 5,
    /// <summary>بنزين — لأقمشة معينة.</summary>
    Benzine = 6,
    /// <summary>تنظيف / سولفت.</summary>
    Solvent = 7,
    /// <summary>أجر الطباعة للقطعة.</summary>
    Labour = 8,
    /// <summary>كهرباء وفرن للقطعة.</summary>
    Electricity = 9,
    /// <summary>تكلفة القطعة نفسها (القماش) — بتدخل في «لحسابي» بس.</summary>
    Blanks = 10,
    /// <summary>هالك بنسبة يدخلها المستخدم على الأمر.</summary>
    Waste = 11
}

/// <summary>لون واحد على الشبلونة: الجرامات للقطعة وسعر الكيلو بتاعه.</summary>
public sealed record SilkInkSpec(int ColorNo, string Name, decimal GramsPerPiece, decimal PricePerKg);

/// <summary>سطر في ورقة التكلفة — بالوحدات الصحيحة (١/١٠٠٠٠) عشان العرض والحساب يبقوا واحد.</summary>
public sealed record SilkCostLineResult(
    SilkCostKind Kind, string TitleAr, bool IsFixed, long TotalUnits, long PerPieceUnits)
{
    public decimal Total => SilkMoney.Amount(TotalUnits);
    public decimal PerPiece => SilkMoney.Amount(PerPieceUnits);
}

/// <summary>
/// مدخلات ورقة تكلفة أمر السلك سكرين. كل رقم فيها إدخال من الشاشة أو من الإعدادات —
/// مفيش نسبة ولا سعر ثابت في الكود، والافتراضي صفر لحد ما المستخدم يكتبه.
/// </summary>
public sealed record SilkOrderInput(
    OperationMode Mode,
    int Quantity,
    decimal WastePercent,
    IReadOnlyList<SilkInkSpec> Inks,
    int ColorsCount,
    int ScreensCount,
    decimal ScreenCostPerScreen,
    decimal FilmCostPerColor,
    decimal EmulsionCostPerScreen,
    decimal SensitizerCostPerScreen,
    decimal BlockerCostTotal,
    decimal BenzineCostTotal,
    decimal SolventCostTotal,
    decimal LabourCostPerPiece,
    decimal ElectricityCostPerPiece,
    decimal BlanksCostPerPiece,
    decimal UnitRevenuePerPiece);

/// <summary>ورقة تكلفة أمر السلك سكرين: البنود بند بند + الإجماليات + الربح والهامش.</summary>
public sealed record SilkOrderSheet(
    IReadOnlyList<SilkCostLineResult> Lines,
    long MaterialsUnits,
    long LabourUnits,
    long OverheadUnits,
    long WasteUnits,
    long TotalCostUnits,
    long UnitCostUnits,
    long RevenueUnits,
    long ProfitUnits,
    decimal MarginPercent,
    long BreakEvenUnitPriceUnits,
    bool IsLoss,
    bool IsBelowBreakEven,
    bool BlanksInCost)
{
    public decimal Materials => SilkMoney.Amount(MaterialsUnits);
    public decimal Labour => SilkMoney.Amount(LabourUnits);
    public decimal Overhead => SilkMoney.Amount(OverheadUnits);
    public decimal Waste => SilkMoney.Amount(WasteUnits);
    public decimal TotalCost => SilkMoney.Amount(TotalCostUnits);
    public decimal UnitCost => SilkMoney.Amount(UnitCostUnits);
    public decimal Revenue => SilkMoney.Amount(RevenueUnits);
    public decimal Profit => SilkMoney.Amount(ProfitUnits);
    public decimal BreakEvenUnitPrice => SilkMoney.Amount(BreakEvenUnitPriceUnits);
}

/// <summary>
/// محرك ورقة تكلفة أمر السلك سكرين. بيختلف عن <see cref="SilkScreenCosting"/> إنه بيبني
/// البنود واحد واحد (حبر لكل لون · شبلونة · فيلم · إيمولشن · سنسيتايزر · بلاكر · بنزين · سولفت ·
/// عمالة · كهرباء · قماش · هالك) وكل بند بيتقرّب مرة واحدة، زي ما محمد طلب «دقة حسابية».
///
/// قواعد نوع التشغيل من العقد المشترك (<see cref="OperationModes"/>):
/// - «لحسابي»: قماش القطعة داخل التكلفة، والإيراد سعر بيع القطعة.
/// - «طباعة للغير» / «تصنيع للغير»: القماش بتاع العميل ومش في التكلفة، والإيراد أجرة الطباعة.
/// الحبر والشبلونات والفيلم والإيمولشن مصاريف الطباعة نفسها، فبتفضل في التكلفة في الحالتين.
/// </summary>
public static class SilkOrderCosting
{
    public static SilkOrderSheet Calculate(SilkOrderInput input)
    {
        var qty = input.Quantity;
        if (qty <= 0)
        {
            return new SilkOrderSheet(Array.Empty<SilkCostLineResult>(), 0, 0, 0, 0, 0, 0, 0, 0, 0m, 0,
                false, false, OperationModes.GoodsOwnedByUs(input.Mode));
        }

        var lines = new List<SilkCostLineResult>();
        long materials = 0, labour = 0, overhead = 0;

        // ١) الحبر: لكل لون (جرامات القطعة ÷ ١٠٠٠) × سعر الكيلو، والتقريب مرة واحدة لكل لون.
        var inks = input.Inks ?? Array.Empty<SilkInkSpec>();
        foreach (var ink in inks)
        {
            var perPiece = SilkMoney.Units(ink.GramsPerPiece / 1000m * ink.PricePerKg);
            if (perPiece == 0 && ink.PricePerKg <= 0) continue;
            var total = perPiece * qty;
            materials += total;
            lines.Add(new SilkCostLineResult(SilkCostKind.Ink,
                "حبر " + (string.IsNullOrWhiteSpace(ink.Name) ? "#" + ink.ColorNo : ink.Name),
                false, total, perPiece));
        }

        // ٢) الشبلونة والفيلم والإيمولشن والسنسيتايزر: تكاليف ثابتة على الأمر.
        var screensCount = Math.Max(0, input.ScreensCount);
        var colorsCount = Math.Max(0, input.ColorsCount);

        AddFixed(lines, SilkCostKind.Screen, "شبلونات (" + screensCount + " × سعر الشبلونة)",
            SilkMoney.Units(input.ScreenCostPerScreen) * screensCount, qty, ref materials);
        AddFixed(lines, SilkCostKind.Film, "فيلم (" + colorsCount + " × سعر الفيلم)",
            SilkMoney.Units(input.FilmCostPerColor) * colorsCount, qty, ref materials);
        AddFixed(lines, SilkCostKind.Emulsion, "إيمولشن (" + screensCount + " شبلونة)",
            SilkMoney.Units(input.EmulsionCostPerScreen) * screensCount, qty, ref materials);
        AddFixed(lines, SilkCostKind.Sensitizer, "سنسيتايزر (" + screensCount + " شبلونة)",
            SilkMoney.Units(input.SensitizerCostPerScreen) * screensCount, qty, ref materials);

        // ٣) بلاكر مانع الهجرة (بوليستر) والبنزين والتنظيف: إجماليات بيدخلها المستخدم.
        AddFixed(lines, SilkCostKind.Blocker, "بلاكر مانع هجرة", SilkMoney.Units(input.BlockerCostTotal), qty, ref materials);
        AddFixed(lines, SilkCostKind.Benzine, "بنزين", SilkMoney.Units(input.BenzineCostTotal), qty, ref materials);
        AddFixed(lines, SilkCostKind.Solvent, "تنظيف / سولفت", SilkMoney.Units(input.SolventCostTotal), qty, ref materials);

        // ٤) القماش: داخل في «لحسابي» بس — «للغير» البضاعة بتاعة العميل.
        var blanksInCost = OperationModes.GoodsOwnedByUs(input.Mode);
        if (blanksInCost)
        {
            var perPiece = SilkMoney.Units(input.BlanksCostPerPiece);
            var total = perPiece * qty;
            materials += total;
            lines.Add(new SilkCostLineResult(SilkCostKind.Blanks, "قماش / قطع (لحسابي)", false, total, perPiece));
        }

        // ٥) العمالة والكهرباء للقطعة.
        var labourPerPiece = SilkMoney.Units(input.LabourCostPerPiece);
        if (labourPerPiece != 0)
        {
            labour = labourPerPiece * qty;
            lines.Add(new SilkCostLineResult(SilkCostKind.Labour, "أجر الطباعة للقطعة", false, labour, labourPerPiece));
        }

        var electricityPerPiece = SilkMoney.Units(input.ElectricityCostPerPiece);
        if (electricityPerPiece != 0)
        {
            overhead = electricityPerPiece * qty;
            lines.Add(new SilkCostLineResult(SilkCostKind.Electricity, "كهرباء وفرن للقطعة", false, overhead,
                electricityPerPiece));
        }

        // ٦) الهالك: نسبة يدخلها المستخدم على مواد الأمر — مش على العمالة.
        long waste = 0;
        if (input.WastePercent > 0m)
        {
            waste = (long)Math.Round(materials * input.WastePercent / 100m, 0, MidpointRounding.AwayFromZero);
            if (waste != 0)
            {
                lines.Add(new SilkCostLineResult(SilkCostKind.Waste,
                    "هالك " + Trim(input.WastePercent) + "٪", false, waste,
                    (long)Math.Round(waste / (decimal)qty, 0, MidpointRounding.AwayFromZero)));
            }
        }

        var totalCost = materials + labour + overhead + waste;
        var unitCost = (long)Math.Round(totalCost / (decimal)qty, 0, MidpointRounding.AwayFromZero);

        var revenue = SilkMoney.Units(input.UnitRevenuePerPiece) * qty;
        var profit = revenue - totalCost;
        var margin = revenue > 0
            ? Math.Round(profit / (decimal)revenue * 100m, 1, MidpointRounding.AwayFromZero)
            : profit < 0 ? -100m : 0m;

        return new SilkOrderSheet(lines, materials, labour, overhead, waste, totalCost, unitCost, revenue, profit,
            margin, unitCost, profit < 0, revenue > 0 && revenue < totalCost, blanksInCost);
    }

    private static void AddFixed(List<SilkCostLineResult> lines, SilkCostKind kind, string title, long total,
        int qty, ref long materials)
    {
        if (total == 0) return;
        materials += total;
        var perPiece = (long)Math.Round(total / (decimal)qty, 0, MidpointRounding.AwayFromZero);
        lines.Add(new SilkCostLineResult(kind, title, true, total, perPiece));
    }

    private static string Trim(decimal value) =>
        value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
}
