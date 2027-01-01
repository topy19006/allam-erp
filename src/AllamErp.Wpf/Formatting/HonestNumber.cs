using System.Globalization;

namespace AllamErp.Wpf.Formatting;

/// <summary>
/// رقم بيتعرض بصدق: لو القيمة مش مسجلة أو الأساس صفر، بيتعرض «—» مش صفر.
///
/// الفرق مش شكلي: «تكلفة 0.00» بتتقري «مجانًا»، و«هامش 0%» بتتقري «مفيش ربح» — والاتنين
/// ممكن يخلّوا صاحب الشغل يسعّر غلط وهو واثق. الصفر رقم حقيقي، و«مش مسجل» مش رقم.
/// </summary>
public static class HonestNumber
{
    /// <summary>علامة «مفيش رقم» — نفس علامة MoneyFormat.Placeholder (U+2014).</summary>
    public const string None = MoneyFormat.Placeholder;

    /// <summary>فلوس: القيمة الفاضية بتطلع «—» بدل 0.00.</summary>
    public static string Money(decimal? value) => value is { } amount ? MoneyFormat.Plain(amount) : None;

    /// <summary>فلوس من غير أقواس السالب — للسطور اللي جنبها كلمة بتقول الإشارة.</summary>
    public static string MoneyPlain(decimal? value) =>
        value is { } amount ? amount.ToString("N2", CultureInfo.InvariantCulture) : None;

    /// <summary>نسبة: الأساس صفر أو مش موجود معناها «مفيش بيانات»، مش ٠٪.</summary>
    public static string Percent(decimal value, decimal? basis) =>
        basis is { } b && b != 0m ? MoneyFormat.PercentPlain(value, "0.0") : None;

    /// <summary>نسبة بأساس منطقي (زي «فيه فترة سابقة») — للأنواع اللي بتحسب الأساس بنفسها.</summary>
    public static string Percent(decimal value, bool hasBasis, string format = "0.0") =>
        hasBasis ? MoneyFormat.PercentPlain(value, format) : None;

    /// <summary>عدد: القيمة الفاضية «—».</summary>
    public static string Count(decimal? value) =>
        value is { } number ? number.ToString("N0", CultureInfo.InvariantCulture) : None;
}
