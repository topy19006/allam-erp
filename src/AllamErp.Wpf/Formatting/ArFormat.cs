using System.Globalization;

namespace AllamErp.Wpf.Formatting;

/// <summary>
/// تنسيق الأرقام داخل نص عربي. في RTL علامة النسبة المئوية بتتقفّل قبل الرقم،
/// والإشارة السالبة والأقواس بتتقلب، فبنلف الرقم كله في LTR isolate (U+2066 … U+2069)
/// عشان «-55.8%» تظهر «-55.8%» مش «%55.8-»، و«(8,352.50)» تفضل زي ما هي.
/// </summary>
public static class ArFormat
{
    private const string Lri = "\u2066";
    private const string Pdi = "\u2069";

    /// <summary>لف نص في عزل اتجاه من اليسار لليمين.</summary>
    public static string Isolate(string text) => Lri + text + Pdi;

    public static string Number(decimal value, string format = "N0") =>
        Isolate(value.ToString(format, CultureInfo.InvariantCulture));

    public static string Percent(decimal value, string format = "N0") =>
        Isolate(value.ToString(format, CultureInfo.InvariantCulture) + "%");

    /// <summary>
    /// شيل عوازل الاتجاه من نص قبل ما يدخل ملف (Excel/PDF/Word). العزل للشاشة بس،
    /// والمستند بيتعامل مع الاتجاه بنفسه.
    /// </summary>
    public static string Strip(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? string.Empty;
        return text.Replace("\u2066", string.Empty).Replace("\u2069", string.Empty)
                   .Replace("\u200E", string.Empty).Replace("\u200F", string.Empty);
    }

    public static string Money(decimal value) =>
        Isolate(Math.Round(value, 2, MidpointRounding.AwayFromZero).ToString("N2", CultureInfo.InvariantCulture));
}
