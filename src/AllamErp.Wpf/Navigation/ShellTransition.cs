using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace AllamErp.Wpf.Navigation;

/// <summary>
/// انتقال الشاشة v7 «ملموس»: الشاشة القديمة صورة بتختفي في ٩٠ms، والجديدة بتدخل
/// سبرينج A ٢٦٠ms بإزاحة ١٢px — Transform وOpacity بس، ومفيش فلاش (اللقطة بتغطي
/// الشاشة القديمة من أول لحظة، والخلفية رملية مش بيضا).
///
/// لو «تقليل الحركة» مفعّل في ويندوز أو الجهاز بطيء (رندر برمجي):
/// نفس الشكل بمدد v6 — ١٤٠ خروج و٢٢٠ دخول بـEaseOut، من غير سبرينج.
///
/// الضغط السريع: أي انتقال جديد بيقفل اللي قبله فورًا (Finish) قبل ما ياخد لقطة،
/// فمفيش لقطات متراكمة ومفيش شاشة عالقة شفافة.
/// </summary>
public static class ShellTransition
{
    private static Storyboard? _active;
    private static ContentControl? _host;
    private static Image? _ghost;
    private static TranslateTransform? _slide;
    private static Stopwatch? _clock;
    private static int _animated;
    private static DispatcherTimer? _guard;

    /// <summary>آخر انتقال خلص: المدة الفعلية بالمللي — بيستخدمها فحص الحركة.</summary>
    public static event Action<int>? Completed;

    /// <summary>عدد العناصر المتحركة في اللحظة (الحد الأقصى في المواصفة ٤٠).</summary>
    public static int AnimatedElements => _animated;

    /// <summary>بيشغّل الانتقال بعد ما المحتوى اتغيّر واللقطة القديمة اتحطت في ghost.</summary>
    public static void Run(ContentControl host, Image? ghost)
    {
        Finish();

        var slide = EnsureSlide(host);

        // تقليل الحركة: مفيش انتقال خالص. الشاشة الجديدة بتظهر زي ما هي، والشبح بيتشال.
        if (ShellMotionSpec.ReducedMotion)
        {
            host.Opacity = 1;
            slide.Y = 0;
            if (ghost is not null)
            {
                ghost.Visibility = Visibility.Collapsed;
                ghost.Source = null;
            }

            _animated = 0;
            Completed?.Invoke(0);
            return;
        }
        var spring = ShellMotionSpec.SpringEnabled;
        var exitMs = ShellMotionSpec.ExitMsFor(spring);
        var enterMs = ShellMotionSpec.EnterMsFor(spring);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        host.Opacity = 0;
        slide.Y = -ShellMotionSpec.ScreenOffsetPx;

        var board = new Storyboard();

        // (١) الجديدة: تلاشي ٩٠ms (نفس خروج القديمة، فمفيش لحظة فراغ) وإزاحة ١٢px بالسبرينج
        var fade = new DoubleAnimation(0, 1, new Duration(TimeSpan.FromMilliseconds(exitMs)))
        {
            EasingFunction = ease
        };
        Storyboard.SetTarget(fade, host);
        Storyboard.SetTargetProperty(fade, new PropertyPath(UIElement.OpacityProperty));
        board.Children.Add(fade);

        Timeline move = spring
            ? ShellMotionSpec.SpringA(-ShellMotionSpec.ScreenOffsetPx, 0, enterMs)
            : new DoubleAnimation(-ShellMotionSpec.ScreenOffsetPx, 0, new Duration(TimeSpan.FromMilliseconds(enterMs)))
            {
                EasingFunction = ease
            };
        Storyboard.SetTarget(move, slide);
        Storyboard.SetTargetProperty(move, new PropertyPath(TranslateTransform.YProperty));
        board.Children.Add(move);

        // (٢) القديمة (لقطة): تلاشي ٩٠ms من غير حركة — الصورة بتختفي في مكانها.
        // لو MotionEngine بدأ التلاشي في OnNavigating (وقت أخذ اللقطة) منلمسوش ومنعيدوش:
        // إعادة التشغيل هنا بتأجّل الخروج لمدة بناء الشاشة الجديدة (١٠٠–٢٠٠ms).
        var hasGhost = ghost is not null && ghost.Source is not null;
        if (hasGhost && ghost is not null)
        {
            if (Theme.MotionEngine.IsGhostFading(ghost))
            {
                // التلاشي شغّال من لحظة اللقطة — نسيبه يكمل بسرعته.
            }
            else
            {
                ghost.Visibility = Visibility.Visible;
                ghost.Opacity = 1;
                var leave = new DoubleAnimation(1, 0, new Duration(TimeSpan.FromMilliseconds(exitMs)))
                {
                    EasingFunction = ease
                };
                Storyboard.SetTarget(leave, ghost);
                Storyboard.SetTargetProperty(leave, new PropertyPath(UIElement.OpacityProperty));
                board.Children.Add(leave);
            }
        }

        _active = board;
        _host = host;
        _ghost = ghost;
        _slide = slide;
        _clock = Stopwatch.StartNew();
        _animated = hasGhost ? 2 : 1;

        board.Completed += (_, _) =>
        {
            if (ReferenceEquals(_active, board)) Finish(notify: true);
        };

        // شبكة أمان: على رانر مفيش فيه رندر منتظم، Completed مش مضمون إنه ييجي في وقته.
        // التايمر بيقفل الانتقال بعد مدة الحركة بالظبط، فمفيش ترانسفورم فاضل على الشاشة.
        _guard?.Stop();
        _guard = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(enterMs + ShellMotionSpec.GuardMarginMs)
        };
        _guard.Tick += (_, _) =>
        {
            _guard?.Stop();
            _guard = null;
            if (ReferenceEquals(_active, board)) Finish(notify: true);
        };
        _guard.Start();

        board.Begin(host, true);
    }

    /// <summary>بيقفل الانتقال الشغّال فورًا ويسيب الشاشة على حالتها النهائية (ضغط سريع/لقطة).</summary>
    public static void Finish() => Finish(notify: false);

    private static void Finish(bool notify)
    {
        var board = _active;
        _active = null;
        _guard?.Stop();
        _guard = null;

        // زمن الحركة من ساعة الستوري بورد نفسها (مش wall clock): تأخير الـdispatcher
        // على رانر بطيء بيزوّد الـwall clock من غير ما يغيّر مدة الحركة الفعلية.
        var clockMs = 0;
        if (board is not null)
        {
            try { clockMs = (int)board.GetCurrentTime().TotalMilliseconds; }
            catch (InvalidOperationException) { clockMs = 0; }
            board.Stop();
        }

        if (_host is not null)
        {
            _host.BeginAnimation(UIElement.OpacityProperty, null);
            _host.Opacity = 1;
        }

        if (_slide is not null)
        {
            _slide.BeginAnimation(TranslateTransform.YProperty, null);
            _slide.Y = 0;

            // الترانسفورم لازم يرجع identity فعليًا (مش Translate=0 على نفس الأوبجكت):
            // أي RenderTransform باقي على الـhost بيخلي WPF يرسمه في طبقة منفصلة،
            // وبعد ما الحركة تخلص آخر شريط ١٢px من منطقة المحتوى بيفضل مش بيتعاد رسمه (بيبان أسود).
            if (_host is not null && ReferenceEquals(_host.RenderTransform, _slide))
            {
                _host.RenderTransform = null;
                _host.InvalidateVisual();
            }
        }

        if (_ghost is not null && !Theme.MotionEngine.IsGhostFading(_ghost))
        {
            _ghost.BeginAnimation(UIElement.OpacityProperty, null);
            _ghost.Opacity = 1;
            _ghost.Source = null;
            _ghost.Visibility = Visibility.Collapsed;
        }

        var elapsed = clockMs > 0 ? clockMs : (_clock is null ? 0 : (int)_clock.ElapsedMilliseconds);
        _host = null;
        _ghost = null;
        _slide = null;
        _clock = null;
        _animated = 0;

        if (notify) Completed?.Invoke(elapsed);
    }

    private static TranslateTransform EnsureSlide(ContentControl host)
    {
        if (host.RenderTransform is TranslateTransform existing && !existing.IsFrozen) return existing;
        var slide = new TranslateTransform();
        host.RenderTransform = slide;
        return slide;
    }
}
