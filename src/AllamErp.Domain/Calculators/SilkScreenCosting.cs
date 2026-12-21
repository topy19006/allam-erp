using AllamErp.Domain.Common;

namespace AllamErp.Domain.Calculators;

/// <summary>
/// مدخلات حاسبة تكلفة السلك سكرين — نفس المدخلات الأحد عشر في المشروع القديم
/// (SilkScreenCostingParams) بنفس الأسماء والافتراضيات.
/// </summary>
public sealed record SilkScreenCostingParams(
    int Quantity = 500,
    int ColorsCount = 2,
    int ScreensCount = 2,
    decimal InkCostPerKg = 350m,
    decimal InkGramsPerPrint = 8m,
    decimal FilmCostPerColor = 50m,
    decimal EmulsionCostPerScreen = 70m,
    decimal LaborCostPerPiece = 3.5m,
    decimal ElectricityCostPerPiece = 0.5m,
    decimal CleaningSolventsCostTotal = 150m,
    decimal SellingPricePerPiece = 22m);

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
    decimal ProfitMarginPercent,
    bool IsLoss,
    bool IsLowMargin,
    decimal BreakEvenPrice,
    decimal RecommendedPrice20,
    decimal RecommendedPrice30,
    decimal RecommendedPrice40,
    decimal RecommendedPrice50);

/// <summary>
/// محرك تكلفة السلك سكرين — منقول حرفيًا من `calculate_silk_screen_profitability`
/// في `calculations.rs` بالمشروع القديم (Tauri/Rust). أي حساب مالي للقسم يمر من هنا.
/// </summary>
public static class SilkScreenCosting
{
    /// <summary>حد الهامش الضعيف في القديم: أقل من ٢٠٪.</summary>
    public const decimal LowMarginThresholdPct = 20m;

    public static SilkScreenProfitability Calculate(SilkScreenCostingParams p)
    {
        if (p.Quantity <= 0)
        {
            return new SilkScreenProfitability(0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m,
                false, false, 0m, 0m, 0m, 0m, 0m);
        }

        var qty = p.Quantity;
        var colors = Math.Max(1, p.ColorsCount);
        var screens = Math.Max(1, p.ScreensCount);

        // 1. تكلفة الحبر للقطعة = (جرامات الحبر ÷ 1000) × سعر الكيلو × عدد الألوان
        var ink = Round2(p.InkGramsPerPrint / 1000m * p.InkCostPerKg * colors);

        // 2. تجهيز الشبلونات والأفلام الثابت، والموزّع على الكمية
        var prepFixed = (p.FilmCostPerColor * colors) + (p.EmulsionCostPerScreen * screens);
        var prepPerPiece = Round2(prepFixed / qty);

        // 3. أجر العمالة للقطعة
        var labor = Round2(p.LaborCostPerPiece);

        // 4. المذيبات موزعة + الكهرباء والفرن
        var solventsPerPiece = p.CleaningSolventsCostTotal > 0m
            ? Round2(p.CleaningSolventsCostTotal / qty)
            : 0m;
        var overhead = Round2(p.ElectricityCostPerPiece + solventsPerPiece);

        // 5. تكلفة القطعة
        var unitCost = Round2(ink + prepPerPiece + labor + overhead);

        // 6. إجمالي تكلفة الأمر: المتغير × الكمية + الثابت (منع تراكم خطأ التقريب)
        var variableTotal = (ink + labor + overhead) * qty;
        var totalJobCost = Round2(variableTotal + prepFixed);

        // 7. الإيراد المتوقع
        var revenue = Round2(p.SellingPricePerPiece * qty);

        // 8. صافي الربح وربح القطعة
        var netProfit = Round2(revenue - totalJobCost);
        var profitPerPiece = Round2(p.SellingPricePerPiece - unitCost);

        // 9. الهامش
        var margin = revenue > 0m
            ? Round2(netProfit / revenue * 100m)
            : netProfit < 0m ? -100m : 0m;

        var isLoss = netProfit < 0m;
        var isLowMargin = !isLoss && margin < LowMarginThresholdPct;

        // 10. نقطة التعادل ومستشار التسعير (٢٠/٣٠/٤٠/٥٠٪)
        var breakEven = unitCost;
        return new SilkScreenProfitability(ink, prepPerPiece, labor, overhead, unitCost, totalJobCost,
            revenue, netProfit, profitPerPiece, margin, isLoss, isLowMargin, breakEven,
            Suggested(unitCost, 0.20m), Suggested(unitCost, 0.30m),
            Suggested(unitCost, 0.40m), Suggested(unitCost, 0.50m));
    }

    /// <summary>السعر المقترح لهامش مستهدف m: تكلفة القطعة ÷ (1 − m).</summary>
    private static decimal Suggested(decimal unitCost, decimal margin) =>
        unitCost > 0m ? Round2(unitCost / (1m - margin)) : 0m;

    private static decimal Round2(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}

/// <summary>حسابات الأمر المحفوظ والتحصيل — منقولة من queries.rs.</summary>
public sealed record SavedPrintingJobFigures(
    int EffectiveQty, decimal TotalCost, decimal TotalDue, decimal GrossProfit, decimal ProfitMargin,
    decimal TotalPaid, decimal RemainingBalance, decimal CreditBalance, string PaymentStatus, bool IsSettled);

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
        var margin = totalDue > 0m ? Math.Round(grossProfit / totalDue * 100m, 1, MidpointRounding.AwayFromZero) : 0m;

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
