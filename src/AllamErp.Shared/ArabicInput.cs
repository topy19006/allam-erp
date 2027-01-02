using System.Globalization;
using System.Text;

namespace AllamErp.Shared;

/// <summary>
/// قراءة الأرقام والتواريخ اللي المستخدم بيكتبها بالعربي أو بالإنجليزي.
/// محمد بيكتب عربي، فخانة السعر ممكن تيجي «١٢٥٠» أو «١٢٥٠٫٥» أو «1,250.5»،
/// والتاريخ ممكن يكون «٢٠٢٦-١٢-٣١» أو «31/12/2026».
/// القاعدة: أي إدخال مفهوم بيتقري صح، وأي إدخال مش مفهوم بيفشل (false) عشان الشاشة
/// تطلع رسالة — مش يتحول لصفر بهدوء.
/// </summary>
public static class ArabicInput
{
    /// <summary>أرقام عربية-هندية (٠-٩) وفارسية (۰-۹) للأسكي، والفاصلة العشرية «٫» والفاصلة الألفية «٬».</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        var builder = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            builder.Append(ch switch
            {
                >= '\u0660' and <= '\u0669' => (char)('0' + (ch - '\u0660')), // ٠-٩
                >= '\u06F0' and <= '\u06F9' => (char)('0' + (ch - '\u06F0')), // ۰-۹
                '\u066B' => '.', // ٫ الفاصلة العشرية العربية
                '\u066C' => ',', // ٬ الفاصلة الألفية العربية
                '\u060C' => ',', // ، الفاصلة العربية
                '\u00A0' or '\u200F' or '\u200E' or '\u202A' or '\u202C' => ' ', // مسافات وعلامات اتجاه
                _ => ch
            });
        }

        return builder.ToString().Trim();
    }

    /// <summary>
    /// رقم من خانة إدخال. الخانة الفاضية بتاخد <paramref name="emptyValue"/> (افتراضي صفر)
    /// وترجّع true، وأي نص تاني مش رقم بيرجّع false.
    /// </summary>
    /// <summary>
    /// تطبيع نص بحث رقمي: أرقام عربية → إنجليزية، وشيل الفاصلة الألفية والمسافات،
    /// عشان «١٬٢٣٤٫٥٧» و«1,234.57» و«1234.57» كلهم يوصلوا لنفس السجل في البحث.
    /// </summary>
    public static string NormalizeNumberSearch(string? text) =>
        Normalize(text).Replace(",", string.Empty).Replace(" ", string.Empty);

    public static bool TryNumber(string? text, out decimal value, decimal emptyValue = 0m)
    {
        var normalized = Normalize(text);
        if (normalized.Length == 0)
        {
            value = emptyValue;
            return true;
        }

        // حروف العزل اللي الشاشة بتحطها حوالين الرقم (LRE/RLE/PDF/LRI/RLI/FSI/PDI).
        // الشاشة بتعزل عشان الاتجاه، والرقم نفسه مش جزء من النص — فلازم تتشال قبل التحليل.
        normalized = normalized
            .Replace("\u202A", string.Empty).Replace("\u202B", string.Empty)
            .Replace("\u202C", string.Empty).Replace("\u202D", string.Empty)
            .Replace("\u202E", string.Empty)
            .Replace("\u2066", string.Empty).Replace("\u2067", string.Empty)
            .Replace("\u2068", string.Empty).Replace("\u2069", string.Empty);

        // مسافات جوه الرقم بتتشال (١ ٢٥٠ مكتوبة غلط)، والكسر العشري ممكن يكون «٫» أو «.»
        normalized = normalized.Replace(" ", string.Empty).Replace("\u066B", ".");

        // السالب بين قوسين هو شكل العرض في البرنامج: (8,352.50). من غير ما نفكهم،
        // الخلية بتتحوّل نص في إكسل والاستيراد بيعتبرها مش رقم.
        var negative = false;
        if (normalized.Length > 2 && normalized[0] == '(' && normalized[^1] == ')')
        {
            negative = true;
            normalized = normalized[1..^1].Trim();
        }

        // قراءة صريحة بـInvariant بعد التطبيع: النتيجة مش بتتغير مع كولتور الجهاز.
        if (!decimal.TryParse(normalized, NumberStyles.Number | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out value))
        {
            value = 0m;
            return false;
        }

        if (negative) value = -Math.Abs(value);
        return true;
    }

    /// <summary>
    /// رقم إجباري: الخانة الفاضية مش صفر — دي «ما حددش». سعر أو تكلفة أو كمية في سطر مستند
    /// لو اتسابت فاضية، الشاشة لازم تطلب القيمة بدل ما تحفظ صفر.
    /// </summary>
    public static bool TryRequiredNumber(string? text, out decimal value)
    {
        if (Normalize(text).Length == 0) { value = 0m; return false; }
        return TryNumber(text, out value);
    }

    /// <summary>رقم صحيح من خانة إدخال (عدد قطع، عدد ألوان…).</summary>
    public static bool TryInt(string? text, out int value, int emptyValue = 0)
    {
        value = emptyValue;
        if (string.IsNullOrWhiteSpace(Normalize(text))) return true;
        if (!TryNumber(text, out var number)) return false;
        if (number != decimal.Truncate(number)) return false;
        if (number < int.MinValue || number > int.MaxValue) return false;
        value = (int)number;
        return true;
    }

    /// <summary>التواريخ المقبولة: 2026-12-31 · 31/12/2026 · 31-12-2026 · 2026/12/31 (وبالأرقام العربية).</summary>
    public static bool TryDate(string? text, out DateOnly value)
    {
        value = default;
        var normalized = Normalize(text).Replace(' ', '/');
        if (normalized.Length == 0) return false;

        var formats = new[]
        {
            "yyyy-MM-dd", "yyyy/MM/dd", "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "d-M-yyyy",
            "dd.MM.yyyy", "d.M.yyyy"
        };

        if (DateOnly.TryParseExact(normalized, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out value))
            return true;

        return DateOnly.TryParse(normalized, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
    }

    /// <summary>
    /// شيل حروف العزل والاتجاه من نص خارج للشاشة (CSV، إكسل، ملف، بحث).
    /// العزل شغل الشاشة: حروفه بتتكتب في الملف وبتوسّخه، وبتكسر أي مقارنة نص،
    /// وبتخلي «8,352.50» و«‪8,352.50‬» قيمتين مختلفتين.
    /// </summary>
    public static string StripDirection(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? string.Empty;
        return text
            .Replace("\u202A", string.Empty).Replace("\u202B", string.Empty)
            .Replace("\u202C", string.Empty).Replace("\u202D", string.Empty)
            .Replace("\u202E", string.Empty)
            .Replace("\u2066", string.Empty).Replace("\u2067", string.Empty)
            .Replace("\u2068", string.Empty).Replace("\u2069", string.Empty)
            .Replace("\u200E", string.Empty).Replace("\u200F", string.Empty);
    }

    /// <summary>
    /// رقم لخانة إدخال: أرقام لاتينية بنقطة عشرية، من غير حروف عزل.
    /// المستخدم بيكتب «٥٠٠٠» وTryNumber بيقراها، واللي بيتعرض «5000» على أي جهاز.
    /// العرض بكولتور الجهاز معناه رقم بيتكتب بشكل وبيتقرأ بشكل تاني (خانة الرقم الضريبي).
    /// </summary>
    public static string NumberText(decimal value, string format = "0.##") =>
        value.ToString(format, CultureInfo.InvariantCulture);

    /// <summary>التاريخ للعرض بالشكل اللي الشاشات بتستخدمه (سنة-شهر-يوم).</summary>
    public static string DateText(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
