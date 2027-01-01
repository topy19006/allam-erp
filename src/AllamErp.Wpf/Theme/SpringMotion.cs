using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AllamErp.Wpf.Theme;

/// <summary>الخاصية اللي السبرينج بيحرّكها — Transform وOpacity بس (مفيش layout).</summary>
public enum SpringProperty
{
    Opacity,
    TranslateX,
    TranslateY,
    Scale,
    ScaleX,
    ScaleY
}

/// <summary>منحنى الحركة: أساسي (من غير تجاوز) أو زر (تجاوز ٤٪) أو شاشة أو تلاشي سريع.</summary>
public enum SpringProfile
{
    Surface,
    Button,
    Screen,
    Fade
}

/// <summary>مقبض الحركة الشغّالة — بيتقفل بـStop() من غير ما ينادي onCompleted.</summary>
public readonly struct SpringHandle
{
    internal readonly SpringAnimation? Animation;

    internal SpringHandle(SpringAnimation? animation) => Animation = animation;

    public bool IsActive => Animation is { Done: false };

    public void Stop() => Animation?.Cancel();
}

/// <summary>
/// محرك السبرينج الوحيد في البرنامج.
///
/// تايمر واحد بس: CompositionTarget.Rendering بيحرّك كل السبرينجات المفتوحة،
/// مفيش تايمر لكل عنصر ومفيش Storyboard لكل حركة. التكامل عددي (نصف-ضمني) بخطوات
/// ٤ms، فالمحرك بيوصل لنفس النتيجة على ٦٠ و١٢٠ و١٤٤ هرتز.
///
/// واجهة ثابتة للوكلاء التانيين:
///   SpringMotion.Attach(element, property, targetValue)
///   SpringMotion.Attach(element, property, targetValue, profile, delayMs, onCompleted)
///   SpringMotion.Detach(element)
///   MotionTokens.For(profile) / MotionTokens.SettleMs(profile)
///   ReducedMotion.IsEnabled
///   MotionBudget.MaxAnimatedElements + PerformanceGuard.SlowDevice
///
/// ولو الحركة الجديدة مش مسموحة (تقليل حركة، جهاز بطيء، عدّينا ٤٠ عنصر متحرك):
/// بترجع لمدد v6 من ورقة الحركة — نفس الشكل بالظبط، الشكل مش بيتغير، المدة بس.
/// </summary>
public static class SpringMotion
{
    // الحالة لكل ثريد: عناصر WPF ليها خيط واحد، وساعة الرندر بتاعة كل خيط لوحده.
    // كمان الاختبارات بتشغّل المحرك على خيط STA بتاعها من غير أي تداخل مع التطبيق.
    [ThreadStatic] static List<SpringAnimation>? _running;
    [ThreadStatic] static TimeSpan _now;
    [ThreadStatic] static TimeSpan _lastFrame;
    [ThreadStatic] static bool _hasFrame;
    [ThreadStatic] static bool _subscribed;
    [ThreadStatic] static int _springsStarted;
    [ThreadStatic] static int _legacyStarts;

    static List<SpringAnimation> Running => _running ??= new List<SpringAnimation>();

    /// <summary>عدد الحركات الشغّالة دلوقتي.</summary>
    public static int ActiveAnimations => Running.Count;

    /// <summary>عدد العناصر المتحركة (مش الحركات) — ده اللي السقف بيحسبه.</summary>
    public static int ActiveElements
    {
        get
        {
            if (Running.Count == 0) return 0;
            var elements = new HashSet<FrameworkElement>();
            foreach (var animation in Running) elements.Add(animation.Element);
            return elements.Count;
        }
    }

    public static bool IsRunning => Running.Count > 0;

    /// <summary>كام سبرينج ابتدا (تشخيص / تقرير الحركة).</summary>
    public static int SpringsStarted => _springsStarted;

    /// <summary>عدد التحريرات المعلّقة في مسار v6 (تستات: التحرير بيتنادى بإيد التست).</summary>
    internal static int PendingReleaseCount => _pendingReleases.Count;

    /// <summary>عدد السبرينجات الشغالة دلوقتي (تستات: ساعة المحرك بتتحرك بإيد التست).</summary>
    internal static int RunningCount => Running.Count;

    /// <summary>كام مرة رجعنا لمدد v6 بدل السبرينج.</summary>
    public static int LegacyStarts => _legacyStarts;

    /// <summary>ساعة المحرك: مجموع أزمنة الإطارات اللي الحركة عاشتها.</summary>
    internal static TimeSpan Now => _now;

    /// <summary>مفيش سبرينج جديد دلوقتي؟ (تقليل حركة / جهاز بطيء / السقف اتعدّى)</summary>
    public static bool SpringsAvailable =>
        !ReducedMotion.IsEnabled && !PerformanceGuard.SlowDevice && !MotionBudget.IsSaturated;

    // ===================== الواجهة =====================

    public static SpringHandle Attach(FrameworkElement element, SpringProperty property, double targetValue)
        => Attach(element, property, targetValue, SpringProfile.Surface, 0, null, false);

    public static SpringHandle Attach(FrameworkElement element, SpringProperty property, double targetValue, SpringProfile profile)
        => Attach(element, property, targetValue, profile, 0, null, false);

    public static SpringHandle Attach(FrameworkElement element, SpringProperty property, double targetValue,
        SpringProfile profile, int delayMs, Action? onCompleted)
        => Attach(element, property, targetValue, profile, delayMs, onCompleted, false);

    /// <summary>
    /// force: بيعدّي سقف الأربعين عنصر — للانتقال بس (عنصرين محددين: الشاشة القديمة والجديدة).
    /// onCompleted بتتنادى مرة واحدة بالظبط على كل المسارات، إلا لو الحركة اتقفلت بـStop.
    /// </summary>
    internal static SpringHandle Attach(FrameworkElement element, SpringProperty property, double targetValue,
        SpringProfile profile, int delayMs, Action? onCompleted, bool force)
    {
        if (element is null) return default;

        // ١) الحركة مقفولة من ويندوز (ورقة MotionOff = صفر مدة): القيمة النهائية على طول.
        if (!ThemeService.AnimationsEnabled)
        {
            Cancel(element, property);
            Write(element, property, targetValue);
            onCompleted?.Invoke();
            return default;
        }

        // ٢) «تقليل الحركة» أو جهاز بطيء أو السقف اتعدّى: مدد v6 من ورقة الحركة، نفس الشكل.
        if (ReducedMotion.IsEnabled || PerformanceGuard.SlowDevice || (!force && MotionBudget.IsSaturated))
        {
            if (!force && MotionBudget.IsSaturated) MotionBudget.NoteRejected();
            _legacyStarts++;
            return AnimateLegacy(element, property, targetValue, profile, delayMs, onCompleted);
        }

        // ٣) السبرينج.
        var from = Current(element, property);
        var targets = Targets(element, property);
        if (targets.Count == 0)
        {
            // الترانسفورم بتاع القالب (متجمّد) — منلمسهوش، بنحط القيمة النهائية بس.
            onCompleted?.Invoke();
            return default;
        }

        Cancel(element, property);
        foreach (var (target, dependency) in targets) target.BeginAnimation(dependency, null);
        Write(element, property, from);

        var (stiffness, damping) = MotionTokens.For(profile);
        var animation = new SpringAnimation
        {
            Element = element,
            Property = property,
            Profile = profile,
            From = from,
            To = targetValue,
            Value = from,
            Velocity = 0,
            Stiffness = stiffness,
            Damping = damping,
            Tolerance = Math.Max(0.0015, 0.008 * Math.Abs(targetValue - from)),
            Apply = value => Write(element, property, value),
            StartAt = _now + TimeSpan.FromMilliseconds(Math.Max(0, delayMs)),
            OnCompleted = onCompleted
        };

        Running.Add(animation);
        _springsStarted++;
        EnsureSubscribed();
        return new SpringHandle(animation);
    }

    /// <summary>يقفل كل حركات العنصر من غير ما ينادي أي onCompleted.</summary>
    public static void Detach(FrameworkElement element)
    {
        if (element is null || Running.Count == 0) return;

        for (var i = Running.Count - 1; i >= 0; i--)
        {
            if (!ReferenceEquals(Running[i].Element, element)) continue;
            Running[i].Done = true;
            Running[i].OnCompleted = null;
            Running.RemoveAt(i);
        }

        if (Running.Count == 0) Unsubscribe();
    }

    /// <summary>يقفل حركة العنصر على خاصية واحدة بس.</summary>
    internal static void Cancel(FrameworkElement element, SpringProperty property)
    {
        if (element is null || Running.Count == 0) return;

        for (var i = Running.Count - 1; i >= 0; i--)
        {
            var animation = Running[i];
            if (!ReferenceEquals(animation.Element, element) || animation.Property != property) continue;
            animation.Done = true;
            animation.OnCompleted = null;
            Running.RemoveAt(i);
        }

        if (Running.Count == 0) Unsubscribe();
    }

    internal static void Remove(SpringAnimation animation)
    {
        Running.Remove(animation);
        if (Running.Count == 0) Unsubscribe();
    }

    // ===================== الساعة =====================

    /// <summary>
    /// خطوة ساعة بإيد الاختبار: بتدّي كل السبرينجات المفتوحة نفس الزمن بالظبط،
    /// فالمدات بتتقاس بالساعة بتاعة المحرك مش بساعة الحائط.
    /// </summary>
    internal static void Reset()
    {
        foreach (var animation in Running.ToArray()) animation.Cancel();
        Running.Clear();
        _now = TimeSpan.Zero;
        _lastFrame = TimeSpan.Zero;
        _hasFrame = false;
        _springsStarted = 0;
        _legacyStarts = 0;
        _pendingReleases.Clear();
        Unsubscribe();
    }

    /// <summary>إطار واحد بحجم dt — بيدّي كل السبرينجات المفتوحة نفس الزمن.</summary>
    internal static void Advance(TimeSpan dt)
    {
        if (Running.Count == 0) return;

        if (dt <= TimeSpan.Zero) dt = TimeSpan.FromMilliseconds(1);
        // وقفة طويلة (البرنامج كان ساكت) مش إطار حقيقي: بنحسبها إطار واحد.
        if (dt > TimeSpan.FromMilliseconds(250)) dt = TimeSpan.FromMilliseconds(16);

        _now += dt;

        var snapshot = Running.ToArray();
        foreach (var animation in snapshot)
        {
            if (animation.Done) continue;
            if (_now < animation.StartAt) continue;

            SpringSolver.Step(animation, dt);
            animation.Apply?.Invoke(animation.Value);

            if (!SpringSolver.Settled(animation)) continue;

            animation.Value = animation.To;
            animation.Apply?.Invoke(animation.To);
            animation.Done = true;
            Running.Remove(animation);
            var completed = animation.OnCompleted;
            animation.OnCompleted = null;
            completed?.Invoke();
        }

        if (Running.Count == 0) Unsubscribe();
    }

    static void OnRendering(object? sender, EventArgs e)
    {
        if (e is not RenderingEventArgs args)
        {
            Advance(TimeSpan.FromMilliseconds(16));
            return;
        }

        if (!_hasFrame)
        {
            // أول إطار بعد ما الحركة تبدأ: بنحسبه إطار واحد بدل ما نحسب الفراغ اللي قبله.
            _hasFrame = true;
            _lastFrame = args.RenderingTime;
            Advance(TimeSpan.FromMilliseconds(16));
            return;
        }

        var dt = args.RenderingTime - _lastFrame;
        _lastFrame = args.RenderingTime;
        Advance(dt);
    }

    static void EnsureSubscribed()
    {
        if (_subscribed) return;
        _hasFrame = false;
        CompositionTarget.Rendering += OnRendering;
        _subscribed = true;
    }

    static void Unsubscribe()
    {
        if (!_subscribed) return;
        CompositionTarget.Rendering -= OnRendering;
        _subscribed = false;
        _hasFrame = false;
    }

    // ===================== الرجوع لمدد v6 =====================

    static SpringHandle AnimateLegacy(FrameworkElement element, SpringProperty property, double targetValue,
        SpringProfile profile, int delayMs, Action? onCompleted)
    {
        Cancel(element, property);

        var targets = Targets(element, property);
        if (targets.Count == 0)
        {
            onCompleted?.Invoke();
            return default;
        }

        var duration = MotionTokens.LegacyDuration(profile);
        var ease = MotionTokens.LegacyEase();
        var remaining = targets.Count;

        foreach (var (target, dependency) in targets)
        {
            var animation = new DoubleAnimation(targetValue, duration)
            {
                EasingFunction = ease,
                FillBehavior = FillBehavior.HoldEnd
            };
            if (delayMs > 0) animation.BeginTime = TimeSpan.FromMilliseconds(delayMs);

            // التحرير مرة واحدة بالظبط: Completed والمؤقت الاحتياطي بيتنادوا الاتنين.
            var released = 0;
            void Release()
            {
                if (Interlocked.Exchange(ref released, 1) == 1) return;
                _pendingReleases.Remove(Release);

                // HoldEnd بيسيب الحركة ماسكة القيمة النهائية، فأي كتابة بعدها على نفس
                // الخاصية (بداية حركة جديدة، أو تثبيت الإزاحة في الـlayout زي SettleCells)
                // كانت بتتجاهل والقيمة القديمة تفضل معروضة. بنفك الحركة ونسيب القيمة
                // النهائية على الأساس: الشكل زي ما هو بالظبط، والكتابة اللي بعدها مسموعة.
                target.BeginAnimation(dependency, null);
                if (target is DependencyObject owner) owner.SetCurrentValue(dependency, targetValue);

                if (Interlocked.Decrement(ref remaining) == 0) onCompleted?.Invoke();
            }

            animation.Completed += (_, _) => Release();

            // شبكة أمان: ساعة الحركة في WPF بتتقدم بالرندر. في بيئة من غير رندر (رانر بلا
            // سطح مكتب، نافذة مش ظاهرة، أو رندر متوقف) Completed مابيتناداش أبدًا — والـ
            // HoldEnd بيفضل ماسك الخاصية، فأي كتابة بعدها بتتجاهل بصمت والقيمة القديمة
            // تفضل معروضة. مؤقت بالوقت الفعلي بيضمن إن الخاصية تتحرر مهما كانت الساعة.
            var safety = new System.Windows.Threading.DispatcherTimer(
                System.Windows.Threading.DispatcherPriority.Background)
            {
                Interval = (duration.HasTimeSpan ? duration.TimeSpan : TimeSpan.Zero) +
                           TimeSpan.FromMilliseconds(delayMs + 250)
            };
            safety.Tick += (_, _) =>
            {
                safety.Stop();
                Release();
            };
            safety.Start();

            _pendingReleases.Add(Release);
            target.BeginAnimation(dependency, animation);
        }

        return default;
    }

    /// <summary>
    /// تحرير فوري لكل حركات v6 المعلّقة — تستات بس. بينادي بالظبط نفس الدالة اللي
    /// Completed والمؤقت الاحتياطي بينادوها، وبشكل متزامن، فمفيش انتظار رندر ولا ساعة حائط.
    /// </summary>
    internal static void ReleasePendingForTest()
    {
        foreach (var release in _pendingReleases.ToArray()) release();
        _pendingReleases.Clear();
    }

    static readonly List<Action> _pendingReleases = new();

    // ===================== القيم والترانسفورم =====================

    static double Current(FrameworkElement element, SpringProperty property)
    {
        switch (property)
        {
            case SpringProperty.Opacity:
                return element.Opacity;
            case SpringProperty.TranslateX:
                return FindTranslate(element)?.X ?? 0;
            case SpringProperty.TranslateY:
                return FindTranslate(element)?.Y ?? 0;
            case SpringProperty.ScaleX:
                return FindScale(element)?.ScaleX ?? 1;
            case SpringProperty.ScaleY:
                return FindScale(element)?.ScaleY ?? 1;
            case SpringProperty.Scale:
                return FindScale(element)?.ScaleX ?? 1;
            default:
                return 0;
        }
    }

    static bool Write(FrameworkElement element, SpringProperty property, double value)
    {
        switch (property)
        {
            case SpringProperty.Opacity:
                element.Opacity = value;
                return true;
            case SpringProperty.TranslateX:
                {
                    var translate = EnsureTranslate(element);
                    if (translate is null) return false;
                    translate.X = value;
                    return true;
                }
            case SpringProperty.TranslateY:
                {
                    var translate = EnsureTranslate(element);
                    if (translate is null) return false;
                    translate.Y = value;
                    return true;
                }
            case SpringProperty.ScaleX:
                {
                    var scale = EnsureScale(element);
                    if (scale is null) return false;
                    scale.ScaleX = value;
                    return true;
                }
            case SpringProperty.ScaleY:
                {
                    var scale = EnsureScale(element);
                    if (scale is null) return false;
                    scale.ScaleY = value;
                    return true;
                }
            case SpringProperty.Scale:
                {
                    var scale = EnsureScale(element);
                    if (scale is null) return false;
                    scale.ScaleX = value;
                    scale.ScaleY = value;
                    return true;
                }
            default:
                return false;
        }
    }

    static List<(IAnimatable Target, DependencyProperty Property)> Targets(FrameworkElement element, SpringProperty property)
    {
        var targets = new List<(IAnimatable, DependencyProperty)>(2);

        switch (property)
        {
            case SpringProperty.Opacity:
                targets.Add((element, UIElement.OpacityProperty));
                break;
            case SpringProperty.TranslateX:
                {
                    var translate = EnsureTranslate(element);
                    if (translate is not null) targets.Add((translate, TranslateTransform.XProperty));
                    break;
                }
            case SpringProperty.TranslateY:
                {
                    var translate = EnsureTranslate(element);
                    if (translate is not null) targets.Add((translate, TranslateTransform.YProperty));
                    break;
                }
            case SpringProperty.ScaleX:
                {
                    var scale = EnsureScale(element);
                    if (scale is not null) targets.Add((scale, ScaleTransform.ScaleXProperty));
                    break;
                }
            case SpringProperty.ScaleY:
                {
                    var scale = EnsureScale(element);
                    if (scale is not null) targets.Add((scale, ScaleTransform.ScaleYProperty));
                    break;
                }
            case SpringProperty.Scale:
                {
                    var scale = EnsureScale(element);
                    if (scale is not null)
                    {
                        targets.Add((scale, ScaleTransform.ScaleXProperty));
                        targets.Add((scale, ScaleTransform.ScaleYProperty));
                    }
                    break;
                }
        }

        return targets;
    }

    /// <summary>الـTranslateTransform الموجود على العنصر (من غير إنشاء).</summary>
    internal static TranslateTransform? FindTranslate(FrameworkElement element)
    {
        if (element.RenderTransform is TranslateTransform single) return single;
        if (element.RenderTransform is TransformGroup group)
        {
            foreach (var child in group.Children)
                if (child is TranslateTransform translate) return translate;
        }

        return null;
    }

    /// <summary>الـScaleTransform الموجود على العنصر (من غير إنشاء).</summary>
    internal static ScaleTransform? FindScale(FrameworkElement element)
    {
        if (element.RenderTransform is ScaleTransform single) return single;
        if (element.RenderTransform is TransformGroup group)
        {
            foreach (var child in group.Children)
                if (child is ScaleTransform scale) return scale;
        }

        return null;
    }

    // ===== ملكية الترانسفورم =====
    // المحرك بيسجّل الترانسفورم اللي أنشأه بنفسه، وبيرجع له بالعلامة مش بالفهرس.
    // القاعدة اللي بتمنع عيب «الصفر الكدّاب» في العدّاد: محرك الحركة مايلمسش ترانسفورم
    // مش بتاعه. عنصر عنده إزاحة مصمّمة (تمركز أو offset) بيفضل مكانه، والمحرك يحرّك
    // ترانسفورم بتاعه هو في مجموعة معاه.
    private static readonly ConditionalWeakTable<FrameworkElement, OwnedTransforms> Owned = new();

    private sealed class OwnedTransforms
    {
        public TranslateTransform? Translate;
        public ScaleTransform? Scale;
    }

    /// <summary>
    /// كنترول بيعرّف ترانسفورم بنفسه ويطلب من المحرك يحرّكه (زي شريط رقم جوه خانة).
    /// من غير النداء ده المحرك مش هيلمس الترانسفورم — هيعمل واحد بتاعه.
    /// </summary>
    internal static void Adopt(FrameworkElement element, TranslateTransform translate)
    {
        if (element is null || translate is null) return;
        Owned.GetValue(element, static _ => new OwnedTransforms()).Translate = translate;
    }

    /// <summary>نفس الفكرة للـScale.</summary>
    internal static void Adopt(FrameworkElement element, ScaleTransform scale)
    {
        if (element is null || scale is null) return;
        Owned.GetValue(element, static _ => new OwnedTransforms()).Scale = scale;
    }

    /// <summary>الترانسفورم اللي المحرك أنشأه للعنصر ده ولسه متثبّت عليه — أو null.</summary>
    internal static TranslateTransform? OwnedTranslate(FrameworkElement element)
        => Owned.TryGetValue(element, out var owned) && owned.Translate is { } mine && IsAttached(element, mine)
            ? mine
            : null;

    /// <summary>نفس الفكرة للـScale.</summary>
    internal static ScaleTransform? OwnedScale(FrameworkElement element)
        => Owned.TryGetValue(element, out var owned) && owned.Scale is { } mine && IsAttached(element, mine)
            ? mine
            : null;

    private static bool IsAttached(FrameworkElement element, Transform transform)
    {
        if (ReferenceEquals(element.RenderTransform, transform)) return true;
        return element.RenderTransform is TransformGroup group && group.Children.Contains(transform);
    }

    /// <summary>
    /// ترانسفورم المحرك للعنصر ده — من غير ما نلمس ترانسفورم حد تاني.
    /// مالوش ترانسفورم؟ بنعمل واحد. عنده ترانسفورم مش بتاعنا (إزاحة مصمّمة)؟ بنحطه في
    /// مجموعة ونضيف بتاعنا جنبه، فقيمته الأصلية بتفضل زي ما هي.
    /// </summary>
    internal static TranslateTransform? EnsureOwnTranslate(FrameworkElement element)
    {
        if (OwnedTranslate(element) is { } mine) return mine.IsFrozen ? null : mine;

        var owned = Owned.GetValue(element, static _ => new OwnedTransforms());

        if (element.RenderTransform is null)
        {
            var fresh = new TranslateTransform();
            element.RenderTransform = fresh;
            // بنقرا اللي اتثبّت فعلاً: WPF ممكن يحتفظ بنسخة تانية من الـFreezable.
            var attached = element.RenderTransform as TranslateTransform ?? fresh;
            owned.Translate = attached;
            return attached;
        }

        if (element.RenderTransform is TransformGroup group)
        {
            if (group.IsFrozen) return null;
            var added = new TranslateTransform();
            group.Children.Add(added);
            owned.Translate = added;
            return added;
        }

        // ترانسفورم واحد مش بتاعنا (تمركز أو إزاحة مصمّمة): بنلفّه في مجموعة مع بتاعنا.
        var foreign = element.RenderTransform;
        var wrapper = new TransformGroup();
        if (!foreign.IsFrozen) element.RenderTransform = null;
        wrapper.Children.Add(foreign);
        var own = new TranslateTransform();
        wrapper.Children.Add(own);
        element.RenderTransform = wrapper;
        // نفس الحكاية: بنسجّل اللي متثبّت على العنصر مش اللي عملناه في الإيد.
        var mounted = element.RenderTransform as TransformGroup ?? wrapper;
        var mountedOwn = mounted.Children.Count > 0 && mounted.Children[^1] is TranslateTransform tail ? tail : own;
        owned.Translate = mountedOwn;
        return mountedOwn;
    }

    /// <summary>نفس فكرة EnsureOwnTranslate للـScale — ترانسفورم المحرك بس.</summary>
    internal static ScaleTransform? EnsureOwnScale(FrameworkElement element)
    {
        if (OwnedScale(element) is { } mine) return mine.IsFrozen ? null : mine;

        var owned = Owned.GetValue(element, static _ => new OwnedTransforms());

        if (element.RenderTransform is null)
        {
            var fresh = new ScaleTransform(1, 1);
            element.RenderTransformOrigin = new Point(0.5, 0.5);
            element.RenderTransform = fresh;
            var attached = element.RenderTransform as ScaleTransform ?? fresh;
            owned.Scale = attached;
            return attached;
        }

        if (element.RenderTransform is TransformGroup group)
        {
            if (group.IsFrozen) return null;
            var added = new ScaleTransform(1, 1);
            group.Children.Add(added);
            owned.Scale = added;
            return added;
        }

        var foreign = element.RenderTransform;
        var wrapper = new TransformGroup();
        if (!foreign.IsFrozen) element.RenderTransform = null;
        wrapper.Children.Add(foreign);
        var own = new ScaleTransform(1, 1);
        wrapper.Children.Add(own);
        element.RenderTransform = wrapper;
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        var mounted = element.RenderTransform as TransformGroup ?? wrapper;
        var mountedOwn = mounted.Children.Count > 0 && mounted.Children[^1] is ScaleTransform tail ? tail : own;
        owned.Scale = mountedOwn;
        return mountedOwn;
    }

    /// <summary>
    /// الـTranslateTransform بتاعنا: موجود؟ نرجعه. مجموعة (زي الشاشة)؟ بنستخدم اللي جواها.
    /// ترانسفورم متجمّد من القالب؟ بنرجّع null — ممنوع نلمسه.
    /// </summary>
    internal static TranslateTransform? EnsureTranslate(FrameworkElement element)
    {
        if (OwnedTranslate(element) is { } registered) return registered.IsFrozen ? null : registered;

        var existing = FindTranslate(element);
        if (existing is not null) return existing.IsFrozen ? null : existing;

        if (element.RenderTransform is TransformGroup group)
        {
            if (group.IsFrozen) return null;
            var added = new TranslateTransform();
            group.Children.Add(added);
            return added;
        }

        // ترانسفورم تاني (دوران/تشويه) جه من القالب: منلمسهوش خالص.
        if (element.RenderTransform is not null) return null;

        var translate = new TranslateTransform();
        element.RenderTransform = translate;
        return translate;
    }

    /// <summary>نفس فكرة EnsureTranslate للـScale (وبيظبط نقطة التكبير على المنتصف).</summary>
    internal static ScaleTransform? EnsureScale(FrameworkElement element)
    {
        var existing = FindScale(element);
        if (existing is not null) return existing.IsFrozen ? null : existing;

        if (element.RenderTransform is TransformGroup group)
        {
            if (group.IsFrozen) return null;
            var added = new ScaleTransform(1, 1);
            group.Children.Add(added);
            return added;
        }

        if (element.RenderTransform is not null) return null;

        var scale = new ScaleTransform(1, 1);
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.RenderTransform = scale;
        return scale;
    }
}

/// <summary>سبرينج واحد شغّال: قيمة + سرعة + صلابة وتخميد، وبيتكتب على العنصر كل إطار.</summary>
internal sealed class SpringAnimation
{
    public FrameworkElement Element = null!;
    public SpringProperty Property;
    public SpringProfile Profile;
    public double From;
    public double To;
    public double Value;
    public double Velocity;
    public double Stiffness;
    public double Damping;
    public double Tolerance = 0.001;
    public TimeSpan StartAt;
    public bool Done;
    public Action? OnCompleted;
    public Action<double>? Apply;

    public void Cancel()
    {
        Done = true;
        OnCompleted = null;
        SpringMotion.Remove(this);
    }
}

/// <summary>
/// حل السبرينج: x'' = -k(x - target) - c·x' بكتلة ١.
/// التكامل نصف-ضمني بخطوة ٤ms — مستقر على أي معدل إطارات، ونفس النتيجة على ٦٠ و١٤٤ هرتز.
/// </summary>
internal static class SpringSolver
{
    const double SubStepSeconds = 0.004;

    public static void Step(SpringAnimation animation, TimeSpan dt)
    {
        var remaining = dt.TotalSeconds;
        if (remaining <= 0) return;

        var value = animation.Value;
        var velocity = animation.Velocity;

        while (remaining > 0)
        {
            var step = Math.Min(SubStepSeconds, remaining);
            remaining -= step;

            var displacement = value - animation.To;
            var acceleration = (-animation.Stiffness * displacement) - (animation.Damping * velocity);
            velocity += acceleration * step;
            value += velocity * step;
        }

        animation.Value = value;
        animation.Velocity = velocity;
    }

    /// <summary>خلص؟ (قريب من الهدف بدرجة مش باينة، وسرعته بقت صفر تقريبًا)</summary>
    public static bool Settled(SpringAnimation animation)
        => Math.Abs(animation.Value - animation.To) <= animation.Tolerance
           && Math.Abs(animation.Velocity) <= animation.Tolerance * 40;

    /// <summary>مدة الوصول لـ٩٩٫٢٪ من المسافة (نفس شرط Settled) بالمللي — قياس، مش رقم مكتوب.</summary>
    public static int SettleMs(double stiffness, double damping, double from = 0, double to = 1)
    {
        var animation = new SpringAnimation
        {
            From = from,
            To = to,
            Value = from,
            Stiffness = stiffness,
            Damping = damping,
            Tolerance = Math.Max(0.0015, 0.008 * Math.Abs(to - from))
        };

        var elapsed = 0;
        while (elapsed < 2000)
        {
            Step(animation, TimeSpan.FromMilliseconds(1));
            elapsed++;
            if (Settled(animation)) return elapsed;
        }

        return elapsed;
    }

    /// <summary>أقصى تجاوز (١٫٠٤ = ٤٪) — بيتقاس من نفس التكامل.</summary>
    public static double PeakOvershoot(double stiffness, double damping, double from = 0, double to = 1)
    {
        var animation = new SpringAnimation
        {
            From = from,
            To = to,
            Value = from,
            Stiffness = stiffness,
            Damping = damping,
            Tolerance = Math.Max(0.0015, 0.008 * Math.Abs(to - from))
        };

        var peak = to;
        var elapsed = 0;
        while (elapsed < 2000)
        {
            Step(animation, TimeSpan.FromMilliseconds(1));
            elapsed++;
            if (animation.Value > peak) peak = animation.Value;
            if (Settled(animation)) break;
        }

        return Math.Abs(to - from) < 1e-9 ? 0 : (peak - to) / Math.Abs(to - from);
    }
}
