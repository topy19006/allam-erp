using System.Windows;

namespace AllamErp.Wpf.Theme;

/// <summary>
/// «تقليل الحركة»: المستخدم قافل الحركة من إعدادات ويندوز (SystemParameters.ClientAreaAnimation)
/// أو الفحص قفلها. لما تكون مفعّلة، محرك السبرينج بيقف خالص وبترجع مدد v6 من ورقة الحركة —
/// نفس الشكل بالظبط، المدة بس هي اللي تتغيّر.
///
/// مثال: جهاز مستخدم فيه «تقليل الحركة» → 90/140/220 بدل 260ms سبرينج.
/// </summary>
public static class ReducedMotion
{
    static bool? _forced;

    /// <summary>مفعّل دلوقتي؟ (أو متجبّر من الفحص).</summary>
    public static bool IsEnabled => _forced ?? !SystemParameters.ClientAreaAnimation;

    /// <summary>تجاوز للفحص: null = إعدادات ويندوز زي ما هي.</summary>
    internal static void Force(bool? value) => _forced = value;
}
