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
    public static bool TryNumber(string? text, out decimal value, decimal emptyValue = 0m)
    {
        var normalized = Normalize(text);
        if (normalized.Length == 0)
        {
            value = emptyValue;
            return true;
        }

        // مسافات جوه الرقم بتتشال (١ ٢٥٠ مكتوبة غلط)، والكسر العشري ممكن يكون «٫» أو «.»
        normalized = normalized.Replace(" ", string.Empty).Replace("\u066B", ".");
        normalized = ApplyCommaRule(normalized);

        // قراءة صريحة بـInvariant بعد التطبيع: النتيجة مش بتتغير مع كولتور الجهاز.
        if (decimal.TryParse(normalized, NumberStyles.Number | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out value))
            return true;

        value = 0m;
        return false;
    }

    /// <summary>
    /// قاعدة الفاصلة: «12,5» عشري (12.5) و«1,250» ألف (1250).
    /// فاصلة واحدة وبعدها رقم أو رقمين = عشري، تلاتة = آلاف، وأكتر من فاصلة = آلاف.
    /// من غير القاعدة دي الفاصلة بتتقرا آلاف على طول، فـ«12,5» تبقى 125 — عشرة أضعاف الرقم.
    /// </summary>
    private static string ApplyCommaRule(string text)
    {
        var first = text.IndexOf(',');
        if (first < 0) return text;

        var commas = 0;
        foreach (var ch in text) if (ch == ',') commas++;

        // أكتر من فاصلة: كلها آلاف (1,250,000)
        if (commas > 1) return text.Replace(",", string.Empty);

        var after = text.Length - first - 1;
        // فاصلة واحدة وبعدها رقم أو رقمين: عشري
        if (after == 1 || after == 2)
            return text.Replace(',', '.');

        // فاصلة واحدة وبعدها تلاتة أو أكتر: آلاف
        return text.Replace(",", string.Empty);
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


    /// <summary>الرقم للعرض والإدخال بصيغة يقراها <see cref="TryNumber"/> (أرقام أسكي، نقطة عشرية).</summary>
    public static string NumberText(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    /// <summary>التاريخ للعرض بالشكل اللي الشاشات بتستخدمه (سنة-شهر-يوم).</summary>
    public static string DateText(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
