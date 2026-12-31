using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AllamErp.Wpf.Theme;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// عدّاد رقم على <see cref="TextBlock"/> — واجهة رقيقة فوق <see cref="AnimatedNumber"/>:
/// نفس التنسيق (أرقام لاتينية، فواصل آلاف، خانتين عشريتين)، نفس التوكنز
/// (<see cref="MotionTokens"/>، سبرينج A ≈260ms)، ونفس قاعدة أول ظهور:
/// <c>AnimateOnLoad</c> الافتراضي <c>true</c> = لف من صفر زي السلوك القديم،
/// و<c>false</c> = القيمة النهائية على طول.
/// </summary>
/// <remarks>
/// لسه موجود عشان الشاشات اللي على الـattached property القديم (زي DashboardView) تاخد
/// نفس السلوك من غير ما تتلمس. أي شاشة بتتحوّل جديد بتستخدم <see cref="AnimatedNumber"/> مباشرة.
/// </remarks>
public static class Counter
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.RegisterAttached(
        "Value", typeof(double), typeof(Counter), new PropertyMetadata(0d, OnValueChanged));

    /// <summary>
    /// أول قيمة تلف من صفر زي سلوك العدّاد القديم بالظبط — الافتراضي true.
    /// اللي عايز القيمة النهائية على طول يكتب <c>controls:Counter.AnimateOnLoad="False"</c>.
    /// </summary>
    public static readonly DependencyProperty AnimateOnLoadProperty = DependencyProperty.RegisterAttached(
        "AnimateOnLoad", typeof(bool), typeof(Counter), new PropertyMetadata(true));

    private static readonly DependencyProperty AnimatedProperty = DependencyProperty.RegisterAttached(
        "Animated", typeof(bool), typeof(Counter), new PropertyMetadata(false));

    private static readonly DependencyProperty TimerProperty = DependencyProperty.RegisterAttached(
        "Timer", typeof(DispatcherTimer), typeof(Counter), new PropertyMetadata(null));

    private static readonly DependencyProperty CurrentProperty = DependencyProperty.RegisterAttached(
        "Current", typeof(double), typeof(Counter), new PropertyMetadata(0d));

    public static void SetValue(DependencyObject element, double value) => element.SetValue(ValueProperty, value);

    public static double GetValue(DependencyObject element) => (double)element.GetValue(ValueProperty);

    public static void SetAnimateOnLoad(DependencyObject element, bool value) =>
        element.SetValue(AnimateOnLoadProperty, value);

    public static bool GetAnimateOnLoad(DependencyObject element) => (bool)element.GetValue(AnimateOnLoadProperty);

    /// <summary>فيه حركة شغّالة على العنصر دلوقتي (للاختبارات).</summary>
    internal static bool IsAnimatingForTests(DependencyObject element) =>
        element.GetValue(TimerProperty) is DispatcherTimer;

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock text) return;

        var target = (double)e.NewValue;
        var current = (double)text.GetValue(CurrentProperty);
        var alreadyAnimated = (bool)text.GetValue(AnimatedProperty);
        var animateOnLoad = (bool)text.GetValue(AnimateOnLoadProperty);

        // أول قيمة: الافتراضي إنها تظهر على طول — مفيش لف من صفر على أول رسم.
        var firstValue = !alreadyAnimated;
        var from = firstValue ? (animateOnLoad ? 0d : target) : current;

        Stop(text);
        text.SetValue(AnimatedProperty, true);
        text.SetValue(CurrentProperty, target);

        var animate = !firstValue || animateOnLoad;
        if (!animate || Math.Abs(target - from) < 0.0001 || !CanAnimate())
        {
            text.Text = Format(target);
            return;
        }

        Animate(text, from, target);
    }

    private static bool CanAnimate() =>
        ThemeService.AnimationsEnabled && !ReducedMotion.IsEnabled && !MotionBudget.IsSaturated;

    private static void Animate(TextBlock text, double from, double to)
    {
        // نفس مدة سبرينج A — وفي مسار تقليل الحركة/الجهاز البطيء التوكنز بترجع لمدد v6.
        var duration = ReducedMotion.IsEnabled || PerformanceGuard.SlowDevice
            ? MotionTokens.LegacySlowMs
            : MotionTokens.SettleMs(SpringProfile.Surface);

        const int steps = 24;
        var stepMs = Math.Max(8d, duration / (double)steps);
        var tick = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(stepMs) };
        timer.Tick += (_, _) =>
        {
            tick++;
            var progress = Math.Min(1d, tick / (double)steps);
            var eased = 1 - Math.Pow(1 - progress, 3);
            var value = from + ((to - from) * eased);
            text.Text = Format(value);
            text.SetValue(CurrentProperty, value);
            if (progress < 1d) return;

            text.Text = Format(to);
            text.SetValue(CurrentProperty, to);
            Stop(text);
        };
        text.SetValue(TimerProperty, timer);
        timer.Start();
    }

    private static void Stop(TextBlock text)
    {
        if (text.GetValue(TimerProperty) is DispatcherTimer running)
        {
            running.Stop();
            text.SetValue(TimerProperty, null);
        }
    }

    /// <summary>نفس تنسيق <see cref="AnimatedNumber"/> بالحرف — مصدر واحد للحقيقة.</summary>
    private static string Format(double value) =>
        AnimatedNumber.FormatValue((decimal)value, Decimals(value), parentheses: false);

    private static string Decimals(double value) =>
        Math.Abs(value - Math.Round(value)) < 0.0000001 ? "N0" : "N2";
}
