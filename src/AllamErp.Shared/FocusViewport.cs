namespace AllamErp.Shared;

/// <summary>مكان الحقل بالنسبة للجزء الظاهر من الشاشة.</summary>
public enum FocusReach
{
    /// <summary>لسه مفيش قياس (الشاشة بتتبني) — مش دليل إن الحقل مخفي.</summary>
    Unknown,

    /// <summary>الحقل كله جوه الجزء الظاهر — التركيز عليه مش هيسحب الشاشة.</summary>
    Visible,

    /// <summary>الحقل كله فوق الجزء الظاهر (المستخدم سكرول نازل).</summary>
    Above,

    /// <summary>الحقل كله تحت الجزء الظاهر (تحت الطية).</summary>
    Below,

    /// <summary>الحقل على الحافة: جزء منه ظاهر وجزء لأ.</summary>
    Partial
}

/// <summary>
/// رياضة نقية: هل الحقل ظاهر على الشاشة ولا لأ.
///
/// ليه ده مهم: <c>Keyboard.Focus</c> على حقل مش ظاهر بيخلي WPF ينادي <c>BringIntoView</c>،
/// فالشاشة بتفتح معمولة سكرول على آخرها. الرئيسية كانت بتفتح على كارت «هدف الشهر» اللي في
/// آخر الصفحة، والمستخدم مش شايف «أهلاً مدير» ولا أول الكروت.
///
/// الحساب هنا مابيعرفش حاجة عن WPF: بياخد مكان الحقل وارتفاعه وارتفاع الجزء الظاهر،
/// وبيرجّع تصنيف واحد — عشان يتختبر من غير ما البرنامج يشتغل.
/// </summary>
public static class FocusViewport
{
    /// <summary>سماحية بكسر البكسل: القياسات بتيجي من التخطيط مش أرقام صحيحة.</summary>
    public const double Tolerance = 0.5d;

    /// <param name="top">أعلى الحقل بالنسبة للحاوية اللي بتسكرول (بعد السكرول الحالي).</param>
    /// <param name="height">ارتفاع الحقل.</param>
    /// <param name="viewportHeight">ارتفاع الجزء الظاهر من الحاوية.</param>
    public static FocusReach Reach(double top, double height, double viewportHeight)
    {
        // مفيش قياس: الحقل لسه ماترسمش أو الحاوية مالهاش ارتفاع. مش حكم على ظهوره.
        if (height <= 0 || viewportHeight <= 0) return FocusReach.Unknown;

        var bottom = top + height;

        if (bottom <= Tolerance) return FocusReach.Above;
        if (top >= viewportHeight - Tolerance) return FocusReach.Below;
        if (top < -Tolerance || bottom > viewportHeight + Tolerance) return FocusReach.Partial;

        return FocusReach.Visible;
    }
}
