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
/// طبقة الحركة المشتركة — محرك سبرينج واحد (v7).
///
/// كل الحركة بتمشي على ساعة واحدة (SpringMotion / CompositionTarget.Rendering)،
/// والتكامل بيحصل في SpringMotion بخطوات ٤ms — مفيش Storyboard لكل عنصر.
///
/// انتقال الشاشة: القديمة صورة بتختفي ٩٠ms، والجديدة بتدخل بسبرينج ٢٦٠ms بإزاحة ١٢px.
/// ولو الحركة الجديدة مش مسموحة (تقليل حركة، جهاز بطيء، عدّينا ٤٠ عنصر متحرك):
/// بترجع لمدد v6 — ٩٠/١٤٠/٢٢٠ للعناصر، و١٤٠/٢٤٠/٨٠ للانتقال — بنفس الشكل بالظبط.
///
/// الأرقام كلها في MotionTokens: مفيش رقم حركة مكتوب هنا ولا في XAML.
/// </summary>
public static class MotionEngine
{
    // القرار الموحّد لتقليل الحركة (ShellMotionSpec) بيقفل المحرك كمان — مش الشل بس.
    // التجاوز (ReducedMotionOverride) كان بيقفل الانتقال ويسيب المحرك شغال.
    // بنسيب مسار الـfallback زي ما هو: AnimationOverride=false بيقفل AnimationsEnabled أصلاً.
    public static bool Enabled => ThemeService.AnimationsEnabled && !Navigation.ShellMotionSpec.ReducedMotion;

    // ===== أرقام المواصفة (ms / px) — المصدر الوحيد MotionTokens =====
    public const int ScreenTotal = MotionTokens.ScreenMs;
    public const int ScreenExit = MotionTokens.ScreenExitMs;
    public const int ScreenEnter = MotionTokens.ScreenMs;
    public const int NavOverlap = 0;
    public const int ScreenOffset = (int)MotionTokens.ScreenOffsetPx;
    public const int ScreenExitOffset = (int)MotionTokens.ScreenExitOffsetPx;
    public const double ScreenScaleFrom = MotionTokens.ScreenScaleFrom;
    public const int StaggerStep = 40;
    public const int StaggerMax = 6;
    public const int StaggerItem = 300;
    public const int StaggerOffset = 8;
    public const int SubmenuMs = 180;
    public const int SidebarMs = 240;
    public const int ReducedFade = 120;
    public const int WindowMs = 200;
    public const int ToastIn = 180;
    public const int ToastOut = 120;

    /// <summary>آخر انتقال خلص: المدة الفعلية من أول الحركة لحد آخر سبرينج — بيستخدمه فحص الحركة.</summary>
    public static event Action<int>? TransitionCompleted;

    static Duration Ms(int milliseconds) => new(TimeSpan.FromMilliseconds(milliseconds));

    // مسار انتقال v6 (طريق الرجوع): ستوري بورد واحد للاتنين.
    static Storyboard? _legacyStoryboard;
    static ContentControl? _legacyHost;
    static Image? _legacyGhost;
    static Stopwatch? _legacyClock;

    // مسار السبرينج: عنصرين بس (الشاشة القديمة والجديدة).
    static ContentControl? _springHost;
    static Image? _springGhost;
    static int _springPending;
    static TimeSpan _springStart;

    /// <summary>
    /// انتقال الشاشة: اللقطة (الشاشة القديمة) بتخرج، والجديدة بتدخل.
    /// لو الحركة مقفولة أو مفيش لقطة: المحتوى بيتغيّر وتلاشي ١٢٠ms بس.
    /// </summary>
    public static void Transition(ContentControl host, Image? ghost, Action? swap)
    {
        FinishActive();
        swap?.Invoke();

        if (!Enabled || ghost?.Source is null || host.ActualWidth < 1)
        {
            ScreenIn(host);
            return;
        }

        if (SpringMotion.SpringsAvailable) TransitionSpring(host, ghost);
        else TransitionLegacy(host, ghost);
    }

    /// <summary>خروج الشاشة القديمة بس (اللقطة): تلاشي + ٨px لتحت في ٩٠ms.</summary>
    public static void ScreenOut(Image ghost)
    {
        if (ghost.Source is null) return;

        EnsureGhostTransform(ghost);
        ghost.Opacity = 1;
        SpringMotion.Attach(ghost, SpringProperty.Opacity, 0, SpringProfile.Fade);
        SpringMotion.Attach(ghost, SpringProperty.TranslateY, ScreenExitOffset, SpringProfile.Fade);
    }

    /// <summary>دخول الشاشة لوحدها (أول شاشة عند فتح البرنامج أو مفيش لقطة): من فوق ١٢px وتكبير ١٪.</summary>
    public static void ScreenIn(ContentControl host)
    {
        var group = EnsureHostTransform(host);
        var slide = SlideOf(group) ?? new TranslateTransform();
        var scale = ScaleOf(group) ?? new ScaleTransform(1, 1);

        if (!Enabled)
        {
            host.Opacity = 1;
            slide.Y = 0;
            scale.ScaleX = 1;
            scale.ScaleY = 1;
            FadeIn(host, ReducedFade);
            return;
        }

        host.BeginAnimation(UIElement.OpacityProperty, null);
        host.Opacity = 0;
        slide.Y = -ScreenOffset;
        scale.ScaleX = ScreenScaleFrom;
        scale.ScaleY = ScreenScaleFrom;

        SpringMotion.Attach(host, SpringProperty.Opacity, 1, SpringProfile.Screen);
        SpringMotion.Attach(host, SpringProperty.TranslateY, 0, SpringProfile.Screen);
        SpringMotion.Attach(host, SpringProperty.Scale, 1, SpringProfile.Screen);

        StaggerIn(host, TimeSpan.Zero);
    }

    /// <summary>تتابع دخول الكروت: ٤٠ms بين كل كارت، ٦ عناصر كحد أقصى (رقم ورقة الحركة)، وكل كارت سبرينج أساسي.</summary>
    public static void StaggerIn(DependencyObject root, TimeSpan delay)
    {
        var panel = FindContainer(root);
        if (panel is null) return;

        var index = 0;
        foreach (var child in panel.Children.OfType<FrameworkElement>())
        {
            if (index >= StaggerMax) break;

            var start = (int)Math.Round(delay.TotalMilliseconds) + (StaggerStep * index);

            if (!Enabled)
            {
                child.Opacity = 1;
                FadeIn(child, ReducedFade, TimeSpan.FromMilliseconds(start));
                index++;
                continue;
            }

            var slide = SpringMotion.EnsureTranslate(child);
            if (slide is null)
            {
                index++;
                continue;
            }

            child.Opacity = 0;
            slide.Y = StaggerOffset;

            SpringMotion.Attach(child, SpringProperty.Opacity, 1, SpringProfile.Surface, start, null);
            SpringMotion.Attach(child, SpringProperty.TranslateY, 0, SpringProfile.Surface, start, null);
            index++;
        }
    }

    /// <summary>دخول أي نافذة: تلاشي + تكبير من ٠٫٩٨ لـ١ بسبرينج أساسي.</summary>
    public static void WindowIn(Window window)
    {
        if (!Enabled)
        {
            window.Opacity = 1;
            return;
        }

        window.Opacity = 0;
        SpringMotion.Attach(window, SpringProperty.Opacity, 1, SpringProfile.Surface);

        if (window.Content is not FrameworkElement content) return;

        var scale = SpringMotion.EnsureScale(content);
        if (scale is null) return;

        content.RenderTransformOrigin = new Point(0.5, 0.5);
        scale.ScaleX = 0.98;
        scale.ScaleY = 0.98;
        SpringMotion.Attach(content, SpringProperty.Scale, 1, SpringProfile.Surface);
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

        var animation = new DoubleAnimation(from, to, Ms(SidebarMs))
        {
            EasingFunction = new SpringEasingFunction
            {
                Stiffness = MotionTokens.SurfaceStiffness,
                Damping = MotionTokens.SurfaceDamping
            },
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

    // ===================== مسار السبرينج =====================

    /// <summary>
    /// اللقطات اللي بتتلاشى دلوقتي — **لكل لقطة على حدة**، مش فلاج ساكن على الكلاس.
    /// فلاج ساكن كان بيخلط بين نافذتين أو بين تنقّلين ورا بعض بسرعة: تلاشي يخلص بعد ما
    /// انتقال جديد بدأ، فلقطة تتخفي في نص انتقال تاني أو تفضل على الشاشة.
    /// </summary>
    static readonly ConditionalWeakTable<Image, object> GhostFades = new();

    /// <summary>اللقطة دي بتتلاشى دلوقتي؟ (الشل بيسأل عشان ما يعيدش تشغيل التلاشي من الأول).</summary>
    public static bool IsGhostFading(Image? ghost) => ghost is not null && GhostFades.TryGetValue(ghost, out _);

    /// <summary>
    /// تلاشي اللقطة القديمة في ٩٠ms (ورقة الحركة) واختفاؤها عند نهايتها.
    ///
    /// الشيل بيناديها لحظة أخذ اللقطة — قبل ما الشاشة الجديدة تتبني — عشان التلاشي يبدأ
    /// فورًا مهما طال بناء الشاشة. قبل كده كان بيبدأ جوه الانتقال، والانتقال بيتنادى بعد
    /// البناء، فالمقاس كان ١٤٧–٢٧٥ms بدل ٩٠. الانتقال بيناديها كخطة تانية لو مابدأتش.
    /// </summary>
    public static void FadeOutGhost(Image? ghost)
    {
        if (ghost is null || GhostFades.TryGetValue(ghost, out _)) return;
        if (ghost.Visibility != Visibility.Visible) return;

        GhostFades.Add(ghost, new object());
        var fade = new DoubleAnimation(ghost.Opacity, 0, Ms(MotionTokens.ScreenExitMs))
        {
            EasingFunction = MotionTokens.LegacyEase(),
            FillBehavior = FillBehavior.Stop
        };
        fade.Completed += (_, _) =>
        {
            ghost.BeginAnimation(UIElement.OpacityProperty, null);
            ghost.Opacity = 0;
            ghost.Source = null;
            ghost.Visibility = Visibility.Collapsed;
            GhostFades.Remove(ghost);
        };
        ghost.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    static void TransitionSpring(ContentControl host, Image ghost)
    {
        var group = EnsureHostTransform(host);
        var slide = SlideOf(group) ?? new TranslateTransform();
        var scale = ScaleOf(group) ?? new ScaleTransform(1, 1);
        EnsureGhostTransform(ghost);

        // نقطة البداية قبل أول إطار — مفيش وميض لأن الشاشة الجديدة بتبدأ شفافة.
        host.BeginAnimation(UIElement.OpacityProperty, null);
        host.Opacity = 0;
        slide.Y = -ScreenOffset;
        scale.ScaleX = ScreenScaleFrom;
        scale.ScaleY = ScreenScaleFrom;

        // لو الشيل بدأ التلاشي لحظة أخذ اللقطة، مابنلمسوش: إعادة ضبط الشفافية لـ١ كانت
        // هتلغي التلاشي اللي شغال. لو محدش بدأه (نداء مباشر من فحص)، بنبدأه هنا.
        if (!IsGhostFading(ghost))
        {
            ghost.BeginAnimation(UIElement.OpacityProperty, null);
            ghost.Opacity = 1;
            FadeOutGhost(ghost);
        }

        _springHost = host;
        _springGhost = ghost;
        _springPending = 3;
        _springStart = SpringMotion.Now;

        SpringMotion.Attach(host, SpringProperty.Opacity, 1, SpringProfile.Surface, 0, OnSpringFinished, true);
        SpringMotion.Attach(host, SpringProperty.TranslateY, 0, SpringProfile.Surface, 0, OnSpringFinished, true);
        SpringMotion.Attach(host, SpringProperty.Scale, 1, SpringProfile.Surface, 0, OnSpringFinished, true);

        StaggerIn(host, TimeSpan.Zero);
    }

    static void OnSpringFinished()
    {
        if (_springPending > 0) _springPending--;
        if (_springPending > 0) return;

        var host = _springHost;
        var ghost = _springGhost;
        var elapsed = (int)Math.Round((SpringMotion.Now - _springStart).TotalMilliseconds);
        _springHost = null;
        _springGhost = null;

        if (host is not null) Cleanup(host, ghost);
        else if (ghost is not null) CleanupGhost(ghost);

        TransitionCompleted?.Invoke(elapsed);
    }

    // ===================== طريق الرجوع: v6 =====================

    /// <summary>نفس انتقال v6 بالحرف: خروج ١٤٠ + دخول ٢٤٠ بتداخل ٨٠.</summary>
    static void TransitionLegacy(ContentControl host, Image ghost)
    {
        var group = EnsureHostTransform(host);
        var slide = SlideOf(group) ?? new TranslateTransform();
        var scale = ScaleOf(group) ?? new ScaleTransform(1, 1);
        EnsureGhostTransform(ghost);

        host.Opacity = 0;
        slide.Y = -ScreenOffset;
        scale.ScaleX = ScreenScaleFrom;
        scale.ScaleY = ScreenScaleFrom;
        ghost.Opacity = 1;

        var exit = MotionTokens.LegacyScreenExit;
        var enter = MotionTokens.LegacyScreenEnter;
        var begin = MotionTokens.LegacyScreenOverlap.TimeSpan;
        var ease = MotionTokens.LegacyEase();
        var storyboard = new Storyboard();

        Add(storyboard, ghost, "(UIElement.Opacity)", 1, 0, exit, TimeSpan.Zero, ease);
        Add(storyboard, ghost, GhostSlidePath, 0, ScreenExitOffset, exit, TimeSpan.Zero, ease);

        Add(storyboard, host, "(UIElement.Opacity)", 0, 1, enter, begin, ease);
        // استهداف الترانسفورم نفسه بدل مسار نصي بالـindex — أي ترانسفورم جديد في الأول
        // كان بيكسر حركة الشاشة في طريق v6 من غير أي خطأ.
        AddDirect(storyboard, slide, TranslateTransform.YProperty, -ScreenOffset, 0, enter, begin, ease);
        AddDirect(storyboard, scale, ScaleTransform.ScaleXProperty, ScreenScaleFrom, 1, enter, begin, ease);
        AddDirect(storyboard, scale, ScaleTransform.ScaleYProperty, ScreenScaleFrom, 1, enter, begin, ease);

        storyboard.Completed += (_, _) => CompleteLegacy(host, ghost, storyboard);

        _legacyStoryboard = storyboard;
        _legacyHost = host;
        _legacyGhost = ghost;
        _legacyClock = Stopwatch.StartNew();
        storyboard.Begin(host, true);
        StaggerIn(host, begin);
    }

    // مسارات الخصائص: الستوري بورد بيستهدف العنصر نفسه (مش الـFreezable) عشان يشتغل في كل الحالات
    const string GhostSlidePath = "(UIElement.RenderTransform).(TranslateTransform.Y)";
    const string HostSlidePath = "(UIElement.RenderTransform).(TransformGroup.Children)[0].(TranslateTransform.Y)";
    const string HostScaleXPath = "(UIElement.RenderTransform).(TransformGroup.Children)[1].(ScaleTransform.ScaleX)";
    const string HostScaleYPath = "(UIElement.RenderTransform).(TransformGroup.Children)[1].(ScaleTransform.ScaleY)";

    static void Add(Storyboard storyboard, DependencyObject target, string path,
        double from, double to, Duration duration, TimeSpan begin, IEasingFunction ease)
    {
        var animation = new DoubleAnimation(from, to, duration)
        {
            BeginTime = begin,
            EasingFunction = ease,
            FillBehavior = FillBehavior.HoldEnd
        };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, new PropertyPath(path));
        storyboard.Children.Add(animation);
    }

    /// <summary>
    /// نفس `Add` بس بيستهدف خاصية على الكائن نفسه (مش مسار نصي بالـindex).
    /// المسار النصي `Children[0]` بيكسر لو أي ترانسفورم تاني اتضاف في الأول.
    /// </summary>
    static void AddDirect(Storyboard storyboard, DependencyObject target, DependencyProperty property,
        double from, double to, Duration duration, TimeSpan begin, IEasingFunction ease)
    {
        var animation = new DoubleAnimation(from, to, duration)
        {
            BeginTime = begin,
            EasingFunction = ease,
            FillBehavior = FillBehavior.HoldEnd
        };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, new PropertyPath(property));
        storyboard.Children.Add(animation);
    }

    static void CompleteLegacy(ContentControl host, Image ghost, Storyboard storyboard)
    {
        // انتقال اتقفل واستبدل بغيره: ماينفعش يمسح حالة الانتقال الجديد.
        if (!ReferenceEquals(_legacyStoryboard, storyboard)) return;

        var elapsed = 0;
        try
        {
            elapsed = (int)(storyboard.GetCurrentTime(host)?.TotalMilliseconds ?? 0);
        }
        catch (InvalidOperationException)
        {
            elapsed = (int)(_legacyClock?.ElapsedMilliseconds ?? 0);
        }

        _legacyStoryboard = null;
        _legacyHost = null;
        _legacyGhost = null;
        _legacyClock = null;

        Cleanup(host, ghost);
        TransitionCompleted?.Invoke(elapsed);
    }

    /// <summary>يقفل أي انتقال شغّال فورًا: مفيش طبقات لقطات متراكمة ولا قيم أنيميشن معلّقة.</summary>
    public static void FinishActive()
    {
        if (_legacyStoryboard is not null)
        {
            var storyboard = _legacyStoryboard;
            var host = _legacyHost;
            var ghost = _legacyGhost;

            _legacyStoryboard = null;
            _legacyHost = null;
            _legacyGhost = null;
            _legacyClock = null;

            try { storyboard.Stop(); } catch (InvalidOperationException) { /* الستوري بورد اتقفل خلاص */ }

            if (host is not null) Cleanup(host, ghost);
            else if (ghost is not null) CleanupGhost(ghost);
        }

        if (_springHost is null && _springGhost is null) return;

        var springHost = _springHost;
        var springGhost = _springGhost;
        _springHost = null;
        _springGhost = null;
        _springPending = 0;

        if (springHost is not null) SpringMotion.Detach(springHost);
        if (springGhost is not null) SpringMotion.Detach(springGhost);

        if (springHost is not null) Cleanup(springHost, springGhost);
        else if (springGhost is not null) CleanupGhost(springGhost);
    }

    static void Cleanup(ContentControl host, Image? ghost)
    {
        CleanupGhost(ghost);

        host.BeginAnimation(UIElement.OpacityProperty, null);
        host.Opacity = 1;

        if (host.RenderTransform is not TransformGroup group) return;
        if (SlideOf(group) is { } slide)
        {
            slide.BeginAnimation(TranslateTransform.YProperty, null);
            slide.Y = 0;
        }
        if (ScaleOf(group) is { } scale)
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
        GhostFades.Remove(ghost);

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
    /// <summary>
    /// بيلاقي الإزاحة والتكبير **بالنوع** مش بالترتيب جوه الـTransformGroup.
    /// الترتيب بالـindex هشّ: أي كود بيحط ترانسفورم في الأول (Tilt3D مثلاً) بيكسر حركة
    /// الشاشة بصمت — الشفافية تفضل شغالة والحركة تختفي.
    /// </summary>
    static TranslateTransform? SlideOf(TransformGroup group) => group.Children.OfType<TranslateTransform>().FirstOrDefault();

    static ScaleTransform? ScaleOf(TransformGroup group) => group.Children.OfType<ScaleTransform>().FirstOrDefault();

    static TransformGroup EnsureHostTransform(ContentControl host)
    {
        if (host.RenderTransform is TransformGroup existing)
        {
            if (SlideOf(existing) is null) existing.Children.Add(new TranslateTransform());
            if (ScaleOf(existing) is null) existing.Children.Add(new ScaleTransform(1, 1));
            return existing;
        }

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
/// الحركة هنا سبرينج B (تجاوز ٤٪) — الأزرار بس، زي ورقة الحركة.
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

        SpringMotion.Attach(element, SpringProperty.Scale, to, SpringProfile.Button);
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
}
