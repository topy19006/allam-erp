namespace AllamErp.Shared;

/// <summary>
/// شهر في كومبو: <see cref="Display"/> اللي المستخدم بيشوفه، و<see cref="Value"/> اللي
/// الكود بيشتغل بيه (ISO «yyyy-MM»).
///
/// السبب: شاشات المسير كانت بتعرض <c>2027-01</c> في حقل إدخال — نص تقني بيتطلب من صاحب
/// المطبعة يكتبه. الكومبو ده طبقة عرض بس: القيمة اللي بتوصل للخدمة والمقارنات وأسماء
/// الملفات هي **نفس** الـISO القديمة بالحرف، فمفيش منطق اتغيّر.
/// </summary>
public sealed record MonthOption(string Value, string Display)
{
    /// <summary>«يناير 2027» — عرض للشهر.</summary>
    public override string ToString() => Display;
}

public static class MonthOptions
{
    /// <summary>أسماء الشهور بالأرقام الغربية زي باقي الشاشات (مش صيغة ar-EG الطويلة).</summary>
    public static readonly string[] ArabicMonths =
    {
        "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو",
        "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر"
    };

    /// <summary>ISO «yyyy-MM» — التمثيل الداخلي الوحيد.</summary>
    public static string Iso(int year, int month) =>
        year.ToString("D4", System.Globalization.CultureInfo.InvariantCulture) + "-" +
        month.ToString("D2", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>«يناير 2027».</summary>
    public static string Display(int year, int month) => $"{ArabicMonths[month - 1]} {year}";

    /// <summary>خيار الشهر من ISO «yyyy-MM»؛ بيرجع null لو النص مش بصيغة صحيحة.</summary>
    public static MonthOption? FromIso(string? iso)
    {
        if (string.IsNullOrWhiteSpace(iso)) return null;
        var parts = iso.Split('-');
        if (parts.Length != 2) return null;
        if (!int.TryParse(parts[0], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var year)) return null;
        if (!int.TryParse(parts[1], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var month)) return null;
        if (year < 1900 || year > 2200 || month < 1 || month > 12) return null;
        return new MonthOption(Iso(year, month), Display(year, month));
    }

    /// <summary>
    /// لستة الشهور حوالين شهر معيّن: <paramref name="back"/> ورا و<paramref name="forward"/> قدام.
    /// الافتراضي سنة ورا وسنة قدام — المسير بيتقفل ويتفتح على شهور قريبة من النهاردة.
    /// </summary>
    public static IReadOnlyList<MonthOption> Around(int year, int month, int back = 12, int forward = 12)
    {
        var list = new List<MonthOption>(back + forward + 1);
        var start = new DateTime(year, month, 1).AddMonths(-back);
        for (var i = 0; i <= back + forward; i++)
        {
            var point = start.AddMonths(i);
            list.Add(new MonthOption(Iso(point.Year, point.Month), Display(point.Year, point.Month)));
        }

        return list;
    }
}
