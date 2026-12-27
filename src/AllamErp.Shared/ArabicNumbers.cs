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
    // المنطق كله في ArabicInput (٢٧ ديسمبر): دي واجهة قديمة بسيطة عشان النداءات الموجودة تفضل شغالة.
    public static string Normalize(string? text) => ArabicInput.Normalize(text);

    public static bool HasArabicDigits(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        foreach (var c in text)
            if (c is >= '\u0660' and <= '\u0669' or >= '\u06F0' and <= '\u06F9')
                return true;
        return false;
    }

    /// <summary>الخانة الفاضية عندنا «مش رقم» (false) — الشاشات بتقول للمستخدم اكتب المبلغ.</summary>
    public static bool TryParseDecimal(string? text, out decimal value)
    {
        if (string.IsNullOrWhiteSpace(ArabicInput.Normalize(text)))
        {
            value = 0m;
            return false;
        }

        return ArabicInput.TryNumber(text, out value);
    }

    public static decimal ParseDecimal(string? text, decimal fallback = 0m) =>
        ArabicInput.TryNumber(text, out var value) ? value : fallback;

    public static bool TryParseInt(string? text, out int value) => ArabicInput.TryInt(text, out value);

    public static int ParseInt(string? text, int fallback = 0) =>
        ArabicInput.TryInt(text, out var value) ? value : fallback;
}
