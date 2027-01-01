using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;

namespace AllamErp.Domain.Calculators;

/// <summary>
/// وحدة القياس اللي الحاسبة بتشتغل بيها. محمد (٢٥ ديسمبر): «الDTF بيتحسب بالمتر بردو».
/// </summary>
public static class PricingUnits
{
    public const string Piece = "piece";
    public const string Metre = "metre";
    public const string SquareMetre = "m2";
    public const string Screen = "screen";

    public static readonly string[] All = { Piece, Metre, SquareMetre, Screen };

    /// <summary>الوحدة الطبيعية لكل قسم: الخياطة والسلك سكرين بالقطعة، وDTF والسبليميشن بالمتر.</summary>
    public static string ForDepartment(string? department) => Departments.Normalize(department) switch
    {
        Departments.Dtf => Metre,
        Departments.Sub => Metre,
        _ => Piece
    };

    /// <summary>اسم الوحدة زي ما بيظهر في العنوان: «متر» / «قطعة» / «متر مربع» / «شبلونة».</summary>
    public static string Title(string? unit) => (unit ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        Metre or "meter" or "m" => "متر",
        SquareMetre or "sqm" or "m²" => "متر مربع",
        Screen => "شبلونة",
        _ => "قطعة"
    };

    /// <summary>عنوان العمود: «سعر المتر المطلوب» / «سعر القطعة المطلوب» — الوحدة ظاهرة عشان محدش يتلغبط.</summary>
    public static string PriceHeading(string? unit) => (unit ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        Metre or "meter" or "m" => "سعر المتر المطلوب",
        SquareMetre or "sqm" or "m²" => "سعر المتر المربع المطلوب",
        Screen => "سعر الشبلونة المطلوب",
        _ => "سعر القطعة المطلوب"
    };

    /// <summary>عنوان عمود الربح للوحدة.</summary>
    public static string ProfitHeading(string? unit) => (unit ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        Metre or "meter" or "m" => "الربح في المتر",
        SquareMetre or "sqm" or "m²" => "الربح في المتر المربع",
        Screen => "الربح في الشبلونة",
        _ => "الربح في القطعة"
    };
}

/// <summary>صف واحد في جدول الهامش: نسبة → سعر الوحدة المطلوب → إجمالي الطلب والربح.</summary>
public sealed record MarginLadderRow(
    decimal MarginPct,
    decimal PricePerUnit,
    decimal ProfitPerUnit,
    decimal TotalRevenue,
    decimal TotalProfit,
    bool IsTheoreticalLimit);

/// <summary>جدول الهامش كامل مع المدخلات اللي اتحسب عليها.</summary>
public sealed record MarginLadder(
    decimal CostPerUnit,
    decimal Quantity,
    string Unit,
    string PriceHeading,
    IReadOnlyList<MarginLadderRow> Rows,
    decimal MaxSafeMarginPct,
    string? Note);

/// <summary>
/// حاسبة الهامش: **المستخدم بيدخل التكلفة، والبرنامج بيطلّع السعر المطلوب لكل نسبة ربح**.
/// المعادلة: السعر = التكلفة ÷ (١ − الهامش) — هامش على سعر البيع مش markup على التكلفة.
/// ١٠٠٪ حد أقصى نظري (السعر → مالانهاية)، فالحساب بيقف عند أقصى نسبة آمنة قبل القسمة على صفر.
/// </summary>
public static class MarginLadderCalculator
{
    /// <summary>أقصى نسبة آمنة — أقل من ١٠٠٪ عشان مفيش قسمة على صفر، ومفيش سعر لا نهائي.</summary>
    public const decimal MaxSafeMarginPct = 99m;

    /// <summary>خطوة الجدول الافتراضية من ١٠٪ لـ١٠٠٪.</summary>
    public const decimal DefaultStepPct = 10m;

    public static MarginLadder Build(decimal costPerUnit, decimal quantity, string? unit = null,
        decimal stepPct = DefaultStepPct, decimal maxMarginPct = MaxSafeMarginPct,
        IEnumerable<decimal>? extraMarginsPct = null)
    {
        var cost = costPerUnit < 0m ? 0m : costPerUnit;
        var qty = quantity <= 0m ? 1m : quantity;
        var safeMax = maxMarginPct <= 0m ? MaxSafeMarginPct : Math.Min(maxMarginPct, MaxSafeMarginPct);
        var step = stepPct <= 0m ? DefaultStepPct : stepPct;

        var margins = new List<decimal>();
        for (var margin = step; margin <= 100m + 0.0001m; margin += step)
            margins.Add(Math.Round(margin, 2, MidpointRounding.AwayFromZero));

        if (margins.Count == 0 || margins[^1] < 100m) margins.Add(100m);

        if (extraMarginsPct is not null)
            foreach (var extra in extraMarginsPct)
                margins.Add(extra);

        // الصفوف فوق أقصى نسبة آمنة مالهاش سعر حقيقي (السعر بيقرب من المالانهاية)،
        // وكانت بتطلع مكررة بنسبة ٩٩٪ وسعرها محسوب على ٩٩٪ — فبنشيلها ونسيب صف ١٠٠٪ النظري بس.
        var rows = margins
            .Where(m => m > 0m)
            .Where(m => m >= 100m || m <= safeMax)
            .Distinct()
            .OrderBy(m => m)
            .Select(m => Row(cost, qty, m, safeMax))
            .ToList();

        var capped = margins.Any(m => m >= 100m) || safeMax < 100m;
        var note = capped
            ? $"100٪ حد أقصى نظري — السعر بيقرب من المالانهاية ومينفعش يتحسب. الجدول بيقف عند {safeMax.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)}٪."
            : null;

        return new MarginLadder(cost, qty, PricingUnits.Title(unit), PricingUnits.PriceHeading(unit),
            rows, safeMax, note);
    }

    /// <summary>صف واحد: نسبة الهامش المدخلة بترجع السعر المطلوب للوحدة وإجمالي الطلب.</summary>
    public static MarginLadderRow Row(decimal costPerUnit, decimal quantity, decimal marginPct, decimal maxMarginPct)
    {
        var cost = costPerUnit < 0m ? 0m : costPerUnit;
        var qty = quantity <= 0m ? 1m : quantity;
        var margin = marginPct < 0m ? 0m : marginPct;

        // صف ١٠٠٪ بيظهر في الجدول ومكتوب جنبه «حد نظري» وسعره «—» (محمد طلبه بنص كلامه)،
        // بس الحساب الداخلي بيقف عند أقصى نسبة آمنة عشان مفيش قسمة على صفر.
        if (margin >= 100m)
            return new MarginLadderRow(100m, 0m, 0m, 0m, 0m, true);

        var isLimit = false;
        if (margin > maxMarginPct)
        {
            margin = maxMarginPct;
            isLimit = true;
        }

        // السعر = التكلفة ÷ (١ − الهامش) — الهامش نسبة من سعر البيع.
        var divisor = 1m - margin / 100m;
        var price = divisor <= 0m ? 0m : RoundingPolicy.Money(cost / divisor);
        var profitPerUnit = RoundingPolicy.Money(price - cost);
        var totalRevenue = RoundingPolicy.Money(price * qty);
        var totalProfit = RoundingPolicy.Money(totalRevenue - RoundingPolicy.Money(cost * qty));

        return new MarginLadderRow(RoundingPolicy.Percent(margin), price, profitPerUnit, totalRevenue, totalProfit,
            isLimit);
    }

    /// <summary>
    /// السعر المطلوب لنسبة هامش واحدة — الحاسبة والسلايدر بيستخدموا نفس الدالة.
    /// أي نسبة ≥ ١٠٠٪ بتتقصّ على أقصى نسبة آمنة (٩٩٪) بدل ما ترجع صفر،
    /// عشان محدش يطلعله سعر بيع = ٠ ويحفظ أمر ببلاش.
    /// </summary>
    public static decimal PriceFor(decimal costPerUnit, decimal marginPct)
    {
        var margin = marginPct < 0m ? 0m : Math.Min(marginPct, MaxSafeMarginPct);
        return Row(costPerUnit, 1m, margin, MaxSafeMarginPct).PricePerUnit;
    }
}
