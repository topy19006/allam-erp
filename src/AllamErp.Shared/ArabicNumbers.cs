using System.Globalization;
using System.Text;

namespace AllamErp.Shared;

/// <summary>
/// الأرقام العربية-الهندية (٠١٢٣٤٥٦٧٨٩) والفاصلة العشرية العربية (٫) والفاصلة الألفية (٬).
/// محمد بيكتب عربي على كيبورد عربي، فـ«٥٠٠» بتوصل للبرنامج كنص فيه أرقام عربية —
/// و`decimal.TryParse` بـInvariantCulture بيرفضها، فالحقل بيتحول صفر بصمت.
/// كل تحويل رقمي في المشروع يعدّي من هنا، مفيش نسخة تانية من المنطق ده.
/// </summary>
public static class ArabicNumbers
{
    /// <summary>بيحوّل الأرقام العربية والإيرانية والفواصل العربية لشكل لاتيني، وسايب أي حاجة تانية زي ما هي.</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        var changed = false;
        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            switch (c)
            {
                // ٠-٩ عربية-هندية
                case >= '\u0660' and <= '\u0669':
                    builder.Append((char)('0' + (c - '\u0660')));
                    changed = true;
                    break;
                // ۰-۹ فارسية
                case >= '\u06F0' and <= '\u06F9':
                    builder.Append((char)('0' + (c - '\u06F0')));
                    changed = true;
                    break;
                // ٫ الفاصلة العشرية العربية
                case '\u066B':
                    builder.Append('.');
                    changed = true;
                    break;
                // ٬ الفاصلة الألفية العربية، و، العربية (لو دخلت في رقم)
                case '\u066C' or '\u060C':
                    builder.Append(',');
                    changed = true;
                    break;
                //  Negative sign / arabic minus
                case '\u2212':
                    builder.Append('-');
                    changed = true;
                    break;
                default:
                    builder.Append(c);
                    break;
            }
        }

        return changed ? builder.ToString() : text;
    }

    /// <summary>هل النص فيه أرقام عربية أصلاً؟ (بنستخدمها للتشخيص والاختبارات)</summary>
    public static bool HasArabicDigits(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        foreach (var c in text)
            if (c is >= '\u0660' and <= '\u0669' or >= '\u06F0' and <= '\u06F9')
                return true;
        return false;
    }

    /// <summary>
    /// تحويل رقم مكتوب بأي شكل (عربي/لاتيني، بفواصل أو بدون) لـdecimal.
    /// بيرجع false لنص فاضي أو نص مش رقم — عشان المستدعي يقرر يعرض رسالة بدل ما ياخد صفر.
    /// </summary>
    public static bool TryParseDecimal(string? text, out decimal value)
    {
        value = 0m;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var normalized = Normalize(text).Trim();

        // علامة عشرية واحدة بس: لو فيه أكتر من واحدة، النص مش رقم.
        if (normalized.Count(c => c == '.') > 1) return false;

        return decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>زي TryParseDecimal بس بيرجّع fallback بدل false — للحقول اللي ليها قيمة افتراضية.</summary>
    public static decimal ParseDecimal(string? text, decimal fallback = 0m) =>
        TryParseDecimal(text, out var value) ? value : fallback;

    public static bool TryParseInt(string? text, out int value)
    {
        value = 0;
        if (!TryParseDecimal(text, out var number)) return false;
        if (number != decimal.Truncate(number)) return false;
        if (number < int.MinValue || number > int.MaxValue) return false;
        value = (int)number;
        return true;
    }

    public static int ParseInt(string? text, int fallback = 0) =>
        TryParseInt(text, out var value) ? value : fallback;
}
