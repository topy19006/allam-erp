using System.Globalization;

namespace AllamErp.Wpf.Formatting;

/// <summary>
/// بند ١٤٣: شكل واحد لكل المبالغ في الشاشات اللي بتستعملها —
/// فاصل آلاف، منزلتين عشريتين، والسالب بين قوسين (واللون بيتحدد في XAML).
/// التقريب لمنزلتين بيحصل قبل فحص الإشارة، فالقيمة السالبة الصغيرة اللي
/// بتتقرب لصفر (زي -0.001) بتتعرض «0.00» مش «(0.00)» ولا «-0.00».
/// </summary>
public static class MoneyFormat
{
    private static decimal Rounded(decimal value)
    {
        var rounded = Math.Round(value, 2, MidpointRounding.AwayFromZero);
        return rounded == 0m ? 0m : rounded;
    }

    /// <summary>
    /// عزل اتجاه: الرقم والأقواس والإشارة بيتلفوا في LTR isolate عشان يترسموا صح
    /// جوه نص عربي. من غيره «-55.8%» بتظهر «%55.8-» و«(8,352.50)» بتتقلب.
    /// </summary>
    public static string Ltr(string text) => ArFormat.Isolate(text);

    public static string Amount(decimal value) => Ltr(Plain(value));

    /// <summary>
    /// مبلغ **من غير** حروف عزل — للقيم اللي بتتصدّر (CSV/PDF/فاتورة): حروف العزل بتتكتب
    /// في الملف وبتوسّخ النص. السالب بين قوسين زي <see cref="Amount"/>، والأقواس آمنة
    /// اتجاهيًا فمحتاجة عزل.
    /// </summary>
    public static string Plain(decimal value)
    {
        var rounded = Rounded(value);
        return rounded < 0m
            ? "(" + Math.Abs(rounded).ToString("N2", CultureInfo.InvariantCulture) + ")"
            : rounded.ToString("N2", CultureInfo.InvariantCulture);
    }

    /// <summary>نسبة مئوية **من غير** حروف عزل — للقيمة اللي بتتصدّر أو بتتقارن كنص.</summary>
    public static string PercentPlain(decimal value, string format = "0.0") =>
        Rounded(value).ToString(format, CultureInfo.InvariantCulture) + "%";

    /// <summary>نسبة مئوية معزولة الاتجاه — بتتعرض صح سواء كانت موجبة أو سالبة.</summary>
    public static string Percent(decimal value) => ArFormat.Percent(Rounded(value), "0.0");

    /// <summary>نسبة مش معروفة (هامش تكلفته مش مسجّلة) بتتعرض «—» مش ٠٫٠٪.</summary>
    public static string Percent(decimal? value) => value is { } pct ? Percent(pct) : Placeholder;

    /// <summary>
    /// علامة «مفيش رقم لسه» — كل شاشة بتعرضها بدل الصفر قبل ما البيانات توصل
    /// لازم تستخدم الحرف ده بالظبط (U+2014)، مش شرطة عادية ولا شرطة قصيرة.
    /// </summary>
    public const string Placeholder = "\u2014";

    public static string OrDash(decimal value) => Rounded(value) == 0m ? Placeholder : Amount(value);

    public static bool IsNegative(decimal value) => Rounded(value) < 0m;
}
