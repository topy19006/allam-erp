using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using AllamErp.Wpf.Theme;

namespace AllamErp.Wpf.Navigation;

/// <summary>
/// أرقام حركة الشل v7 «ملموس»: سبرينج A لكل الأسطح والانتقالات، والـfallback مدد v6.
/// القيم مطابقة لـTheme/ShellMotion.xaml، وShellMotionSpecTests بيمنع أي انحراف بينهم.
///
/// سبرينج A (stiffness 520 / damping 38 / mass 1): بيوصل عند ٢٦٠ms من غير تجاوز —
/// المنحنى الأصلي بيعدّي ١ بحوالي ٠٫٩٪، فبيتقص عند الهدف (clamp) عشان مفيش تجاوز خالص.
/// سبرينج B: نفس الـstiffness بتخميد أقل، فبيوصل تجاوز ٤٪ بالظبط — للأزرار بس.
/// </summary>
public static class ShellMotionSpec
{
    // ===== أرقام المواصفة (ms / px) — مصدرها الوحيد MotionTokens =====
    // مفيش رقم مكتوب بإيده هنا: تعديل الإحساس بيبقى في Theme/SpringTokens.cs مرة واحدة.
    public const int ScreenExitMs = MotionTokens.ScreenExitMs;
    public const int ScreenEnterMs = MotionTokens.ScreenMs;
    public const double ScreenOffsetPx = MotionTokens.ScreenOffsetPx;

    public const int FallbackFastMs = MotionTokens.LegacyFastMs;
    public const int FallbackBaseMs = MotionTokens.LegacyBaseMs;
    public const int FallbackSlowMs = MotionTokens.LegacySlowMs;

    /// <summary>حد المواصفة: أقصى عدد عناصر متحركة في اللحظة (سقف أداء، مش رقم إحساس).</summary>
    public const int MaxAnimatedElements = 40;

    public const double SpringAStiffness = MotionTokens.SurfaceStiffness;
    public const double SpringADamping = MotionTokens.SurfaceDamping;
    public const double SpringBStiffness = MotionTokens.SurfaceStiffness;
    /// <summary>تخميد سبرينج B: مشتق من MotionTokens.ButtonOvershoot (٤٪) على نفس الـstiffness.</summary>
    public const double SpringBDamping = 32.63;
    public const double SpringMass = 1;

    /// <summary>هامش أمان على مؤقت إغلاق الانتقال بعد مدة الدخول (ms) — شبكة أمان للرانر البطيء.</summary>
    public const int GuardMarginMs = 20;

    private static int? _deviceTierOverride;

    /// <summary>تجاوز تصنيف الجهاز للاختبارات والفحص (null = تصنيف ويندوز الحقيقي).</summary>
    public static int? DeviceTierOverride
    {
        get => _deviceTierOverride;
        set => _deviceTierOverride = value;
    }

    /// <summary>0/1 = رندر برمجي (جهاز بطيء)، 2 = تسريع كامل.</summary>
    public static int DeviceTier => _deviceTierOverride ?? (RenderCapability.Tier >> 16);

    public static bool SlowDeviceFor(int tier) => tier < 2;

    public static bool SlowDevice => SlowDeviceFor(DeviceTier);

    /// <summary>
    /// الحركة الكاملة (سبرينج) بتشتغل لو الحركة مفعّلة والجهاز سريع.
    /// AnimationOverride=true بيفرضها (فحص الحركة)، و=false بيفرض الـfallback.
    /// </summary>
    /// <summary>
    /// «تقليل الحركة» من ويندوز (مش تجاوز الفحص): الانتقال بيتقفل خالص — مفيش تلاشي،
    /// مفيش إزاحة، ومفيش لقطة شبح. المستخدم اللي بيتعب من الحركة مش المفروض يشوف انتقال
    /// أبطأ؛ المفروض مايشوفش انتقال.
    /// </summary>
    public static bool? ReducedMotionOverride { get; set; }

    /// <summary>قرار خالص (بيتست) — التجاوزات بتغلب إعدادات النظام.</summary>
    public static bool TransitionsDisabled(bool? reducedMotionOverride, bool? animationOverride, bool animationsEnabled) =>
        reducedMotionOverride ?? (animationOverride is null && !animationsEnabled);

    public static bool ReducedMotion =>
        TransitionsDisabled(ReducedMotionOverride, ThemeService.AnimationOverride, ThemeService.AnimationsEnabled);

    public static bool SpringEnabled => ThemeService.AnimationOverride switch
    {
        true => true,
        false => false,
        _ => ThemeService.AnimationsEnabled && !SlowDevice
    };

    public static int ExitMsFor(bool spring) => spring ? ScreenExitMs : FallbackBaseMs;

    public static int EnterMsFor(bool spring) => spring ? ScreenEnterMs : FallbackSlowMs;

    public static int ExitMs => ExitMsFor(SpringEnabled);

    public static int EnterMs => EnterMsFor(SpringEnabled);

    /// <summary>
    /// قيمة السبرينج عند لحظة معيّنة (٠→١). حل تحليلي لمعادلة x'' = -k(x-1) - c x'
    /// بسرعة ابتدائية صفر، فمفيش أي تكامل رقمي ومفيش اعتماد على توقيت الـdispatcher.
    /// </summary>
    public static double SpringValue(double seconds, double stiffness = SpringAStiffness,
        double damping = SpringADamping, bool clamp = true)
    {
        if (seconds <= 0) return 0;

        var w0 = Math.Sqrt(stiffness / SpringMass);
        var zeta = damping / (2 * Math.Sqrt(stiffness * SpringMass));

        double value;
        if (zeta < 1)
        {
            var wd = w0 * Math.Sqrt(1 - zeta * zeta);
            var decay = Math.Exp(-zeta * w0 * seconds);
            value = 1 - decay * (Math.Cos(wd * seconds) + (zeta * w0 / wd) * Math.Sin(wd * seconds));
        }
        else
        {
            value = 1 - Math.Exp(-w0 * seconds) * (1 + w0 * seconds);
        }

        if (!clamp) return value;
        return Math.Max(0, Math.Min(1, value));
    }

    /// <summary>أنيميشن سبرينج من from لـto: عيّنات كل ٨ms على المنحنى التحليلي.</summary>
    public static DoubleAnimationUsingKeyFrames Spring(double from, double to, int milliseconds,
        double stiffness, double damping, bool clamp)
    {
        var animation = new DoubleAnimationUsingKeyFrames
        {
            Duration = new Duration(TimeSpan.FromMilliseconds(milliseconds)),
            FillBehavior = FillBehavior.HoldEnd
        };

        var steps = Math.Max(2, milliseconds / 8);
        for (var i = 0; i <= steps; i++)
        {
            var percent = (double)i / steps;
            var value = SpringValue(percent * milliseconds / 1000.0, stiffness, damping, clamp);
            animation.KeyFrames.Add(new LinearDoubleKeyFrame(from + (to - from) * value, KeyTime.FromPercent(percent)));
        }

        return animation;
    }

    /// <summary>سبرينج A — كل الأسطح والانتقالات، من غير تجاوز.</summary>
    public static DoubleAnimationUsingKeyFrames SpringA(double from, double to, int milliseconds) =>
        Spring(from, to, milliseconds, SpringAStiffness, SpringADamping, clamp: true);

    /// <summary>سبرينج B — الأزرار بس، تجاوز ٤٪.</summary>
    public static DoubleAnimationUsingKeyFrames SpringB(double from, double to, int milliseconds) =>
        Spring(from, to, milliseconds, SpringBStiffness, SpringBDamping, clamp: false);
}
