using AllamErp.Domain.Common;

namespace AllamErp.Domain.Calculators;

/// <summary>حدود أجر الاشتراك التأميني لسنة معينة (الحد الأدنى والحد الأقصى في الشهر).</summary>
public sealed record InsuranceWageLimit(int Year, decimal MinMonthlyWage, decimal MaxMonthlyWage);

/// <summary>
/// حدود أجر الاشتراك التأميني بالأعوام. الحدين بيرتفعوا كل أول يناير (قانون التأمينات ١٤٨ لسنة ٢٠١٩،
/// المادة ٥٣ من اللائحة: ١٥٪ سبع سنين بعدها بالتضخم، ويُجبران لأقرب ١٠٠ جنيه)، فالأرقام في جدول
/// مش ثابت في الكود: البرنامج بيختار صف السنة اللي بيتحسب لها المسير، والجدول بيتعدل من الإعدادات.
///
/// المصدر: إعلان الهيئة القومية للتأمين الاجتماعي ٣٠/١١/٢٠٢٥ — من ١ يناير ٢٠٢٦ الحد الأدنى ٢٧٠٠
/// والحد الأقصى ١٦٧٠٠ (كانا ٢٣٠٠ و١٤٥٠٠ في ٢٠٢٥)، و٢٠٢٧: ٣٢٠٠ و١٩٣٠٠.
/// </summary>
public static class InsuranceWageLimits
{
    /// <summary>الجدول الافتراضي «سنة:حد أدنى:حد أقصى» مفصول بفواصل.</summary>
    public const string DefaultSpec = "2025:2300:14500,2026:2700:16700,2027:3200:19300";

    /// <summary>قراءة الجدول؛ بترجع null لو الصيغة غلط (الشاشة بتعرض سبب الرفض).</summary>
    public static IReadOnlyList<InsuranceWageLimit>? TryParse(string? spec)
    {
        if (string.IsNullOrWhiteSpace(spec)) return null;

        var rows = new List<InsuranceWageLimit>();
        foreach (var part in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var pieces = part.Split(':', StringSplitOptions.TrimEntries);
            if (pieces.Length != 3) return null;
            if (!int.TryParse(pieces[0], out var year) || year is < 2000 or > 2200) return null;
            if (!TryMoney(pieces[1], out var min) || !TryMoney(pieces[2], out var max)) return null;
            if (min < 0m || max < 0m) return null;
            if (max > 0m && max < min) return null;
            rows.Add(new InsuranceWageLimit(year, min, max));
        }

        return rows.Count == 0 ? null : rows.OrderBy(r => r.Year).ToList();
    }

    public static IReadOnlyList<InsuranceWageLimit> Parse(string? spec) =>
        TryParse(spec) ?? throw new DomainException("صيغة حدود أجر الاشتراك غير صحيحة");

    /// <summary>
    /// صف السنة المطلوبة: آخر صف بدأ قبلها أو فيها. لو السنة أحدث من كل الصفوف بنرجع آخر صف
    /// (والشاشة بتنبّه إن الجدول محتاج تحديث) — أحسن من حساب من غير حد خالص.
    /// </summary>
    public static InsuranceWageLimit? ForYear(IReadOnlyList<InsuranceWageLimit> limits, int year)
    {
        InsuranceWageLimit? found = null;
        foreach (var limit in limits.OrderBy(r => r.Year))
        {
            if (limit.Year > year) break;
            found = limit;
        }

        return found ?? limits.OrderBy(r => r.Year).FirstOrDefault();
    }

    /// <summary>هل الجدول فيه صف للسنة دي فعلًا (لو لأ، الحدود محتاجة تحديث).</summary>
    public static bool CoversYear(IReadOnlyList<InsuranceWageLimit> limits, int year) =>
        limits.Any(r => r.Year == year);

    private static bool TryMoney(string text, out decimal value) =>
        decimal.TryParse(text, System.Globalization.NumberStyles.Number,
            System.Globalization.CultureInfo.InvariantCulture, out value);
}
