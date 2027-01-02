using AllamErp.Domain.Common;

namespace AllamErp.Domain.Calculators;

/// <summary>
/// مدخلات حاسبة تكلفة السلك سكرين — نفس المدخلات الأحد عشر في المشروع القديم
/// (SilkScreenCostingParams) بنفس الأسماء والافتراضيات.
/// </summary>
public sealed record SilkScreenCostingParams(
    int Quantity = 0,
    int ColorsCount = 0,
    int ScreensCount = 0,
    decimal? InkCostPerKg = null,
    decimal? InkGramsPerPrint = null,
    decimal? FilmCostPerColor = null,
    decimal? EmulsionCostPerScreen = null,
    decimal? LaborCostPerPiece = null,
    decimal? ElectricityCostPerPiece = null,
    decimal? CleaningSolventsCostTotal = null,
    decimal? SellingPricePerPiece = null);

/// <summary>ناتج حاسبة السلك سكرين — نفس حقول SilkScreenProfitability في القديم.</summary>
public sealed record SilkScreenProfitability(
    decimal InkCostPerPiece,
    decimal ScreensPrepCostPerPiece,
    decimal LaborCostPerPiece,
    decimal OverheadCostPerPiece,
    decimal TotalUnitCost,
    decimal TotalJobCost,
    decimal TotalRevenue,
    decimal NetProfit,
    decimal ProfitPerPiece,
    decimal? ProfitMarginPercent,
    bool IsLoss,
    bool IsLowMargin,
    decimal BreakEvenPrice,
    decimal RecommendedPrice20,
    decimal RecommendedPrice30,
    decimal RecommendedPrice40,
    decimal RecommendedPrice50,
    /// <summary>هل فيه سعر بيع مدخل؟ لو لأ، التكلفة والأسعار المقترحة بس، ومفيش ربح ولا هامش.</summary>
    bool HasSellingPrice = true);

/// <summary>
/// محرك تكلفة السلك سكرين — منقول حرفيًا من `calculate_silk_screen_profitability`
/// في `calculations.rs` بالمشروع القديم (Tauri/Rust). أي حساب مالي للقسم يمر من هنا.
/// </summary>
public static class SilkScreenCosting
{
    /// <summary>حد الهامش الضعيف في القديم: أقل من ٢٠٪.</summary>
    public const decimal LowMarginThresholdPct = 20m;

    /// <summary>
    /// المدخلات الناقصة بالعربي — الحاسبة بتفشل بوضوح بدل ما تحسب بسعر مخترع.
    /// </summary>
    public static IReadOnlyList<string> MissingInputs(SilkScreenCostingParams p)
    {
        var missing = new List<string>();
        if (p.Quantity <= 0) missing.Add("الكمية");
        if (p.ColorsCount <= 0) missing.Add("عدد الألوان");
        if (p.ScreensCount <= 0) missing.Add("عدد الشبلونات");
        if (p.InkCostPerKg is null) missing.Add("سعر كيلو الحبر");
        if (p.InkGramsPerPrint is null) missing.Add("جرامات الحبر للقطعة");
        if (p.FilmCostPerColor is null) missing.Add("سعر الفيلم للون");
        if (p.EmulsionCostPerScreen is null) missing.Add("سعر الإيمولشن للشبلونة");
        if (p.LaborCostPerPiece is null) missing.Add("أجر الطباعة للقطعة");
        if (p.ElectricityCostPerPiece is null) missing.Add("كهرباء وفرن للقطعة");
        if (p.CleaningSolventsCostTotal is null) missing.Add("تكلفة التنظيف والسولفت");
        // سعر البيع اختياري: محمد عايز يحط تكلفته والبرنامج يحسب السعر (٢٩ ديسمبر).
        return missing;
    }

    public static SilkScreenProfitability Calculate(SilkScreenCostingParams p)
    {
        var missing = MissingInputs(p);
        if (missing.Count > 0)
            throw new DomainException("مدخلات ناقصة في حاسبة السلك سكرين: " + string.Join(" · ", missing));

        var qty = p.Quantity;
        var colors = Math.Max(1, p.ColorsCount);
        var screens = Math.Max(1, p.ScreensCount);

        // 1. تكلفة الحبر للقطعة = (جرامات الحبر ÷ 1000) × سعر الكيلو × عدد الألوان
        var ink = Round2(p.InkGramsPerPrint!.Value / 1000m * p.InkCostPerKg!.Value * colors);

        // 2. تجهيز الشبلونات والأفلام الثابت، والموزّع على الكمية
        var prepFixed = (p.FilmCostPerColor!.Value * colors) + (p.EmulsionCostPerScreen!.Value * screens);
        var prepPerPiece = Round2(prepFixed / qty);

        // 3. أجر العمالة للقطعة
        var labor = Round2(p.LaborCostPerPiece!.Value);

        // 4. المذيبات موزعة + الكهرباء والفرن
        var solventsPerPiece = p.CleaningSolventsCostTotal!.Value > 0m
            ? Round2(p.CleaningSolventsCostTotal.Value / qty)
            : 0m;
        var overhead = Round2(p.ElectricityCostPerPiece!.Value + solventsPerPiece);

        // 5. تكلفة القطعة
        var unitCost = Round2(ink + prepPerPiece + labor + overhead);

        // 6. إجمالي تكلفة الأمر: المتغير × الكمية + الثابت (منع تراكم خطأ التقريب)
        var variableTotal = (ink + labor + overhead) * qty;
        var totalJobCost = Round2(variableTotal + prepFixed);

        // 7. الإيراد المتوقع — لو مفيش سعر بيع، مفيش إيراد ولا ربح ولا هامش (مش صفر مضلل)
        var hasPrice = p.SellingPricePerPiece is not null;
        var price = p.SellingPricePerPiece ?? 0m;
        var revenue = hasPrice ? Round2(price * qty) : 0m;

        // 8. صافي الربح وربح القطعة
        var netProfit = hasPrice ? Round2(revenue - totalJobCost) : 0m;
        var profitPerPiece = hasPrice ? Round2(price - unitCost) : 0m;

        // 9. الهامش — «مفيش سعر بيع» معناها مش متسعّر، مش هامش ٠٪.
        var margin = MarginMath.MarginPct(revenue, totalJobCost,
            costRecorded: totalJobCost > 0m, revenueKnown: hasPrice);

        var isLoss = hasPrice && netProfit < 0m;
        var isLowMargin = hasPrice && !isLoss && margin is { } marginValue && marginValue < LowMarginThresholdPct;

        // 10. نقطة التعادل ومستشار التسعير (٢٠/٣٠/٤٠/٥٠٪)
        var breakEven = unitCost;
        return new SilkScreenProfitability(ink, prepPerPiece, labor, overhead, unitCost, totalJobCost,
            revenue, netProfit, profitPerPiece, margin, isLoss, isLowMargin, breakEven,
            Suggested(unitCost, 0.20m), Suggested(unitCost, 0.30m),
            Suggested(unitCost, 0.40m), Suggested(unitCost, 0.50m), hasPrice);
    }

    /// <summary>السعر المقترح لهامش مستهدف m: تكلفة القطعة ÷ (1 − m).</summary>
    private static decimal Suggested(decimal unitCost, decimal margin) =>
        unitCost > 0m ? Round2(unitCost / (1m - margin)) : 0m;

    /// <summary>التقريب جوه الحساب ٤ خانات (زي Money) — و٢ خانة للعرض بس.</summary>
    private static decimal Round2(decimal value) => RoundingPolicy.Money(value);
}

/// <summary>حسابات الأمر المحفوظ والتحصيل — منقولة من queries.rs.</summary>
public sealed record SavedPrintingJobFigures(
    int EffectiveQty, decimal TotalCost, decimal TotalDue, decimal GrossProfit, decimal? ProfitMargin,
    decimal TotalPaid, decimal RemainingBalance, decimal CreditBalance, string PaymentStatus, bool IsSettled)
{
    /// <summary>
    /// مدفوع بالكامل (أو أكتر). المقارنة بالأرقام مش بنص الحالة العربي: النص بيتغيّر مع أي تعديل
    /// تسمية أو ترجمة، وساعتها الأمر المدفوع بيغيب من متابعة «غير مدفوع» في السكوت.
    /// </summary>
    public bool IsFullyPaid => IsSettled;
}

public static class PrintingJobAccounting
{
    public const string Unpaid = "غير مدفوع";
    public const string PartiallyPaid = "مدفوع جزئياً";
    public const string FullyPaid = "مدفوع بالكامل";

    /// <summary>
    /// الكمية الفعّالة = المطبوعة لو أكبر من صفر وإلا المطلوبة، ثم المستحق والتكلفة
    /// والمتبقي والرصيد الدائن وحالة السداد.
    /// </summary>
    public static SavedPrintingJobFigures Summarize(int quantityRequired, int quantityPrinted,
        decimal costPerPiece, decimal sellingPricePerPiece, decimal totalPaid)
    {
        var effective = quantityPrinted > 0 ? quantityPrinted : quantityRequired;
        var totalCost = Round2(costPerPiece * effective);
        var totalDue = Round2(sellingPricePerPiece * effective);
        var grossProfit = Round2(totalDue - totalCost);
        var margin = MarginMath.MarginPct(totalDue, totalCost, costRecorded: totalCost > 0m);

        var paid = Round2(totalPaid);
        var remaining = Math.Max(0m, Round2(totalDue - paid));
        var credit = paid > totalDue && totalDue > 0m ? Round2(paid - totalDue) : 0m;

        string status;
        if (paid <= 0m) status = Unpaid;
        else if (paid == totalDue && totalDue > 0m) status = FullyPaid;
        else if (paid > totalDue && totalDue > 0m) status = $"{FullyPaid} (زيادة {Money(credit)})";
        else status = PartiallyPaid;

        var settled = paid >= totalDue && totalDue > 0m;
        return new SavedPrintingJobFigures(effective, totalCost, totalDue, grossProfit, margin, paid,
            remaining, credit, status, settled);
    }

    private static string Money(decimal value) => value.ToString("N2", System.Globalization.CultureInfo.InvariantCulture);
    private static decimal Round2(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
