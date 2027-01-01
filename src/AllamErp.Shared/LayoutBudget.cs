namespace AllamErp.Shared;

/// <summary>
/// حسابات المساحات في الشل — رياضة نقية عشان تتختبر من غير ما WPF يشتغل.
///
/// شريط التنبيهات كان بيحجز مساحة بنسبة من **ارتفاع النافذة** (٢٥٪)، واللي بيبان للمستخدم
/// هو نسبته من **مساحة المحتوى** (النافذة ناقص الهيدر والسايدبار والفوتر). ٢٥٪ من النافذة
/// أكبر من ٢٥٪ من المحتوى، والفرق بيكبر كل ما الهيدر والفوتر ياخدوا نسبة أكبر — فالنسبة
/// اللي بتتكتب مش هي اللي بتترسم. الحساب هنا بيقيس من مساحة المحتوى عشان الرقم يبقى هو اللي بيبان.
/// </summary>
public static class LayoutBudget
{
    /// <summary>أقل مساحة بتتحجز للتنبيهات مهما كان المحتوى صغير.</summary>
    public const double MinNotificationReserve = 160d;

    /// <summary>نسبة مساحة المحتوى اللي ممكن التنبيهات تاخدها.</summary>
    public const double NotificationShare = 0.20d;

    /// <summary>
    /// سقف مطلق: الشريط مايكبرش مع الشاشة. وظيفته ينبّه مش يعرض، و٢٥٪ من محتوى ١٤٠٠px
    /// (٢٨٠px) أكبر من ٢٥٪ القديمة على شاشة صغيرة — يعني نسبة لوحدها مش كفاية.
    /// </summary>
    public const double MaxNotificationReserve = 220d;

    /// <summary>
    /// المساحة اللي بتتحجز تحت المحتوى للتنبيهات: ارتفاع الستاك الحقيقي، بس مش أكتر من
    /// نسبة من **مساحة المحتوى**، وبحد أدنى ثابت.
    /// </summary>
    /// <param name="stackHeight">ارتفاع ستاك التنبيهات الحقيقي (0 = مفيش تنبيهات).</param>
    /// <param name="contentHeight">ارتفاع مساحة المحتوى نفسها، مش النافذة.</param>
    public static double NotificationReserve(double stackHeight, double contentHeight,
        double share = NotificationShare, double minPixels = MinNotificationReserve)
    {
        if (stackHeight <= 0d || contentHeight <= 0d) return 0d;

        var cap = Math.Min(MaxNotificationReserve, Math.Max(minPixels, contentHeight * share));
        return Math.Min(stackHeight, cap);
    }
}
