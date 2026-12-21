using System.Globalization;

namespace AllamErp.Wpf.Formatting;

/// <summary>
/// تنسيق الأرقام داخل نص عربي. علامة النسبة المئوية بعد الرقم في RTL بتتقفّل قبله،
/// فبنحط علامة LTR (U+200E) قبل الرقم عشان «65%» تفضل زي ما هي.
/// </summary>
public static class ArFormat
{
    private const string Lrm = "\u200E";

    public static string Number(decimal value, string format = "N0") =>
        Lrm + value.ToString(format, CultureInfo.InvariantCulture);

    public static string Percent(decimal value, string format = "N0") =>
        Lrm + value.ToString(format, CultureInfo.InvariantCulture) + "%";
}
