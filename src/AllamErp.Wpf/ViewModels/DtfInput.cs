using System.Globalization;

namespace AllamErp.Wpf.ViewModels;

/// <summary>
/// قراءة الأرقام والتواريخ في شاشات DTF: بتقبل الأرقام العربية (٠١٢) والفاصلة العربية (٫)،
/// وبترفض الفاصلة كفاصل آلاف عشان «10,5» تتحسب ١٠٫٥ مش ١٠٥.
/// </summary>
internal static class DtfInput
{
    private const NumberStyles NumberStyle =
        NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint |
        NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite;

    public static decimal Parse(string? text) => TryParse(text, out var value) ? value : 0m;

    public static bool TryParse(string? text, out decimal value)
    {
        value = 0m;
        var normalized = Normalize(text);
        if (normalized.Length == 0) return false;
        return decimal.TryParse(normalized, NumberStyle, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>تاريخ مقروء بأي شكل معتاد: 2026-12-31 أو 31/12/2026 أو ٣١‏/١٢‏/٢٠٢٦.</summary>
    public static bool TryParseDate(string? text, out DateOnly date)
    {
        date = default;
        if (string.IsNullOrWhiteSpace(text)) return false;

        // الشاشة بتعرض يوم/شهر/سنة — AppDate بيقبل dd/MM/yyyy وISO، والتطبيع بيغطي الفواصل المختلفة.
        if (AppDate.TryParse(Normalize(text), out date)) return true;
        var normalized = Normalize(text).Replace('/', '-').Replace('.', '-').Trim();
        return DateOnly.TryParse(normalized, CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
               || DateOnly.TryParse(normalized, CultureInfo.CurrentCulture, DateTimeStyles.None, out date);
    }

    private static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;

        var trimmed = text.Trim();
        var builder = new System.Text.StringBuilder(trimmed.Length);
        foreach (var ch in trimmed)
        {
            builder.Append(ch switch
            {
                >= '\u0660' and <= '\u0669' => (char)('0' + (ch - '\u0660')), // ٠-٩
                >= '\u06F0' and <= '\u06F9' => (char)('0' + (ch - '\u06F0')), // ۰-۹
                '\u066B' => '.',                                              // فاصلة عشرية عربية
                '\u066C' => ' ',                                              // فاصل آلاف عربي
                _ => ch
            });
        }

        var result = builder.ToString();
        if (result.Contains('.'))
            return result.Replace(",", string.Empty).Replace(" ", string.Empty);

        var commas = 0;
        foreach (var ch in result)
        {
            if (ch == ',') commas++;
        }

        return commas == 1
            ? result.Replace(',', '.')
            : result.Replace(",", string.Empty).Replace(" ", string.Empty);
    }
}
