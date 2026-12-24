namespace AllamErp.Domain.Common;

/// <summary>
/// ترتيب ألوان البرس في السلك سكرين — قاعدة المصنع: الأرضية الأول، بعدها الألوان،
/// و**الأسود آخر لون**، لأنه بيتطبع على باقي الألوان ولو اتطبع بدري بيغطيها.
/// الترتيب ده افتراضي؛ تقدر تقفله من الإعدادات (Printing.SilkBlackLast = false)
/// لو الشغلانة عايزة ترتيب تاني، وساعتها الترتيب اللي المستخدم كتبه بيمشي زي ما هو.
/// </summary>
public static class SilkPressOrder
{
    /// <summary>أسماء الأسود اللي بتتكتب في الشغل اليومي.</summary>
    private static readonly string[] BlackNames = { "أسود", "اسود", "أسود مطفي", "أسود لامع", "black" };

    public static bool IsBlack(string? colorName)
    {
        if (string.IsNullOrWhiteSpace(colorName)) return false;
        var name = colorName.Trim();
        return BlackNames.Any(black => name.Contains(black, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>يرتّب الألوان للعرض والطباعة: كل الألوان بترتيبها، والأسود آخر واحد.</summary>
    public static IReadOnlyList<T> Apply<T>(IEnumerable<T> colors, Func<T, string?> colorName, Func<T, int> printOrder)
        => colors
            .OrderBy(color => IsBlack(colorName(color)) ? 1 : 0)
            .ThenBy(printOrder)
            .ToList();

    /// <summary>
    /// ترقيم جديد بعد أي إضافة أو حذف: الألوان الأولى بترتيبها الحالي، والأسود في الآخر.
    /// بيرجّع خريطة (اللون → الترتيب الجديد) بنفس ترتيب القايمة اللي جاية.
    /// </summary>
    public static IReadOnlyList<int> Renumber(IEnumerable<string?> colorNames)
    {
        var names = colorNames.ToList();
        var orders = new int[names.Count];
        var next = 1;

        for (var i = 0; i < names.Count; i++)
        {
            if (IsBlack(names[i])) continue;
            orders[i] = next++;
        }

        for (var i = 0; i < names.Count; i++)
        {
            if (!IsBlack(names[i])) continue;
            orders[i] = next++;
        }

        return orders;
    }
}
