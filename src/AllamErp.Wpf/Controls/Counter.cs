using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// عدّاد رقم: الرقم بيطلع من صفر للقيمة في ٤٠٠ms أول مرة بس،
/// وبعد كده بيتحدّث فورًا من غير ما يعد تاني مع كل تحديث.
/// </summary>
public static class Counter
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.RegisterAttached(
        "Value", typeof(double), typeof(Counter), new PropertyMetadata(0d, OnValueChanged));

    private static readonly DependencyProperty AnimatedProperty = DependencyProperty.RegisterAttached(
        "Animated", typeof(bool), typeof(Counter), new PropertyMetadata(false));

    public static void SetValue(DependencyObject element, double value) => element.SetValue(ValueProperty, value);

    public static double GetValue(DependencyObject element) => (double)element.GetValue(ValueProperty);

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock text) return;

        var target = (double)e.NewValue;
        if (target == 0d)
        {
            text.Text = "0";
            return;
        }

        var alreadyAnimated = (bool)text.GetValue(AnimatedProperty);
        if (alreadyAnimated || !AllamErp.Wpf.Theme.ThemeService.AnimationsEnabled || !text.IsLoaded)
        {
            text.Text = Format(target);
            return;
        }

        text.SetValue(AnimatedProperty, true);

        const int steps = 24;
        var tick = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400d / steps) };
        timer.Tick += (_, _) =>
        {
            tick++;
            var progress = Math.Min(1d, tick / (double)steps);
            var eased = 1 - Math.Pow(1 - progress, 3);
            text.Text = Format(target * eased);
            if (progress < 1d) return;

            text.Text = Format(target);
            timer.Stop();
        };
        timer.Start();
    }

    private static string Format(double value) =>
        value == Math.Floor(value)
            ? value.ToString("N0", CultureInfo.InvariantCulture)
            : value.ToString("N2", CultureInfo.InvariantCulture);
}
