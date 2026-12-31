using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AllamErp.Wpf.Theme;

namespace AllamErp.Wpf.Controls;

/// <summary>عيلة السبرينج: أسطح وانتقالات (A) ولا أزرار (B).</summary>
public enum SpringKind
{
    Surface,
    Button
}

/// <summary>
/// حركة كروت التنبيهات: سبرينج بيتحسب كل فريم، وبيتحرّك على Transform وOpacity بس.
///
/// الأرقام من ورقة الحركة الملزمة:
///   A (الأسطح والانتقالات): stiffness ٥٢٠ / damping ٣٨ ≈ ٢٦٠ms من غير تجاوز.
///   B (الأزرار بس): نفس السرعة بتجاوز ٤٪ — التخميد ٣٢٫٦ محسوب من التجاوز المطلوب
///     (c = 2ζ√k، وζ = 0.7156 بتجاوز ٤٪).
///
/// الاحتياطي الإجباري: لو «تقليل الحركة» مفتوح في ويندوز، أو الجهاز بيرسم برمجي (بطيء)،
/// بنرجع لمدد v6 (٩٠/١٤٠/٢٢٠) من غير أي تغيير في الشكل.
///
/// ولو الفريمات ماجتش أصلاً (نافذة مخفية أو رندر خارج الشاشة) فيه مؤقت أمان بيحط
/// الحالة النهائية، عشان مفيش عنصر يفضل مخفي للأبد.
/// </summary>
public static class NotificationMotion
{
    public const double Stiffness = 520d;

    /// <summary>سبرينج A — الأسطح والانتقالات.</summary>
    public const double Damping = 38d;

    /// <summary>سبرينج B — الأزرار: نفس السرعة بتجاوز ٤٪.</summary>
    public const double ButtonDamping = 32.6d;

    /// <summary>مدد v6 الاحتياطية بالمللي ثانية.</summary>
    public const int FallbackFast = 90;
    public const int FallbackBase = 140;
    public const int FallbackSlow = 220;

    /// <summary>أقصى عنصر متحرك في اللحظة — زيادة عنه بتتنط للحالة النهائية.</summary>
    public const int MaxAnimatedElements = 40;

    /// <summary>مؤقت الأمان: أطول من أي حركة سبرينج هنا بكتير.</summary>
    private const int GuardMs = 700;

    private static readonly List<Animator> Active = new();
    private static Stopwatch? _clock;
    private static TimeSpan _last;
    private static bool _hooked;

    /// <summary>جهاز بيرسم برمجي (Tier ٠ أو ١) = بطيء: الحركة بتقع للمدد الاحتياطية.</summary>
    public static bool SlowDevice => RenderCapability.Tier >> 16 <= 1;

    /// <summary>الحركة شغالة: مفتوحة في ويندوز والجهاز مش بطيء.</summary>
    public static bool MotionEnabled => ThemeService.AnimationsEnabled && !SlowDevice;

    /// <summary>دخول عنصر: من تحت ١٨px وشفافية صفر، بسبرينج A.</summary>
    public static void Enter(UIElement element, double offset = 18d, Action? done = null) =>
        Run(element, SpringKind.Surface, offset, 0d, 0d, 1d, 1d, 1d, done);

    /// <summary>خروج عنصر: تلاشي ٩٠ms — مش سبرينج، عشان الاختفاء يبقى أسرع من الظهور.</summary>
    public static void Exit(UIElement element, Action? done = null) =>
        Run(element, SpringKind.Surface, 0d, 0d, 1d, 0d, 1d, 1d, done);

    /// <summary>
    /// دخول زر (أو الوعاء اللي شايله) بسبرينج B — التجاوز ٤٪ هو اللي بيدّي إحساس الضغطة.
    /// مش بنلمس RenderTransform بتاع الزر نفسه: الحركة الضمنية في الثيم بتملكه.
    /// </summary>
    public static void ButtonIn(UIElement element, double offset = 8d, Action? done = null) =>
        Run(element, SpringKind.Button, offset, 0d, 0d, 1d, 1d, 1d, done);

    private static void Run(UIElement element, SpringKind kind, double fromY, double toY,
        double fromOpacity, double toOpacity, double fromScale, double toScale, Action? done)
    {
        if (element is null) return;

        if (!MotionEnabled || Active.Count >= MaxAnimatedElements)
        {
            Fallback(element, fromY, toY, fromOpacity, toOpacity, fromScale, toScale, done);
            return;
        }

        var slide = EnsureSlide(element);
        var scale = fromScale == toScale ? null : EnsureScale(element);

        var animator = new Animator
        {
            Element = element,
            Slide = slide,
            Scale = scale,
            FromY = fromY,
            ToY = toY,
            FromOpacity = fromOpacity,
            ToOpacity = toOpacity,
            FromScale = fromScale,
            ToScale = toScale,
            Stiffness = Stiffness,
            Damping = kind == SpringKind.Button ? ButtonDamping : Damping,
            Done = done
        };

        // الحالة الأولى قبل أول فريم — مفيش وميض.
        animator.Apply(0d);
        Active.Add(animator);
        Hook();
        Guard(element, animator);
    }

    /// <summary>
    /// الاحتياطي: مدد v6 بنفس الشكل (Transform + Opacity). بيمشي لما الحركة مقفولة
    /// أو الجهاز بطيء أو عدد العناصر المتحركة عدّى الحد.
    /// </summary>
    private static void Fallback(UIElement element, double fromY, double toY, double fromOpacity,
        double toOpacity, double fromScale, double toScale, Action? done)
    {
        var slide = EnsureSlide(element);
        var entering = toOpacity >= fromOpacity;
        var milliseconds = entering ? FallbackBase : FallbackFast;
        var duration = TimeSpan.FromMilliseconds(milliseconds);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        slide.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(fromY, toY, duration) { EasingFunction = ease });

        var fade = new DoubleAnimation(fromOpacity, toOpacity, duration) { EasingFunction = ease };
        if (done is not null) fade.Completed += (_, _) => done();
        element.BeginAnimation(UIElement.OpacityProperty, fade);

        if (fromScale != toScale)
        {
            var scale = EnsureScale(element);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty,
                new DoubleAnimation(fromScale, toScale, duration) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty,
                new DoubleAnimation(fromScale, toScale, duration) { EasingFunction = ease });
        }
    }

    /// <summary>مؤقت أمان: لو الفريمات ماجتش (رندر خارج الشاشة) بنحط الحالة النهائية بنفسنا.</summary>
    private static void Guard(UIElement element, Animator animator)
    {
        var dispatcher = element.Dispatcher;
        if (dispatcher is null) return;

        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(GuardMs), DispatcherPriority.Background,
            (_, _) => { }, dispatcher);
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (!Active.Remove(animator)) return;
            animator.Apply(1d);
            animator.Done?.Invoke();
            if (Active.Count == 0) Unhook();
        };
        timer.Start();
    }

    private static void Hook()
    {
        if (_hooked) return;

        _hooked = true;
        _clock = Stopwatch.StartNew();
        _last = _clock.Elapsed;
        CompositionTarget.Rendering += OnFrame;
    }

    private static void Unhook()
    {
        if (!_hooked) return;

        _hooked = false;
        CompositionTarget.Rendering -= OnFrame;
        _clock = null;
    }

    private static void OnFrame(object? sender, EventArgs e)
    {
        if (_clock is null) return;

        var now = _clock.Elapsed;
        var dt = (now - _last).TotalSeconds;
        _last = now;
        if (dt <= 0d) return;

        // فريم طويل (تحميل شاشة) مايقلبش الحركة — بنقص الخطوة عشان التكامل يفضل مستقر.
        if (dt > 1d / 30d) dt = 1d / 30d;

        for (var index = Active.Count - 1; index >= 0; index--)
        {
            var animator = Active[index];
            var accel = -animator.Stiffness * (animator.Position - 1d) - animator.Damping * animator.Velocity;
            animator.Velocity += accel * dt;
            animator.Position += animator.Velocity * dt;

            if (Math.Abs(animator.Position - 1d) < 0.002d && Math.Abs(animator.Velocity) < 0.02d)
            {
                animator.Apply(1d);
                Active.RemoveAt(index);
                animator.Done?.Invoke();
                continue;
            }

            animator.Apply(animator.Position);
        }

        if (Active.Count == 0) Unhook();
    }

    private static TranslateTransform EnsureSlide(UIElement element)
    {
        if (element.RenderTransform is TranslateTransform existing) return existing;

        var slide = new TranslateTransform();
        element.RenderTransform = slide;
        return slide;
    }

    private static ScaleTransform EnsureScale(UIElement element)
    {
        if (element.RenderTransform is ScaleTransform existing) return existing;

        var scale = new ScaleTransform(1d, 1d);
        element.RenderTransform = scale;
        return scale;
    }

    /// <summary>عنصر متحرك واحد: التقدّم من ٠ لـ١ بسبرينج، وكل قناة بتتقرا منه.</summary>
    private sealed class Animator
    {
        public required UIElement Element { get; init; }

        public TranslateTransform? Slide { get; init; }

        public ScaleTransform? Scale { get; init; }

        public double FromY { get; init; }

        public double ToY { get; init; }

        public double FromOpacity { get; init; }

        public double ToOpacity { get; init; }

        public double FromScale { get; init; }

        public double ToScale { get; init; }

        public double Stiffness { get; init; }

        public double Damping { get; init; }

        public Action? Done { get; init; }

        public double Position { get; set; }

        public double Velocity { get; set; }

        public void Apply(double progress)
        {
            Element.Opacity = Math.Clamp(FromOpacity + (ToOpacity - FromOpacity) * progress, 0d, 1d);
            if (Slide is not null) Slide.Y = FromY + (ToY - FromY) * progress;

            if (Scale is null) return;
            var value = FromScale + (ToScale - FromScale) * progress;
            Scale.ScaleX = value;
            Scale.ScaleY = value;
        }
    }
}
