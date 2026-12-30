using System.Collections.ObjectModel;
using System.Globalization;
using System.Reflection;

namespace AllamErp.Wpf.Services;

/// <summary>
/// فلتر بحث محلي موحّد للجداول: بيطابق نص البحث مع القيم الظاهرة في الصف (النصوص والأرقام)
/// من غير أي استعلام على الداتابيز. كل شاشة بتحتفظ بـ<see cref="_all"/> وبتنادي
/// <c>Apply</c> بعد التحميل ومن <c>OnSearchTextChanged</c>.
/// </summary>
public static class LocalSearch
{
    public static void Apply<T>(ObservableCollection<T> target, IReadOnlyList<T> all, string? term)
    {
        var text = (term ?? string.Empty).Trim();
        target.Clear();
        foreach (var row in all)
        {
            if (text.Length == 0 || Matches(row, text)) target.Add(row);
        }
    }

    /// <summary>صف واحد يطابق نص البحث؟ (للجداول اللي عندها فلاتر تانية غير البحث).</summary>
    public static bool Contains<T>(T row, string? term)
    {
        var text = (term ?? string.Empty).Trim();
        return text.Length == 0 || Matches(row, text);
    }

    private static bool Matches<T>(T row, string term)
    {
        if (row is null) return false;

        foreach (var property in row.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length > 0) continue;

            var name = property.Name;
            // معرّفات داخلية وحالات لونية مش ظاهرة للمستخدم — مش بتدخل البحث.
            if (name == "Id" || name.EndsWith("Id", StringComparison.Ordinal)
                || name.EndsWith("Tone", StringComparison.Ordinal)
                || name.EndsWith("ToneValue", StringComparison.Ordinal))
                continue;

            object? value;
            try
            {
                value = property.GetValue(row);
            }
            catch
            {
                continue;
            }

            switch (value)
            {
                case null:
                    continue;
                case string text:
                    if (text.Contains(term, StringComparison.OrdinalIgnoreCase)) return true;
                    break;
                case decimal or double or float or int or long or short or byte:
                    if (NumberMatches(value, term)) return true;
                    break;
            }
        }

        return false;
    }

    private static bool NumberMatches(object value, string term)
    {
        var raw = Convert.ToString(value, CultureInfo.InvariantCulture);
        if (!string.IsNullOrEmpty(raw) && raw.Contains(term, StringComparison.OrdinalIgnoreCase)) return true;

        try
        {
            var formatted = Convert.ToDecimal(value, CultureInfo.InvariantCulture).ToString("N2", CultureInfo.InvariantCulture);
            return formatted.Contains(term, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }
}
