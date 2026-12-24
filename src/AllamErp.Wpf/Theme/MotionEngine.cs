using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AllamErp.Wpf.Theme;

/// <summary>
/// طبقة الحركة المشتركة — نفس أرقام ورقة المواصفات المعتمدة:
/// انتقال الشاشة ٤٨٠ms (خروج ١٨٠ + دخول ٢٦٠ بتداخل ٦٠)، إزاحة رأسية ١٠px وتلاشي (مفيش انزلاق أفقي في RTL)،
/// تتابع دخول ٤٠ms بحد أقصى ٦ عناصر والعنصر ٣٠٠ms، ودخول النوافذ ٢٠٠ms.
/// كل حاجة بتحترم إعداد الحركة في ويندوز، ولو مقفولة بتستخدم تلاشي ١٢٠ms بس.
/// </summary>
public static class MotionEngine
{
    public static bool Enabled => ThemeService.AnimationsEnabled;

    // أرقام المواصفة (ms)
    public const int ScreenTotal = 480;
    public const int ScreenExit = 180;
    public const int ScreenEnter = 260;
    public const int StaggerStep = 40;
    public const int StaggerMax = 6;
    public const int StaggerItem = 300;
    public const int ReducedFade = 120;
    public const int WindowMs = 200;
    public const int SidebarMs = 240;

    static readonly CubicEase EnterEase = new() { EasingMode = EasingMode.EaseOut };
    static readonly IEasingFunction SpecEase = new CubicEase { EasingMode = EasingMode.EaseOut };

    /// <summary>دخول الشاشة: تلاشي + ١٠px لفوق، وبعدها تتابع للعناصر.</summary>
    public static void ScreenIn(ContentControl host)
    {
        if (host.RenderTransform is not TranslateTransform slide)
        {
            slide = new TranslateTransform();
            host.RenderTransform = slide;
        }

        if (!Enabled)
        {
            host.Opacity = 1;
            slide.Y = 0;
            FadeIn(host, ReducedFade);
            return;
        }

        host.Opacity = 0;
        slide.Y = 10;
        var enter = new Duration(TimeSpan.FromMilliseconds(ScreenEnter));
        host.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, enter) { EasingFunction = EnterEase });
        slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, enter) { EasingFunction = EnterEase });
        StaggerIn(host, TimeSpan.FromMilliseconds(60));
    }

    /// <summary>تتابع دخول العناصر: ٤٠ms بين كل عنصر، بحد أقصى ٦ عناصر، وكل عنصر ٣٠٠ms.</summary>
    public static void StaggerIn(DependencyObject root, TimeSpan delay)
    {
        var panel = FindContainer(root);
        if (panel is null) return;

        var index = 0;
        foreach (var child in panel.Children.OfType<FrameworkElement>())
        {
            if (index >= StaggerMax) break;

            if (!Enabled)
            {
                child.Opacity = 1;
                FadeIn(child, ReducedFade, TimeSpan.FromMilliseconds(StaggerStep * index));
                index++;
                continue;
            }

            child.Opacity = 0;
            var start = delay + TimeSpan.FromMilliseconds(StaggerStep * index);
            var anim = new DoubleAnimation(0, 1, new Duration(TimeSpan.FromMilliseconds(StaggerItem)))
            {
                BeginTime = start,
                EasingFunction = SpecEase
            };
            child.BeginAnimation(UIElement.OpacityProperty, anim);
            index++;
        }
    }

    /// <summary>دخول أي نافذة: تلاشي + تكبير من ٠.٩٨ لـ١ في ٢٠٠ms.</summary>
    public static void WindowIn(Window window)
    {
        if (!Enabled)
        {
            window.Opacity = 1;
            return;
        }

        var duration = new Duration(TimeSpan.FromMilliseconds(WindowMs));
        window.Opacity = 0;
        window.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = EnterEase });

        if (window.Content is FrameworkElement content && content.RenderTransform is not ScaleTransform)
        {
            var scale = new ScaleTransform(0.98, 0.98);
            content.RenderTransformOrigin = new Point(0.5, 0.5);
            content.RenderTransform = scale;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.98, 1, duration) { EasingFunction = EnterEase });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.98, 1, duration) { EasingFunction = EnterEase });
        }
    }

    /// <summary>فرد/طي القائمة الجانبية: ٢٤٠ms على عرض الـBorder، والمحتوى بياخد المساحة الجديدة في نفس اللحظة.</summary>
    public static void AnimateSidebar(FrameworkElement sidebar, double from, double to)
    {
        // ممنوع نكتب Width هنا: الخاصية مربوطة بالـViewModel، والكتابة عليها بتلغي الـbinding.
        if (!Enabled || Math.Abs(from - to) < 0.5)
        {
            sidebar.BeginAnimation(FrameworkElement.WidthProperty, null);
            return;
        }

        var duration = new Duration(TimeSpan.FromMilliseconds(SidebarMs));
        var animation = new DoubleAnimation(from, to, duration)
        {
            EasingFunction = EnterEase,
            FillBehavior = FillBehavior.Stop
        };
        animation.Completed += (_, _) => sidebar.BeginAnimation(FrameworkElement.WidthProperty, null);
        sidebar.BeginAnimation(FrameworkElement.WidthProperty, animation);
    }

    /// <summary>تلاشي بسيط (يستخدم في وضع تقليل الحركة).</summary>
    public static void FadeIn(UIElement element, int milliseconds, TimeSpan? begin = null)
    {
        element.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, new Duration(TimeSpan.FromMilliseconds(milliseconds)))
            {
                BeginTime = begin
            });
    }

    static Panel? FindContainer(DependencyObject root)
    {
        if (root is Panel panel) return panel;

        if (root is ContentControl { Content: DependencyObject content })
        {
            var found = FindContainer(content);
            if (found is not null) return found;
        }

        if (root is ItemsControl items)
        {
            for (var i = 0; i < items.Items.Count; i++)
            {
                if (items.ItemContainerGenerator.ContainerFromIndex(i) is DependencyObject container)
                {
                    var found = FindContainer(container);
                    if (found is not null) return found;
                }
            }
        }

        if (root is not DependencyObject dependency) return null;
        var count = VisualTreeHelper.GetChildrenCount(dependency);
        for (var i = 0; i < count; i++)
        {
            var found = FindContainer(VisualTreeHelper.GetChild(dependency, i));
            if (found is not null) return found;
        }

        return null;
    }
}
