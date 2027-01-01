using System.Globalization;

namespace AllamErp.Wpf.Formatting;

/// <summary>
/// شكل واحد لأي كمية في الشاشات: قطعة، متر، رول، شيت.
/// <para>
/// قاعدة العرض: أي رقم بيشوفه المستخدم بيمر على واحد من التلاتة —
/// <see cref="MoneyFormat"/> للفلوس، <see cref="QtyFormat"/> للكميات، و<see cref="ArFormat.Percent"/> للنسب.
/// مفيش <c>ToString</c> مباشر في العرض: الرقم من غير عزل اتجاه بيتقلب جنب نص عربي.
/// </para>
/// الأرقام دي مش فلوس، فالمنزلتين العشريتين الثابتتين بتخلّي «820 قطعة» تقرا «820.00 قطعة»
/// وده غلط — القطعة مش بتتقسم. بنشيل الأصفار الزايدة، ونسيب الكسر لما يكون حقيقي
/// (٢٫٥ متر قماش لازم يفضل ٢٫٥)، وبنحط فاصل آلاف زي باقي الأرقام.
/// </summary>
public static class QtyFormat
{
    public const string Pattern = "#,##0.###";

    /// <summary>كمية كنص جاهز للعرض — «820» و«2.5» و«12,240».</summary>
    public static string Value(decimal value) =>
        ArFormat.Isolate(Math.Round(value, 3, MidpointRounding.AwayFromZero)
            .ToString(Pattern, CultureInfo.InvariantCulture));


    /// <summary>
    /// كمية **من غير** حروف عزل — لأي مسار بيطلع ملف (CSV/PDF/إكسل/ورد/بنك).
    /// القاعدة: العزل للشاشة بس.
    /// </summary>
    public static string Plain(decimal value) =>
        Math.Round(value, 3, MidpointRounding.AwayFromZero).ToString(Pattern, CultureInfo.InvariantCulture);

    /// <summary>كمية مع الوحدة — «820 قطعة».</summary>
    public static string WithUnit(decimal value, string unit) =>
        Value(value) + " " + unit;
}
