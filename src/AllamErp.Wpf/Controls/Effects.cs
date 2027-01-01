using System;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using AllamErp.Wpf.Theme;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// أساس المؤثرات (لمعة الكروت، شيمر الزر، الهيكل الرمادي): بيقرا الأرقام من ورقة
/// Theme/Effects.xaml (أو EffectsOff.xaml لو الحركة مقفولة)، وبيحرس ميزانية الحركة.
///
/// الشكل ما بيتغيّرش في وضع «تقليل الحركة»: نفس الفرش ونفس الدرجات، اللي بيتغيّر هو
/// إن المتابعة والشيمر والموجة بيقفوا، والمدد بترجع لمدد v6 (٩٠/١٤٠/٢٢٠).
/// </summary>
public static class Effects
{
    private const string SheetUri = "pack://application:,,,/AllamErp;component/Theme/{0}.xaml";

    private static ResourceDictionary? _sheet;
    private static bool _sheetReduced;
    private static int _live;

    /// <summary>
    /// وضع «تقليل الحركة»: إعدادات ويندوز (ClientAreaAnimation) أو جهاز بيرندر بالكارت
    /// (Tier 0). في الحالتين الشكل زي ما هو، والمتابعة المتحركة بتقف والمدد بترجع لمدد v6
    /// (٩٠/١٤٠/٢٢٠) من ورقة EffectsOff.xaml.
    /// </summary>
    public static bool ReducedMotion =>
        // قرار الشل هو مصدر الحقيقة لتقليل الحركة: التجاوز (ReducedMotionOverride) بيقفل
        // المؤثرات كمان، مش الانتقال بس. وبنحتفظ بـ!AnimationsEnabled لأن مسار الـfallback
        // (AnimationOverride=false) بيقفل حركة الشل هنا ويسيب المؤثرات على مدد v6.
        AllamErp.Wpf.Navigation.ShellMotionSpec.ReducedMotionOverride is true ||
        !ThemeService.AnimationsEnabled ||
        (SlowDeviceOverride ?? (RenderCapability.Tier >> 16) == 0);

    /// <summary>
    /// تجاوز فحص «الجهاز البطيء» (null = حسب Tier زي ما هو). بيستخدمه الفحص وأداة لقطات الدليل
    /// لأن رانر الـCI بيرندر بالكارت، وإحنا عايزين نشوف الحركة زي ما بتظهر على جهاز المستخدم.
    /// </summary>
    public static bool? SlowDeviceOverride { get; set; }

    public static bool Enabled => !ReducedMotion;

    /// <summary>عدد العناصر المتحركة دلوقتي — ممنوع يعدّي FxMaxAnimated (٤٠).</summary>
    public static int LiveAnimated => Volatile.Read(ref _live);

    /// <summary>الورقة النشطة حسب حالة الحركة. أول قراءة بتحمّل الورقة من الأسمبلي.</summary>
    private static ResourceDictionary Sheet()
    {
        var reduced = ReducedMotion;
        if (_sheet is not null && _sheetReduced == reduced) return _sheet;

        var name = reduced ? "EffectsOff" : "Effects";
        _sheet = new ResourceDictionary
        {
            Source = new Uri(string.Format(SheetUri, name), UriKind.Absolute)
        };
        _sheetReduced = reduced;
        return _sheet;
    }

    /// <summary>رقم من الورقة. لو الورقة مش موجودة (أداة/اختبار من غير موارد) بيرجع الاحتياطي.</summary>
    public static double Number(string key, double fallback)
    {
        try
        {
            return Sheet()[key] is double value ? value : fallback;
        }
        catch (Exception)
        {
            return fallback;
        }
    }

    /// <summary>مدة من الورقة.</summary>
    public static Duration Time(string key, double fallbackMilliseconds)
    {
        var fallback = new Duration(TimeSpan.FromMilliseconds(fallbackMilliseconds));
        try
        {
            return Sheet()[key] is Duration value ? value : fallback;
        }
        catch (Exception)
        {
            return fallback;
        }
    }

    /// <summary>فرشاة من الورقة.</summary>
    public static Brush? Brush(string key)
    {
        try
        {
            return Sheet()[key] as Brush;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>حجز مكان في ميزانية الحركة. false = الميزانية اتملّت، فالمؤثر بيتساب من غير حركة.</summary>
    public static bool TryEnter()
    {
        var max = (int)Number("FxMaxAnimated", 40);
        if (max <= 0) max = 40;

        while (true)
        {
            var current = Volatile.Read(ref _live);
            if (current >= max) return false;
            if (Interlocked.CompareExchange(ref _live, current + 1, current) == current) return true;
        }
    }

    /// <summary>تسريب مكان في الميزانية.</summary>
    public static void Leave()
    {
        if (Volatile.Read(ref _live) <= 0) return;
        Interlocked.Decrement(ref _live);
    }

    /// <summary>تصفير الميزانية والورقة — للاختبارات ولأداة اللقطات.</summary>
    internal static void ResetForTests()
    {
        Interlocked.Exchange(ref _live, 0);
        _sheet = null;
    }
}
