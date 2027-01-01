namespace AllamErp.Shared;

/// <summary>
/// علامات الاتجاه المخفية — نسخة واحدة لكل المشروع: بتيجي من Excel والنسخ من الويب
/// (U+200F في ar-EG مثلًا)، ومالهاش أي رسم، لكن وجودها بيخلّي ترتيب النص معتمد على
/// سلوك مكتبة التشكيل، وده بيتغيّر من إصدار لإصدار. أي نص بيتكتب على فيلم أو مستند
/// أو ملف مُصدَّر بيتنضّف هنا الأول.
/// </summary>
public static class BidiText
{
    /// <summary>
    /// بيشيل علامات الاتجاه والتحكم: LRM/RLM/ALM (200E/200F/061C)،
    /// التضمين والتجاوز (202A–202E)، العزل (2066–2069)، وBOM (FEFF).
    /// </summary>
    public static string Clean(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        var cleaned = new System.Text.StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (IsBidiControl(c)) continue;
            cleaned.Append(c);
        }

        return cleaned.ToString();
    }

    public static bool IsBidiControl(char c) => c switch
    {
        '\u200E' => true, // LRM
        '\u200F' => true, // RLM
        '\u061C' => true, // ALM
        >= '\u202A' and <= '\u202E' => true, // LRE/RLE/PDF/LRO/RLO
        >= '\u2066' and <= '\u2069' => true, // LRI/RLI/FSI/PDI
        '\uFEFF' => true, // BOM / zero-width no-break space
        _ => false,
    };
}
