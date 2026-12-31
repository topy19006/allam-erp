namespace AllamErp.Wpf.Theme;

/// <summary>
/// سقف الحركة المتزامنة: ٤٠ عنصر متحرك في اللحظة.
///
/// «الجهاز بطيء» بيتحسب في <see cref="PerformanceGuard"/> (القاعدة المعتمدة: أنوية ≤ ٢
/// أو وسيط الإطار أكبر من ٢٤ms). هنا الجزء التاني من نفس الحارس: عدد العناصر.
/// لو السقف اتعدّى، الحركة الجديدة ماتبدأش وبترجع لمدد v6 (90/140/220) بنفس الشكل —
/// الشاشة ماتقفش وماتتهزّش، وعدّاد <see cref="Rejected"/> بيقول كام حركة اترفضت.
/// </summary>
public static class MotionBudget
{
    /// <summary>أقصى عدد عناصر متحركة في اللحظة.</summary>
    public const int MaxAnimatedElements = 40;

    static int _rejected;

    /// <summary>عدد العناصر المتحركة دلوقتي (مش الحركات).</summary>
    public static int AnimatedElements => SpringMotion.ActiveElements;

    /// <summary>السقف اتعدّى؟</summary>
    public static bool IsSaturated => AnimatedElements >= MaxAnimatedElements;

    /// <summary>كام حركة اترفضت بسبب السقف.</summary>
    public static int Rejected => _rejected;

    internal static void NoteRejected() => _rejected++;

    /// <summary>تصفير للفحص.</summary>
    internal static void Reset() => _rejected = 0;
}
