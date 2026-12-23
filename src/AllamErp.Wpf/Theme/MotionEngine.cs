using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AllamErp.Wpf.Theme;

/// <summary>
/// طبقة الحركة المشتركة: انتقال الشاشات، ظهور متدرّج للعناصر، ودخول النوافذ.
/// كل حاجة بتحترم إعداد الحركة في ويندوز (ClientAreaAnimation) وبتقف لو المستخدم قافلها.
/// </summary>
public static class MotionEngine
{
    public static bool Enabled => ThemeService.AnimationsEnabled;

    static readonly Duration ScreenDuration = new(TimeSpan.FromMilliseconds(230));
    static readonly Duration ItemDuration = new(TimeSpan.FromMilliseconds(200));

    /// <summary>الشاشة بتدخل بانزلاق + تلاشي ٢٣٠ مللي، وبعدها العناصر بتظهر بالتدريج.</summary>
    public static void ScreenIn(ContentControl host)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        if (host.RenderTransform is not TranslateTransform slide)
        {
            slide = new TranslateTransform();
            host.RenderTransform = slide;
        }
        if (!Enabled)
        {
            host.Opacity = 1;
            slide.X = 0;
            return;
        }
        host.Opacity = 0;
        slide.X = 18;
        host.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, ScreenDuration) { EasingFunction = ease });
        slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(18, 0, ScreenDuration) { EasingFunction = ease });
        StaggerIn(host, TimeSpan.FromMilliseconds(60));
    }

    /// <summary>
    /// ظهور متدرّج لأول ١٠ عناصر في أول حاوية، بفارق ٢٥ مللي بين العنصر واللي بعده.
    /// </summary>
    public static void StaggerIn(DependencyObject root, TimeSpan delay)
    {
        if (!Enabled) return;
        var panel = FindContainer(root);
        if (panel is null) return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var index = 0;
        foreach (var child in panel.Children.OfType<FrameworkElement>())
        {
            if (index >= 10) break;
            child.Opacity = 0;
            var start = delay + TimeSpan.FromMilliseconds(25 * index);
            var anim = new DoubleAnimation(0, 1, ItemDuration) { BeginTime = start, EasingFunction = ease };
            child.BeginAnimation(UIElement.OpacityProperty, anim);
            index++;
        }
    }

    /// <summary>دخول أي نافذة: تلاشي + تكبير من ٠.٩٦ لـ١ في ٢٢٠ مللي.</summary>
    public static void WindowIn(Window window)
    {
        if (!Enabled) { window.Opacity = 1; return; }
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = new Duration(TimeSpan.FromMilliseconds(220));
        window.Opacity = 0;
        window.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        if (window.Content is FrameworkElement content && content.RenderTransform is not ScaleTransform)
        {
            var scale = new ScaleTransform(0.96, 0.96);
            content.RenderTransformOrigin = new Point(0.5, 0.5);
            content.RenderTransform = scale;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.96, 1, duration) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.96, 1, duration) { EasingFunction = ease });
        }
    }

    static Panel? FindContainer(DependencyObject root)
    {
        if (root is Panel p && p.Children.Count > 1) return p;
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            var found = FindContainer(child);
            if (found is not null) return found;
        }
        return null;
    }
}
