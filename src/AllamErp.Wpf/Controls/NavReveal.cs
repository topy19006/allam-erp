using System.Windows;
using System.Windows.Media.Animation;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// فتح/قفل محتوى في القائمة الجانبية بحركة ارتفاع حقيقية (مش قفزة).
/// WPF ماعندهاش Height="Auto" بأنيميشن، فبنقيس المحتوى الأول وبعدين نرجّعه Auto
/// عشان «كل شاشات القسم» يفضل يمدد الحاوية بعد كده من غير قص.
/// الحركة على Height + Opacity بس، والمدد من ورقة الحركة (MotionV3.xaml).
/// </summary>
public static class NavReveal
{
    public static readonly DependencyProperty IsOpenProperty = DependencyProperty.RegisterAttached(
        "IsOpen", typeof(bool), typeof(NavReveal), new PropertyMetadata(false, OnIsOpenChanged));

    public static void SetIsOpen(DependencyObject element, bool value) => element.SetValue(IsOpenProperty, value);

    public static bool GetIsOpen(DependencyObject element) => (bool)element.GetValue(IsOpenProperty);

    private static void OnIsOpenChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement host) return;

        var open = (bool)e.NewValue;
        if (!AllamErp.Wpf.Theme.MotionEngine.Enabled)
        {
            host.BeginAnimation(FrameworkElement.HeightProperty, null);
            host.Height = double.NaN;
            host.Opacity = open ? 1 : 0;
            host.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        var move = DurationOf(host, "MotionMove", 200);
        var baseDur = DurationOf(host, "MotionBase", 180);
        var easeOut = host.TryFindResource("MotionEaseOut") as IEasingFunction;

        if (open)
        {
            host.Visibility = Visibility.Visible;
            host.Height = double.NaN;
            host.Measure(new Size(host.ActualWidth > 1 ? host.ActualWidth : double.PositiveInfinity,
                double.PositiveInfinity));
            var target = host.DesiredSize.Height;
            host.Height = 0;
            host.BeginAnimation(FrameworkElement.HeightProperty,
                new DoubleAnimation(0, target, move) { EasingFunction = easeOut, FillBehavior = FillBehavior.Stop });
            host.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(host.Opacity, 1, baseDur) { EasingFunction = easeOut, FillBehavior = FillBehavior.Stop });
            host.Opacity = 1;
            host.Height = double.NaN;
            return;
        }

        var from = host.ActualHeight > 0 ? host.ActualHeight : 0;
        var collapse = new DoubleAnimation(from, 0, baseDur) { FillBehavior = FillBehavior.Stop };
        collapse.Completed += (_, _) =>
        {
            host.BeginAnimation(FrameworkElement.HeightProperty, null);
            host.Height = double.NaN;
            host.Visibility = Visibility.Collapsed;
        };
        host.BeginAnimation(FrameworkElement.HeightProperty, collapse);
        host.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(host.Opacity, 0, baseDur) { FillBehavior = FillBehavior.Stop });
        host.Opacity = 0;
    }

    private static Duration DurationOf(FrameworkElement host, string key, int fallbackMs)
        => host.TryFindResource(key) is Duration duration ? duration : new Duration(TimeSpan.FromMilliseconds(fallbackMs));
}
