using System.Globalization;

namespace AllamErp.Wpf.Formatting;

/// <summary>
/// تنسيق الأرقام داخل نص عربي. في RTL علامة النسبة المئوية بتتقفّل قبل الرقم،
/// والإشارة السالبة والأقواس بتتقلب، فبنلف الرقم كله في تضمين LTR
/// (U+202A … U+202C) عشان «-55.8%» تظهر «-55.8%» مش «%55.8-»،
/// و«(8,352.50)» تفضل زي ما هي.
///
/// ليه LRE/PDF مش حروف العزل U+2066/U+2069؟ محرك نصوص WPF مش بينفّذ حروف العزل
/// اللي اتضافت في Unicode 6.3، فبيتجاهلها ويسيب الرقم محكوم باتجاه الفقرة العربي —
/// وده اللي كان بيطلّع «%67.9-» في شاشة أرباح الأقسام. أكواد التضمين الصريحة
/// مدعومة عنده وبتعمل نفس الشغل.
/// </summary>
public static class ArFormat
{
    private const string Lre = "\u202A";
    private const string Pdf = "\u202C";
    private const string Lrm = "\u200E";

    /// <summary>لف نص في تضمين اتجاه من اليسار لليمين.</summary>
    public static string Isolate(string text) => Lre + text + Pdf;

    /// <summary>زي <see cref="Isolate"/> بس بيسيب «—» (مفيش رقم) زي ما هي — مش رقم عشان يتلف.</summary>
    public static string IsolateUnlessDash(string text) =>
        text == MoneyFormat.Placeholder ? text : Isolate(text);

    public static string Number(decimal value, string format = "N0") =>
        Isolate(value.ToString(format, CultureInfo.InvariantCulture));

    /// <summary>
    /// علامة النسبة بتلزق في الرقم بـLRM قبل التضمين: WPF بيتجاهل تضمين LRE في بعض
    /// الـTextBlocks (كروت الأرقام في لوحة المالك والرئيسية)، فالنسبة كانت بتتقفّل على
    /// شمال الرقم («%100.0») بدل ما تفضل على يمينه («100.0%»). الـLRM بيخلي علامة
    /// النسبة جزء من الرقم نفسه، فبتترسم على يمينه في أي اتجاه فقرة.
    /// </summary>
    public static string Percent(decimal value, string format = "N0") =>
        Isolate(value.ToString(format, CultureInfo.InvariantCulture) + "%" + Lrm);

    /// <summary>
    /// نسبة ممكن تكون مش معروفة: <c>null</c> معناها «مفيش نسبة» وبتتعرض «—»، مش ٠٪.
    /// الهامش بيتحسب في <see cref="AllamErp.Domain.Calculators.MarginMath"/> وبيرجع null لما
    /// التكلفة مش مسجّلة أو السعر لسه ما اتحددش.
    /// </summary>
    public static string Percent(decimal? value, string format = "N0") =>
        value is { } percent ? Percent(percent, format) : MoneyFormat.Placeholder;

    /// <summary>
    /// شيل حروف الاتجاه من نص قبل ما يدخل ملف (Excel/PDF/Word). التضمين للشاشة بس،
    /// والمستند بيتعامل مع الاتجاه بنفسه.
    /// </summary>
    public static string Strip(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? string.Empty;
        return text.Replace("\u202A", string.Empty).Replace("\u202C", string.Empty)
                   .Replace("\u2066", string.Empty).Replace("\u2069", string.Empty)
                   .Replace("\u200E", string.Empty).Replace("\u200F", string.Empty);
    }

    public static string Money(decimal value) =>
        Isolate(Math.Round(value, 2, MidpointRounding.AwayFromZero).ToString("N2", CultureInfo.InvariantCulture));
}
