using System.Windows;
using System.Windows.Media.Animation;

namespace AllamErp.Wpf.Theme;

/// <summary>
/// أرقام الحركة في مكان واحد — ورقة السبرينج المعتمدة (motion sheet):
/// سبرينج A: stiffness 520 / damping 38 ≈ ٢٦٠ms من غير تجاوز — لكل الأسطح والانتقالات.
/// سبرينج B: نفس السرعة بتجاوز ٤٪ — للأزرار بس.
/// انتقال الشاشة: القديمة صورة بتختفي ٩٠ms، الجديدة ٢٦٠ms بإزاحة ١٢px.
/// ومدد v6 (90/140/220) هي طريق الرجوع لما الحركة الجديدة ماتقدرش تشتغل.
/// مفيش رقم حركة مكتوب في XAML أو في شاشة: كله بيقرأ من هنا.
/// </summary>
public static class MotionTokens
{
    // ===== سبرينج A — الأساسي =====
    public const double SurfaceStiffness = 520;
    public const double SurfaceDamping = 38;

    /// <summary>
    /// مدة الانتقال المعتمدة في الورقة (٢٦٠ms). القياس الفعلي لسبرينج 520/38 بيوصل
    /// لآخر ٠٫٨٪ من المسافة في ٢١٦ms — أسرع من الرقم المعتمد بشوية، وده اللي بيبان للمستخدم.
    /// القياس متاح من MotionTokens.SettleMs(profile).
    /// </summary>
    public const int SurfaceMs = 260;

    // ===== سبرينج B — الأزرار: نفس السرعة بتجاوز ٤٪ =====
    public const double ButtonOvershoot = 0.04;
    public const double ButtonStiffness = SurfaceStiffness;

    /// <summary>التخميد اللي بيطلع تجاوز ٤٪ بالظبط لنفس الصلابة (≈32.65).</summary>
    public static double ButtonDamping => DampingFor(SurfaceStiffness, ButtonOvershoot);

    // ===== انتقال الشاشة =====
    public const int ScreenMs = 260;
    public const int ScreenExitMs = 90;
    public const double ScreenOffsetPx = 12;
    public const double ScreenExitOffsetPx = 8;
    public const double ScreenScaleFrom = 0.99;

    // ===== تلاشي اللقطة: بيخلص في ٩٠ms (سبرينج حرج ω=100: k=10000 وc=200) =====
    public const double FadeStiffness = 10000;
    public const double FadeDamping = 200;
    public const int FadeMs = 90;

    // ===== الحركة القصيرة: hover / press / تنقّل جوّه الشريط =====
    // دي مش مدد الانتقال: المستخدم مش سايب شاشة، هو بيلف على عنصر.
    // ٩٠ms على hover بيبقى رعشة، ١٥٠ms هو اللمسة الخفيفة الصح.
    public const int HoverMs = 150;
    public const int NavBaseMs = 180;
    public const int NavMoveMs = 200;
    public const int NavPanelMs = 250;

    // ===== مدد v6 — طريق الرجوع (تقليل حركة / جهاز بطيء / سقف ٤٠ عنصر) =====
    public const int LegacyFastMs = 90;
    public const int LegacyBaseMs = 140;
    public const int LegacySlowMs = 220;
    // انتقال الشاشة في v6 بالورقة المعتمدة: خروج ٩٠ + دخول ١٧٠ = ٢٦٠ (من غير تداخل).
    public const int LegacyScreenExitMs = 90;
    public const int LegacyScreenEnterMs = 170;
    public const int LegacyScreenOverlapMs = 0;

    /// <summary>صلابة وتخميد المنحنى المطلوب.</summary>
    public static (double Stiffness, double Damping) For(SpringProfile profile) => profile switch
    {
        SpringProfile.Button => (ButtonStiffness, ButtonDamping),
        SpringProfile.Fade => (FadeStiffness, FadeDamping),
        _ => (SurfaceStiffness, SurfaceDamping)
    };

    /// <summary>
    /// التخميد اللي بيطلع نسبة تجاوز معيّنة: ζ = -ln(o) / √(π² + ln(o)²)، وc = 2ζ√k.
    /// (تجاوز ٤٪ → ζ ≈ 0.716 → c ≈ 32.65 على k = 520.)
    /// </summary>
    public static double DampingFor(double stiffness, double overshoot)
    {
        if (overshoot <= 0 || overshoot >= 1) return 2 * Math.Sqrt(stiffness);
        var log = Math.Log(overshoot);
        var zeta = -log / Math.Sqrt((Math.PI * Math.PI) + (log * log));
        return 2 * zeta * Math.Sqrt(stiffness);
    }

    /// <summary>مدة السبرينج المقاسة (مللي) — للتقارير والاختبارات.</summary>
    public static int SettleMs(SpringProfile profile)
    {
        var (stiffness, damping) = For(profile);
        return SpringSolver.SettleMs(stiffness, damping);
    }

    /// <summary>
    /// مدة الرجوع لـv6 من ورقة الحركة الشغّالة (Motion.xaml / MotionOff.xaml).
    /// لو مفيش ورقة محمّلة (اختبار) بنرجع لأرقام v6 المكتوبة.
    /// </summary>
    public static Duration LegacyDuration(SpringProfile profile) => profile switch
    {
        SpringProfile.Button => Sheet("DurFast", LegacyFastMs),
        SpringProfile.Fade => Sheet("DurFast", LegacyFastMs),
        SpringProfile.Screen => Sheet("DurSlow", LegacySlowMs),
        _ => Sheet("DurBase", LegacyBaseMs)
    };

    /// <summary>خروج الشاشة القديمة في طريق الرجوع (DurNavExit من الورقة).</summary>
    public static Duration LegacyScreenExit => Sheet("DurNavExit", LegacyScreenExitMs);

    /// <summary>دخول الشاشة الجديدة في طريق الرجوع (DurNavEnter من الورقة).</summary>
    public static Duration LegacyScreenEnter => Sheet("DurNavEnter", LegacyScreenEnterMs);

    /// <summary>تداخل الانتقال في طريق الرجوع (DurNavOverlap من الورقة = صفر).</summary>
    public static Duration LegacyScreenOverlap => Sheet("DurNavOverlap", LegacyScreenOverlapMs);

    /// <summary>منحنى v6 (EaseOut) — بيستخدم في طريق الرجوع بس.</summary>
    public static IEasingFunction LegacyEase() => new CubicEase { EasingMode = EasingMode.EaseOut };

    static Duration Sheet(string key, int fallbackMs)
    {
        var found = System.Windows.Application.Current?.TryFindResource(key);
        return found is Duration duration ? duration : new Duration(TimeSpan.FromMilliseconds(fallbackMs));
    }
}
