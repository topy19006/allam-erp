using System.Windows;
using System.Windows.Media.Animation;

namespace AllamErp.Wpf.Theme;

/// <summary>
/// منحنى السبرينج كـEasingFunction — عشان أي أنيميشن XAML (كارت، قائمة فرعية، شارة)
/// يمشي على نفس منحنى المحرك بدل CubicEase، من غير ما نكتب ستوري بورد جديد.
///
/// EasingFunctionBase بيحوّل EaseOut لـ1 - EaseInCore(1 - t)، فبنعكسها هنا عشان
/// Ease(t) تطلع هي نفسها استجابة السبرينج (من 0 لـ1 مع تجاوز صغير في الآخر).
/// </summary>
public sealed class SpringEasingFunction : EasingFunctionBase
{
    public static readonly DependencyProperty StiffnessProperty = DependencyProperty.Register(
        nameof(Stiffness), typeof(double), typeof(SpringEasingFunction),
        new PropertyMetadata(MotionTokens.SurfaceStiffness));

    public static readonly DependencyProperty DampingProperty = DependencyProperty.Register(
        nameof(Damping), typeof(double), typeof(SpringEasingFunction),
        new PropertyMetadata(MotionTokens.SurfaceDamping));

    public double Stiffness
    {
        get => (double)GetValue(StiffnessProperty);
        set => SetValue(StiffnessProperty, value);
    }

    public double Damping
    {
        get => (double)GetValue(DampingProperty);
        set => SetValue(DampingProperty, value);
    }

    protected override Freezable CreateInstanceCore() => new SpringEasingFunction();

    protected override double EaseInCore(double normalizedTime)
    {
        var time = 1d - normalizedTime;
        return 1d - SpringCurve.Value(time, Stiffness, Damping);
    }
}

/// <summary>
/// استجابة السبرينج مطبّعة على الزمن: من 0 لـ1، بنفس الصلابة والتخميد بتوع المحرك.
/// بتتستخدم في منحنى الـXAML وفي القياس (الاختبارات بتقارن الاتنين).
/// </summary>
internal static class SpringCurve
{
    const double StepSeconds = 0.004;

    public static double Value(double normalizedTime, double stiffness, double damping)
    {
        if (normalizedTime <= 0) return 0;
        if (normalizedTime >= 1) return 1;

        var end = Raw(1, stiffness, damping);
        if (Math.Abs(end) < 1e-6) return normalizedTime;

        return Raw(normalizedTime, stiffness, damping) / end;
    }

    static double Raw(double normalizedTime, double stiffness, double damping)
    {
        var remaining = (MotionTokens.SurfaceMs / 1000d) * normalizedTime;
        var value = 0d;
        var velocity = 0d;

        while (remaining > 0)
        {
            var step = Math.Min(StepSeconds, remaining);
            remaining -= step;

            var acceleration = (-stiffness * (value - 1d)) - (damping * velocity);
            velocity += acceleration * step;
            value += velocity * step;
        }

        return value;
    }
}
