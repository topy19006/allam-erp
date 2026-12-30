using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AllamErp.Wpf.Theme;

/// <summary>
/// طبقة الحركة المشتركة — أرقام ورقة المواصفات v2 «عمق من غير دوران»:
/// انتقال الشاشة ٣٢٠ms (خروج ١٤٠ + دخول ٢٤٠ بتداخل ٨٠)، الشاشة القديمة صورة جامدة بتخرج لتحت ٨px،
/// والجديدة بتدخل من فوق ١٢px وتكبر ١٪ — مفيش دوران ولا TranslateZ ولا حركة أفقية (RTL).
/// الأرقام كلها هنا مرة واحدة، ومفيش رقم مكتوب بالنص في XAML أو في View.
/// </summary>
public static class MotionEngine
{
    public static bool Enabled => ThemeService.AnimationsEnabled;

    // ===== أرقام المواصفة (ms / px) =====
    public const int ScreenTotal = 320;
    public const int ScreenExit = 140;
    public const int ScreenEnter = 240;
    public const int NavOverlap = 80;
    public const int ScreenOffset = 12;
    public const int ScreenExitOffset = 8;
    public const double ScreenScaleFrom = 0.99;
    public const int StaggerStep = 40;
    public const int StaggerMax = 4;
    public const int StaggerItem = 300;
    public const int StaggerOffset = 8;
    public const int SubmenuMs = 180;
    public const int SidebarMs = 240;
    public const int ReducedFade = 120;
    public const int WindowMs = 200;
    public const int ToastIn = 180;
    public const int ToastOut = 120;

    /// <summary>آخر انتقال خلص: المدة الفعلية من أول الحركة لحد Completed — بيستخدمه فحص الحركة.</summary>
    public static event Action<int>? TransitionCompleted;

    static readonly CubicEase SpecEase = new() { EasingMode = EasingMode.EaseOut };

    static Duration Ms(int milliseconds) => new(TimeSpan.FromMilliseconds(milliseconds));

    // مرجع واحد للانتقال الشغّال — الضغط السريع بيقفل القديم بدل ما يكدّس لقطات فوق بعضها.
    static Storyboard? _active;
    static FrameworkElement? _activeHost;
    static Image? _activeGhost;
    static Stopwatch? _clock;

    /// <summary>
    /// انتقال الشاشة: اللقطة (الشاشة القديمة) بتخرج، والجديدة بتدخل — ستوري بورد واحد للاتنين.
    /// لو الحركة مقفولة أو مفيش لقطة: المحتوى بيتغيّر وتلاشي ١٢٠ms بس.
    /// </summary>
    public static void Transition(ContentControl host, Image? ghost, Action? swap)
    {
        FinishActive();

        if (!Enabled || ghost?.Source is null || host.ActualWidth < 1)
        {
            swap?.Invoke();
            ScreenIn(host);
            return;
        }

        swap?.Invoke();

        var group = EnsureHostTransform(host);
        var slide = (TranslateTransform)group.Children[0];
        var scale = (ScaleTransform)group.Children[1];
        EnsureGhostTransform(ghost);

        // نقطة البداية قبل أول إطار — مفيش وميض لأن الشاشة الجديدة بتبدأ شفافة.
        host.Opacity = 0;
        slide.Y = -ScreenOffset;
        scale.ScaleX = ScreenScaleFrom;
        scale.ScaleY = ScreenScaleFrom;
        ghost.Opacity = 1;

        var begin = TimeSpan.FromMilliseconds(NavOverlap);
        var storyboard = new Storyboard();

        // ١) القديمة: بتختفي وتنزل ٨px في ١٤٠ms
        Add(storyboard, ghost, "(UIElement.Opacity)", 1, 0, Ms(ScreenExit), TimeSpan.Zero);
        Add(storyboard, ghost, GhostSlidePath, 0, ScreenExitOffset, Ms(ScreenExit), TimeSpan.Zero);

        // ٢) الجديدة: من فوق ١٢px، تكبير ٠٫٩٩→١، وتلاشي — ٢٤٠ms بتبدأ عند ٨٠ms
        Add(storyboard, host, "(UIElement.Opacity)", 0, 1, Ms(ScreenEnter), begin);
        Add(storyboard, host, HostSlidePath, -ScreenOffset, 0, Ms(ScreenEnter), begin);
        Add(storyboard, host, HostScaleXPath, ScreenScaleFrom, 1, Ms(ScreenEnter), begin);
        Add(storyboard, host, HostScaleYPath, ScreenScaleFrom, 1, Ms(ScreenEnter), begin);

        storyboard.Completed += (_, _) => Complete(host, ghost, storyboard);

        _active = storyboard;
        _activeHost = host;
        _activeGhost = ghost;
        _clock = Stopwatch.StartNew();
        storyboard.Begin(host, true);
        StaggerIn(host, begin);
    }

    /// <summary>خروج الشاشة القديمة بس (اللقطة): تلاشي + ٨px لتحت في ١٤٠ms.</summary>
    public static void ScreenOut(Image ghost)
    {
        if (ghost.Source is null) return;

        var slide = EnsureGhostTransform(ghost);
        ghost.Opacity = 1;
        slide.Y = 0;
        ghost.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(1, 0, Ms(ScreenExit)) { EasingFunction = SpecEase });
        slide.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(0, ScreenExitOffset, Ms(ScreenExit)) { EasingFunction = SpecEase });
    }

    /// <summary>دخول الشاشة لوحدها (أول شاشة عند فتح البرنامج أو مفيش لقطة): من فوق ١٢px وتكبير ١٪.</summary>
    public static void ScreenIn(ContentControl host)
    {
        var group = EnsureHostTransform(host);
        var slide = (TranslateTransform)group.Children[0];
        var scale = (ScaleTransform)group.Children[1];

        if (!Enabled)
        {
            host.Opacity = 1;
            slide.Y = 0;
            scale.ScaleX = 1;
            scale.ScaleY = 1;
            FadeIn(host, ReducedFade);
            return;
        }

        var begin = TimeSpan.FromMilliseconds(NavOverlap);
        var duration = Ms(ScreenEnter);
        host.Opacity = 0;
        slide.Y = -ScreenOffset;
        scale.ScaleX = ScreenScaleFrom;
        scale.ScaleY = ScreenScaleFrom;

        host.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, duration) { BeginTime = begin, EasingFunction = SpecEase });
        slide.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(-ScreenOffset, 0, duration) { BeginTime = begin, EasingFunction = SpecEase });
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(ScreenScaleFrom, 1, duration) { BeginTime = begin, EasingFunction = SpecEase });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(ScreenScaleFrom, 1, duration) { BeginTime = begin, EasingFunction = SpecEase });

        StaggerIn(host, begin);
    }

    /// <summary>تتابع دخول الكروت: ٤٠ms بين كل كارت، ٤ عناصر كحد أقصى، وكل كارت ٣٠٠ms (تلاشي + ٨px).</summary>
    public static void StaggerIn(DependencyObject root, TimeSpan delay)
    {
        var panel = FindContainer(root);
        if (panel is null) return;

        var index = 0;
        foreach (var child in panel.Children.OfType<FrameworkElement>())
        {
            if (index >= StaggerMax) break;

            var start = delay + TimeSpan.FromMilliseconds(StaggerStep * index);
            var duration = Ms(Enabled ? StaggerItem : ReducedFade);

            if (!Enabled)
            {
                child.Opacity = 1;
                FadeIn(child, ReducedFade, start);
                index++;
                continue;
            }

            var slide = child.RenderTransform as TranslateTransform;
            if (slide is null)
            {
                slide = new TranslateTransform(0, StaggerOffset);
                child.RenderTransform = slide;
            }

            child.Opacity = 0;
            slide.Y = StaggerOffset;
            child.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(0, 1, duration) { BeginTime = start, EasingFunction = SpecEase });
            slide.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(StaggerOffset, 0, duration) { BeginTime = start, EasingFunction = SpecEase });
            index++;
        }
    }

    /// <summary>دخول أي نافذة: تلاشي + تكبير من ٠٫٩٨ لـ١ في ٢٠٠ms.</summary>
    public static void WindowIn(Window window)
    {
        if (!Enabled)
        {
            window.Opacity = 1;
            return;
        }

        var duration = Ms(WindowMs);
        window.Opacity = 0;
        window.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, duration) { EasingFunction = SpecEase });

        if (window.Content is FrameworkElement content && content.RenderTransform is not ScaleTransform)
        {
            var scale = new ScaleTransform(0.98, 0.98);
            content.RenderTransformOrigin = new Point(0.5, 0.5);
            content.RenderTransform = scale;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty,
                new DoubleAnimation(0.98, 1, duration) { EasingFunction = SpecEase });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty,
                new DoubleAnimation(0.98, 1, duration) { EasingFunction = SpecEase });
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

        var duration = Ms(SidebarMs);
        var animation = new DoubleAnimation(from, to, duration)
        {
            EasingFunction = SpecEase,
            FillBehavior = FillBehavior.Stop
        };
        animation.Completed += (_, _) => sidebar.BeginAnimation(FrameworkElement.WidthProperty, null);
        sidebar.BeginAnimation(FrameworkElement.WidthProperty, animation);
    }

    /// <summary>تلاشي بسيط (وضع تقليل الحركة: ١٢٠ms، صفر إزاحة وصفر تكبير).</summary>
    public static void FadeIn(UIElement element, int milliseconds, TimeSpan? begin = null)
    {
        element.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, new Duration(TimeSpan.FromMilliseconds(milliseconds)))
            {
                BeginTime = begin
            });
    }

    // مسارات الخصائص: الستوري بورد بيستهدف العنصر نفسه (مش الـFreezable) عشان يشتغل في كل الحالات
    const string GhostSlidePath = "(UIElement.RenderTransform).(TranslateTransform.Y)";
    const string HostSlidePath = "(UIElement.RenderTransform).(TransformGroup.Children)[0].(TranslateTransform.Y)";
    const string HostScaleXPath = "(UIElement.RenderTransform).(TransformGroup.Children)[1].(ScaleTransform.ScaleX)";
    const string HostScaleYPath = "(UIElement.RenderTransform).(TransformGroup.Children)[1].(ScaleTransform.ScaleY)";

    static void Add(Storyboard storyboard, DependencyObject target, string path,
        double from, double to, Duration duration, TimeSpan begin)
    {
        var animation = new DoubleAnimation(from, to, duration)
        {
            BeginTime = begin,
            EasingFunction = SpecEase,
            FillBehavior = FillBehavior.HoldEnd
        };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, new PropertyPath(path));
        storyboard.Children.Add(animation);
    }

    static void Complete(ContentControl host, Image ghost, Storyboard storyboard)
    {
        // انتقال اتقفل واستبدل بغيره: ماينفعش يمسح حالة الانتقال الجديد.
        if (!ReferenceEquals(_active, storyboard)) return;

        // زمن الحركة من ساعة الستوري بورد نفسه — مش وقت حائط، عشان تأخير الـdispatcher
        // (اللي بيأخر رفع Completed) مايتحسبش على الأنيميشن.
        var elapsed = 0;
        try
        {
            elapsed = (int)(storyboard.GetCurrentTime(host)?.TotalMilliseconds ?? 0);
        }
        catch (InvalidOperationException)
        {
            elapsed = (int)(_clock?.ElapsedMilliseconds ?? 0);
        }
        _active = null;
        _activeHost = null;
        _activeGhost = null;
        _clock = null;

        Cleanup(host, ghost);
        TransitionCompleted?.Invoke(elapsed);
    }

    /// <summary>يقفل أي انتقال شغّال فورًا: مفيش طبقات لقطات متراكمة ولا قيم أنيميشن معلّقة.</summary>
    public static void FinishActive()
    {
        var storyboard = _active;
        var host = _activeHost;
        var ghost = _activeGhost;
        if (storyboard is null) return;

        _active = null;
        _activeHost = null;
        _activeGhost = null;
        _clock = null;

        try { storyboard.Stop(); } catch (InvalidOperationException) { /* الستوري بورد اتقفل خلاص */ }

        if (host is ContentControl control) Cleanup(control, ghost);
        else if (ghost is not null) CleanupGhost(ghost);
    }

    static void Cleanup(ContentControl host, Image? ghost)
    {
        CleanupGhost(ghost);

        host.BeginAnimation(UIElement.OpacityProperty, null);
        host.Opacity = 1;

        if (host.RenderTransform is not TransformGroup group || group.Children.Count < 2) return;
        if (group.Children[0] is TranslateTransform slide)
        {
            slide.BeginAnimation(TranslateTransform.YProperty, null);
            slide.Y = 0;
        }
        if (group.Children[1] is ScaleTransform scale)
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            scale.ScaleX = 1;
            scale.ScaleY = 1;
        }
    }

    static void CleanupGhost(Image? ghost)
    {
        if (ghost is null) return;

        ghost.BeginAnimation(UIElement.OpacityProperty, null);
        ghost.Opacity = 1;
        if (ghost.RenderTransform is TranslateTransform slide)
        {
            slide.BeginAnimation(TranslateTransform.YProperty, null);
            slide.Y = 0;
        }
        ghost.Source = null;
        ghost.Visibility = Visibility.Collapsed;
    }

    /// <summary>الشاشة بتتحرك رأسيًا وتكبر بس — TransformGroup (Translate + Scale) حول المنتصف.</summary>
    static TransformGroup EnsureHostTransform(ContentControl host)
    {
        if (host.RenderTransform is TransformGroup existing && existing.Children.Count >= 2)
            return existing;

        var group = new TransformGroup();
        group.Children.Add(new TranslateTransform());
        group.Children.Add(new ScaleTransform(1, 1));
        host.RenderTransformOrigin = new Point(0.5, 0.5);
        host.RenderTransform = group;
        return group;
    }

    static TranslateTransform EnsureGhostTransform(Image ghost)
    {
        if (ghost.RenderTransform is TranslateTransform slide) return slide;

        slide = new TranslateTransform();
        ghost.RenderTransform = slide;
        return slide;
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

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var found = FindContainer(VisualTreeHelper.GetChild(root, i));
            if (found is not null) return found;
        }

        return null;
    }
}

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
        => System.Windows.Application.Current?.TryFindResource(key) is double value ? value : fallback;

    private static Duration Dur(string key)
        => System.Windows.Application.Current?.TryFindResource(key) is Duration value
            ? value
            : new Duration(TimeSpan.FromMilliseconds(140));

    private static IEasingFunction Ease()
        => System.Windows.Application.Current?.TryFindResource("EaseOut") as IEasingFunction
           ?? new CubicEase { EasingMode = EasingMode.EaseOut };
}
