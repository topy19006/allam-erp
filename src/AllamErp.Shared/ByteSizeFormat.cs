using System.Globalization;

namespace AllamErp.Shared;

/// <summary>
/// حجم ملف بنص واحد في البرنامج كله — نفس الوحدة ونفس الأرقام في كل شاشة.
///
/// كان فيه أكتر من تنسيق: واحد بيكتب «م.ب» والتاني «ميجا»، وواحد بيختار الوحدة بحلقة
/// والتاني بحد ثابت — فنفس النسخة الاحتياطية طلعت «1.1 م.ب» في شاشة و«1.1 جيجا» في تانية.
/// وحجم النسخة هو الرقم اللي بيقول للمستخدم إن النسخة كاملة ولا فاضية، فغلطه بيضرب الثقة.
/// </summary>
public static class ByteSizeFormat
{
    private const long Kilo = 1024L;
    private const long Mega = Kilo * 1024L;
    private const long Giga = Mega * 1024L;

    /// <summary>«—» للصفر أو السالب: مش حجم ده، ده «مفيش ملف».</summary>
    public const string None = "\u2014";

    /// <summary>
    /// الحدود صريحة، مش حلقة: أقل من كيلو = بايت · أقل من ميجا = ك.ب · أقل من جيجا = ميجا · فوقها جيجا.
    /// </summary>
    public static string Human(long bytes)
    {
        if (bytes <= 0) return None;

        if (bytes < Kilo) return $"{bytes.ToString("N0", CultureInfo.InvariantCulture)} بايت";
        if (bytes < Mega) return $"{(bytes / (double)Kilo).ToString("0.#", CultureInfo.InvariantCulture)} ك.ب";
        if (bytes < Giga) return $"{(bytes / (double)Mega).ToString("0.#", CultureInfo.InvariantCulture)} ميجا";

        return $"{(bytes / (double)Giga).ToString("0.#", CultureInfo.InvariantCulture)} جيجا";
    }
}
