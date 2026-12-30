using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AllamErp.Wpf.Theme;

/// <summary>
/// حركة ضمنية على مستوى التطبيق: كل زر وصف وعنصر قائمة بياخد تحويم/ضغط خفيف
/// من غير ما أي شاشة تتعدّل، ومن غير ما نلمس ستايلات Controls.xaml.
///
/// ليه class handlers مش ستايل ضمني: WPF بيسمح بستايل ضمني واحد لكل نوع في نفس النطاق،
/// فستايل ضمني جديد لـButton كان هيطير ستايل Controls.xaml كله (الألوان والحواف والحالات).
/// الفكرة نفسها اللي مستخدمة أصلاً لدخول النوافذ في App.OnStartup.
///
/// كل الأرقام من مفاتيح الحركة (Motion.xaml / MotionOff.xaml): المدة والنعومة والمقياس.
/// القيم اللي في الكود احتياطية بس لو المفتاح مش موجود، مش أرقام تصميم.
///
/// آمن بالتصميم: أي عنصر عنده RenderTransform من القالب بتاعه (TransformGroup أو ترانسفورم
/// متجمّد) بيتساب في حاله، ومفيش أي تحريك لو الحركة مقفولة من إعدادات النظام.
/// </summary>
public static class ImplicitMotion
{
    private static readonly ConditionalWeakTable<FrameworkElement, ScaleTransform> Owned = new();
    private static bool _installed;

    /// <summary>بيتنده مرة واحدة من App.OnStartup قبل ما أي نافذة تفتح.</summary>
    public static void Install()
    {
        if (_installed) return;
        _installed = true;

        Hook<ButtonBase>();     // Button / ToggleButton / RadioButton / CheckBox
        Hook<ListBoxItem>();
        Hook<ComboBoxItem>();
        Hook<DataGridRow>();
        Hook<TreeViewItem>();
        Hook<TabItem>();
    }

    private static void Hook<T>() where T : FrameworkElement
    {
        EventManager.RegisterClassHandler(typeof(T), Mouse.MouseEnterEvent,
            new MouseEventHandler((sender, _) => Move(sender as FrameworkElement, Hover())));

        EventManager.RegisterClassHandler(typeof(T), Mouse.MouseLeaveEvent,
            new MouseEventHandler((sender, _) => Move(sender as FrameworkElement, 1d)));

        EventManager.RegisterClassHandler(typeof(T), UIElement.PreviewMouseLeftButtonDownEvent,
            new MouseButtonEventHandler((sender, _) => Move(sender as FrameworkElement, Press())));

        EventManager.RegisterClassHandler(typeof(T), UIElement.PreviewMouseLeftButtonUpEvent,
            new MouseButtonEventHandler((sender, _) =>
            {
                var element = sender as FrameworkElement;
                Move(element, element?.IsMouseOver == true ? Hover() : 1d);
            }));
    }

    private static void Move(FrameworkElement? element, double to)
    {
        if (!MotionEngine.Enabled || element is null) return;

        var scale = OwnedScale(element);
        if (scale is null) return;

        var duration = Dur(Math.Abs(to - 1d) < 0.0001 ? "DurBase" : "DurFast");
        var ease = Ease();

        scale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(to, duration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(to, duration) { EasingFunction = ease });
    }

    /// <summary>الـScaleTransform بتاعنا للعنصر ده، أو null لو مش مسموح نلمسه.</summary>
    private static ScaleTransform? OwnedScale(FrameworkElement element)
    {
        if (!element.IsVisible || !element.IsEnabled) return null;
        if (Owned.TryGetValue(element, out var known)) return known;

        // القالب بيلعب في الترانسفورم بنفسه (TransformGroup) أو الترانسفورم متجمّد: منلمسهوش.
        if (element.RenderTransform is { } existing &&
            (existing is not ScaleTransform || existing.IsFrozen))
        {
            return null;
        }

        var scale = element.RenderTransform as ScaleTransform;
        if (scale is null)
        {
            scale = new ScaleTransform(1, 1);
            element.RenderTransform = scale;
            element.RenderTransformOrigin = new Point(0.5, 0.5);
        }

        Owned.Add(element, scale);
        return scale;
    }

    private static double Hover() => Token("MotionHoverScale", 1.008);

    private static double Press() => Token("MotionPressScale", 0.985);

    private static double Token(string key, double fallback)
        => Application.Current?.TryFindResource(key) is double value ? value : fallback;

    private static Duration Dur(string key)
        => Application.Current?.TryFindResource(key) is Duration value
            ? value
            : new Duration(TimeSpan.FromMilliseconds(140));

    private static IEasingFunction Ease()
        => Application.Current?.TryFindResource("EaseOut") as IEasingFunction
           ?? new CubicEase { EasingMode = EasingMode.EaseOut };
}
