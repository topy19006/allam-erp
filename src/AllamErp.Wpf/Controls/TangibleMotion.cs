using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// لغة الحركة «ملموس» على شاشة كاملة، بثلاث خصائص مرفقة بتتكتب في XAML بس — من غير أي كود في الشاشة:
///
///   ui:TangibleMotion.Entrance="True"  على حاوية المحتوى: أبناؤها بيدخلوا بشفافية + إزاحة ١٤px،
///                                      بتتابع ٤٠ms (زي مواصفة «ملموس»)، على التحميل.
///   ui:TangibleMotion.CountUp="True"   على رقم ملخص: بيعمل عدّاد من صفر للرقم اللي في النص،
///                                      وبينتهي بالنص الأصلي بالحرف — مفيش أي تغيير في الرقم.
///   ui:TangibleMotion.Glass="True"     على سطح عائم (تفاصيل/حوار): خلفية الثيم + حد رفيع + ظل مرفوع
///                                      + كورنر الكارت، يعني سطح مفروست من غير صورة جديدة.
///
/// القواعد الملزمة:
///  • الشكل بس — مفيش أي حساب أو فلتر أو رقم بيتغيّر هنا. العدّاد بيقرا نص الرقم اللي الـViewModel
///    طلعه ويرجّعه زي ما هو في آخر فريم.
///  • «تقليل الحركة» (ويندوز أو جهاز بلا تسريع): الحالة النهائية بتتحدد فورًا، ونفس الشكل بالظبط.
///  • ميزانية الحركة: كل عنصر متحرك بياخد مكان من <see cref="Effects"/> (السقف ٤٠) ويسيبه بعد ما يخلص.
///  • مفيش محرك سبرينج جديد هنا: المدد والـeasing من ورقة الحركة المدمجة (Motion.xaml)، والاستدعاء
///    بيتغيّر لـSpringMotion (#544) في PR صغير بعد ما ينزل.
/// </summary>
public static class TangibleMotion
{
    // ===== أرقام مواصفة «ملموس» (ms / px) =====
    private const double OffsetPx = 14;
    private const int StaggerMs = 40;
    private const int MaxStaggered = 6;
    private const double FallbackDurationMs = 260;
    private const int CounterMs = 480;

    /// <summary>
    /// أقصى مدة يفضل فيها مقعد الحركة محجوز من غير Completed — شبكة أمان للأنيميشن اللي
    /// بيتلغي في نصه (BeginAnimation(null)). داخلي وقابل للحقن عشان الاختبار ما يربطش نفسه
    /// بساعة النظام ويفضلش هش على رانر مشغول.
    ///
    /// مقايضة مقصودة: على جهاز بطيء جدًا الدخول ممكن ياخد أكتر من المدة دي، فالمقعد بيتحرر
    /// والحركة لسه شغالة والميزانية بتعدّ أقل من الحقيقة. ده مقبول: الشبكة دي بتمنع القفل
    /// الدائم، ومابتضمنش دقة العد في الحالة الشاذة دي.
    /// </summary>
    internal static TimeSpan SeatLease = TimeSpan.FromMilliseconds(1200);

    /// <summary>
    /// معامل تبطيء للتصوير والاختبارات **بس**: ١ = سرعة البرنامج الطبيعية، ومفيش أي إعداد
    /// أو متغير بيئة في البرنامج بيقراه. أداة اللقطات (`AllamErp.UiSnapshot`) هي الوحيدة
    /// اللي بتحطّه ٠٫٢، عشان الكاميرا تلحق تصوّر فريمات وسط الحركة.
    /// الفريمات المبطّأة دي إثبات إن الحركة موجودة، **مش** إثبات سرعتها.
    /// </summary>
    internal static double ProofSpeedFactor { get; set; } = 1d;

    private static double Slow(double milliseconds) =>
        milliseconds * (ProofSpeedFactor <= 0d ? 1d : ProofSpeedFactor);

    // =====================================================================
    //  Entrance
    // =====================================================================
    public static readonly DependencyProperty EntranceProperty = DependencyProperty.RegisterAttached(
        "Entrance", typeof(bool), typeof(TangibleMotion), new PropertyMetadata(false, OnEntranceChanged));

    public static void SetEntrance(DependencyObject element, bool value) => element.SetValue(EntranceProperty, value);

    public static bool GetEntrance(DependencyObject element) => (bool)element.GetValue(EntranceProperty);

    private static void OnEntranceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement host) return;

        if (e.NewValue is not true)
        {
            host.Loaded -= OnEntranceLoaded;
            return;
        }

        host.Loaded -= OnEntranceLoaded;
        host.Loaded += OnEntranceLoaded;
        if (host.IsLoaded) RunEntrance(host);
    }

    private static void OnEntranceLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement host)
        {
            host.Loaded -= OnEntranceLoaded;
            RunEntrance(host);
        }
    }

    /// <summary>
    /// دخول العناصر: شفافية ٠→١ وإزاحة ١٤px→٠ لكل ابن، بتتابع ٤٠ms لحد ٦ عناصر.
    /// الحركة على Opacity وTranslateTransform بس — مفيش إعادة تخطيط، ومفيش حركة أفقية (RTL).
    /// </summary>
    private static void RunEntrance(FrameworkElement host)
    {
        var targets = Targets(host);
        if (targets.Count == 0) return;

        var animate = !Effects.ReducedMotion;
        var duration = new Duration(TimeSpan.FromMilliseconds(Slow(Number(host, "DurCard", FallbackDurationMs))));
        var ease = host.TryFindResource("EaseOut") as IEasingFunction;

        for (var index = 0; index < targets.Count; index++)
        {
            var target = targets[index];
            var slide = Slide(target);
            var delay = TimeSpan.FromMilliseconds(Slow(StaggerMs * Math.Min(index, MaxStaggered - 1)));

            if (!animate || !Effects.TryEnter())
            {
                // «تقليل الحركة» أو الميزانية اتملّت: نفس الحالة النهائية، من غير أي أنيميشن.
                target.Opacity = 1;
                if (slide is not null)
                {
                    slide.BeginAnimation(TranslateTransform.YProperty, null);
                    slide.Y = 0;
                }

                continue;
            }

            var fade = new DoubleAnimation(0, 1, duration)
            {
                BeginTime = delay,
                EasingFunction = ease,
                FillBehavior = FillBehavior.HoldEnd
            };

            var lift = new DoubleAnimation(OffsetPx, 0, duration)
            {
                BeginTime = delay,
                EasingFunction = ease,
                FillBehavior = FillBehavior.HoldEnd
            };

            // المقعد في الميزانية بيتسيب مرة واحدة: لما الحركة تخلص، أو لما العنصر يخرج
            // من الشجرة قبل ما تخلص — بدل ما المكان يفضل محجوز للأبد ويقفل حركة الشاشة كلها.
            var holder = target;
            var seat = slide;
            var released = 0;
            DispatcherTimerShim? lease = null;

            void Release()
            {
                if (Interlocked.Exchange(ref released, 1) != 0) return;

                lease?.Stop();
                holder.BeginAnimation(UIElement.OpacityProperty, null);
                holder.Opacity = 1;
                if (seat is not null)
                {
                    seat.BeginAnimation(TranslateTransform.YProperty, null);
                    seat.Y = 0;
                }

                Effects.Leave();
            }

            void OnUnloaded(object sender, RoutedEventArgs e)
            {
                holder.Unloaded -= OnUnloaded;
                Release();
            }

            fade.Completed += (_, _) => Release();
            target.Unloaded += OnUnloaded;

            // شبكة أمان: لو حد لغى الأنيميشن في نص الطريق (BeginAnimation(null) عند تنقّل
            // أو إعادة بناء)، الـCompleted عمره ما بيتنادى والمقعد كان بيفضل محجوز للأبد —
            // وبعد ٤٠ مرة حركة الشاشة كلها تقف. الإيجار ده بيرجّع المقعد في كل الأحوال.
            lease = new DispatcherTimerShim(SeatLease);
            lease.Tick(() =>
            {
                lease?.Stop();
                Release();
            });
            lease.Start();

            target.Opacity = 0;
            if (slide is not null) slide.Y = OffsetPx;
            target.BeginAnimation(UIElement.OpacityProperty, fade);
            slide?.BeginAnimation(TranslateTransform.YProperty, lift);
        }
    }

    /// <summary>
    /// العناصر اللي بتدخل. لو الحاوية ابن واحد وهو Panel (شكل الشاشات هنا: Grid ← StackPanel)،
    /// بننزل مستوى واحد عشان الحركة تبان على الأقسام مش على الصندوق كله.
    /// </summary>
    private static List<FrameworkElement> Targets(FrameworkElement host)
    {
        var children = Children(host);

        // الحاويات الملفوفة: ScrollViewer أو صندوق ابن واحد — بننزل جواه عشان الحركة تبان على
        // أقسام الشاشة، مش على الغلاف.
        for (var depth = 0; depth < 3 && children.Count == 1; depth++)
        {
            if (children[0] is Panel or ScrollViewer or ContentControl) children = Children((FrameworkElement)children[0]);
            else break;
        }

        var result = new List<FrameworkElement>();
        foreach (var child in children)
        {
            if (child is not FrameworkElement element) continue;
            if (element.Visibility == Visibility.Collapsed) continue;
            result.Add(element);
            if (result.Count >= MaxStaggered) break;
        }

        return result;
    }

    private static List<UIElement> Children(FrameworkElement host) => host switch
    {
        Panel panel => new List<UIElement>(panel.Children.Cast<UIElement>()),
        ScrollViewer { Content: UIElement scrolled } => new List<UIElement> { scrolled },
        ContentControl { Content: UIElement single } => new List<UIElement> { single },
        _ => new List<UIElement>()
    };

    /// <summary>
    /// إزاحة رأسية للعنصر. لو عنده ترانسفورم أصلًا (تكبير مثلًا) بنحطها في TransformGroup
    /// جانبها من غير ما نلمس الأصل — والترانسفورم المجمّدة بتفضل زي ما هي.
    /// </summary>
    private static TranslateTransform? Slide(FrameworkElement element)
    {
        if (element.RenderTransform is TranslateTransform existing && !existing.IsFrozen) return existing;

        if (element.RenderTransform is null || element.RenderTransform.Value.IsIdentity)
        {
            var fresh = new TranslateTransform();
            element.RenderTransform = fresh;
            return fresh;
        }

        var group = new TransformGroup();
        group.Children.Add(element.RenderTransform);
        var slide = new TranslateTransform();
        group.Children.Add(slide);
        element.RenderTransform = group;
        return slide;
    }

    // =====================================================================
    //  CountUp
    // =====================================================================
    public static readonly DependencyProperty CountUpProperty = DependencyProperty.RegisterAttached(
        "CountUp", typeof(bool), typeof(TangibleMotion), new PropertyMetadata(false, OnCountUpChanged));

    public static void SetCountUp(DependencyObject element, bool value) => element.SetValue(CountUpProperty, value);

    public static bool GetCountUp(DependencyObject element) => (bool)element.GetValue(CountUpProperty);

    private static readonly DependencyProperty CounterStateProperty = DependencyProperty.RegisterAttached(
        "CounterState", typeof(CounterState), typeof(TangibleMotion), new PropertyMetadata(null));

    private static readonly DependencyPropertyDescriptor TextDescriptor =
        DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock));

    private sealed class CounterState
    {
        public bool Done;
        public bool Animating;

        /// <summary>بيوقف العدّاد الشغّال ويسيب مكان الميزانية — آمن يتنادى أكتر من مرة.</summary>
        public Action? Stop;
    }

    private static void OnCountUpChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock text) return;

        var state = (CounterState?)text.GetValue(CounterStateProperty);
        if (e.NewValue is not true)
        {
            if (state is not null) TextDescriptor.RemoveValueChanged(text, OnTextChanged);
            return;
        }

        if (state is null)
        {
            state = new CounterState();
            text.SetValue(CounterStateProperty, state);
            TextDescriptor.AddValueChanged(text, OnTextChanged);
            text.Unloaded += OnCountUpUnloaded;
        }

        // الرقم بيوصل بعد التحميل (البيانات async)، فالعدّاد بيبدأ أول ما أول نص رقمي يظهر.
        if (text.IsLoaded) Start(text, state);
    }

    private static void OnTextChanged(object? sender, EventArgs e)
    {
        if (sender is not TextBlock text) return;
        if (text.GetValue(CounterStateProperty) is not CounterState state) return;

        // النص اتغيّر والعدّاد لسه بيلف (البيانات وصلت تاني): الرقم الجديد هو الحقيقة،
        // فالعدّاد بيقف فورًا ويسيب النص اللي وصل — قبل كده كان بيكتب فوقه الرقم القديم
        // في آخر فريم، فالشاشة كانت بتقف على رقم مش بتاعها.
        if (state.Animating) state.Stop?.Invoke();

        if (state.Done) return;

        if (text.IsLoaded) Start(text, state);
    }

    /// <summary>الخروج من الشجرة في نص اللف بيوقف العدّاد ويسيب مكان الميزانية.</summary>
    private static void OnCountUpUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is TextBlock text && text.GetValue(CounterStateProperty) is CounterState state)
            state.Stop?.Invoke();
    }

    private static void Start(TextBlock text, CounterState state)
    {
        var original = text.Text;
        if (string.IsNullOrWhiteSpace(original) || original.Length > 40) return;
        if (!NumberText.TryParse(original, out var number)) return;
        if (Math.Abs(number.Value) < 1) return;

        state.Done = true;

        if (Effects.ReducedMotion || !Effects.TryEnter())
        {
            text.SetCurrentValue(TextBlock.TextProperty, original);
            return;
        }

        state.Animating = true;

        const int steps = 24;
        var tick = 0;
        var timer = new DispatcherTimerShim(TimeSpan.FromMilliseconds(Slow(CounterMs) / steps));
        var finished = false;

        void Finish()
        {
            if (finished) return;
            finished = true;
            state.Animating = false;
            state.Stop = null;
            timer.Stop();
            Effects.Leave();
        }

        state.Stop = Finish;

        timer.Tick(() =>
        {
            tick++;
            var progress = Math.Min(1d, tick / (double)steps);
            // نفس تباطؤ العدّاد في Counter.cs (١-(١-ت)³) عشان لغة العدّادات واحدة في البرنامج.
            var eased = 1 - Math.Pow(1 - progress, 3);

            if (progress < 1d)
            {
                text.SetCurrentValue(TextBlock.TextProperty, number.Render(number.Value * eased));
                return;
            }

            // آخر فريم: النص الأصلي بالحرف — الرقم اللي الـViewModel طلعه، مش حساب جديد.
            text.SetCurrentValue(TextBlock.TextProperty, original);
            Finish();
        });
        timer.Start();
    }

    // =====================================================================
    //  Glass
    // =====================================================================
    public static readonly DependencyProperty GlassProperty = DependencyProperty.RegisterAttached(
        "Glass", typeof(bool), typeof(TangibleMotion), new PropertyMetadata(false, OnGlassChanged));

    public static void SetGlass(DependencyObject element, bool value) => element.SetValue(GlassProperty, value);

    public static bool GetGlass(DependencyObject element) => (bool)element.GetValue(GlassProperty);

    private static void OnGlassChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Border border || e.NewValue is not true) return;

        // الأسطح العائمة بتاخد نفس توكنز الثيم — فبتتقلب مع الوضع الليلي لوحدها.
        border.SetResourceReference(Border.BackgroundProperty, "CardBrush");
        border.SetResourceReference(Border.BorderBrushProperty, "BorderBrushSoft");
        border.BorderThickness = new Thickness(1);

        if (border.CornerRadius.TopLeft < 1)
        {
            if (border.TryFindResource("CardRadius") is CornerRadius radius) border.CornerRadius = radius;
        }

        if (border.Effect is null)
        {
            border.Effect = border.TryFindResource("RaisedShadow") as System.Windows.Media.Effects.Effect;
        }
    }

    // =====================================================================
    //  أدوات صغيرة
    // =====================================================================
    private static double Number(FrameworkElement host, string key, double fallback)
    {
        if (host.TryFindResource(key) is Duration duration) return duration.TimeSpan.TotalMilliseconds;
        return fallback;
    }

    /// <summary>
    /// مؤقّت الفريمات: غلاف صغير حوالين DispatcherTimer عشان العدّاد مايحتاجش using إضافي في الشاشات.
    /// </summary>
    private sealed class DispatcherTimerShim
    {
        private readonly System.Windows.Threading.DispatcherTimer _timer;

        public DispatcherTimerShim(TimeSpan interval)
        {
            _timer = new System.Windows.Threading.DispatcherTimer { Interval = interval };
        }

        public void Tick(Action action) => _timer.Tick += (_, _) => action();

        public void Start() => _timer.Start();

        public void Stop() => _timer.Stop();
    }

    /// <summary>
    /// نص رقمي بيتحفظ زي ما هو: البادئة واللاحقة (عملة، نسبة، مسافة) ونوع الأرقام
    /// (عربية/لاتينية) وفواصل الآلاف والعشريات كلها بتتقرا من النص نفسه وبتترجع بنفس الشكل.
    /// </summary>
    private readonly struct NumberText
    {
        private readonly string _prefix;
        private readonly string _suffix;
        private readonly int _decimals;
        private readonly char _group;
        private readonly bool _arabic;

        public double Value { get; }

        private NumberText(string prefix, string suffix, double value, int decimals, char group, bool arabic)
        {
            _prefix = prefix;
            _suffix = suffix;
            Value = value;
            _decimals = decimals;
            _group = group;
            _arabic = arabic;
        }

        public static bool TryParse(string text, out NumberText parsed)
        {
            parsed = default;

            var first = -1;
            var last = -1;
            for (var i = 0; i < text.Length; i++)
            {
                if (!IsDigit(text[i])) continue;
                if (first < 0) first = i;
                last = i;
            }

            if (first < 0) return false;

            var body = text.Substring(first, last - first + 1);
            var prefix = text.Substring(0, first);
            var suffix = text.Substring(last + 1);

            // سالب: العلامة قبل الرقم (عربية أو لاتينية) — بتفضل في البادئة زي ما المستخدم شايفها.
            var negative = false;
            if (prefix.EndsWith("-", StringComparison.Ordinal) || prefix.EndsWith("\u2212", StringComparison.Ordinal))
            {
                negative = true;
                prefix = prefix.Substring(0, prefix.Length - 1);
            }

            var group = '\0';
            var decimals = 0;
            var value = 0d;
            var scale = 1d;
            var afterDecimal = false;
            var digits = 0;

            foreach (var ch in body)
            {
                if (IsDigit(ch))
                {
                    var digit = DigitValue(ch);
                    if (afterDecimal)
                    {
                        scale /= 10d;
                        value += digit * scale;
                        decimals++;
                    }
                    else
                    {
                        value = value * 10d + digit;
                    }

                    digits++;
                    continue;
                }

                if (ch == '.' || ch == '\u066B')
                {
                    if (afterDecimal) return false;
                    afterDecimal = true;
                    continue;
                }

                if (ch == ',' || ch == '\u066C' || ch == ' ' || ch == '\u00A0')
                {
                    if (!afterDecimal && group == '\0') group = ch;
                    continue;
                }

                return false;
            }

            if (digits == 0) return false;

            parsed = new NumberText(prefix, suffix, negative ? -value : value, decimals, group,
                text[first] >= '\u0660' && text[first] <= '\u0669');
            return true;
        }

        public string Render(double value)
        {
            var absolute = Math.Abs(value);
            var rounded = Math.Round(absolute, _decimals, MidpointRounding.AwayFromZero);

            var digits = rounded.ToString("F" + _decimals.ToString(CultureInfo.InvariantCulture),
                CultureInfo.InvariantCulture);

            var dot = digits.IndexOf('.');
            var whole = dot < 0 ? digits : digits.Substring(0, dot);
            var fraction = dot < 0 ? string.Empty : digits.Substring(dot + 1);

            if (_group != '\0' && whole.Length > 3)
            {
                var builder = new StringBuilder();
                for (var i = 0; i < whole.Length; i++)
                {
                    if (i > 0 && (whole.Length - i) % 3 == 0) builder.Append(_group);
                    builder.Append(whole[i]);
                }

                whole = builder.ToString();
            }

            var sign = value < 0 ? "-" : string.Empty;
            var text = sign + whole + (fraction.Length > 0 ? "." + fraction : string.Empty);
            return _prefix + (_arabic ? ToArabic(text) : text) + _suffix;
        }

        private static string ToArabic(string text)
        {
            var builder = new StringBuilder(text.Length);
            foreach (var ch in text)
            {
                if (ch >= '0' && ch <= '9') builder.Append((char)('\u0660' + (ch - '0')));
                else if (ch == '.') builder.Append('\u066B');
                else if (ch == ',') builder.Append('\u066C');
                else if (ch == '-') builder.Append('\u2212');
                else builder.Append(ch);
            }

            return builder.ToString();
        }

        private static bool IsDigit(char ch) =>
            (ch >= '0' && ch <= '9') || (ch >= '\u0660' && ch <= '\u0669') || (ch >= '\u06F0' && ch <= '\u06F9');

        private static int DigitValue(char ch) => ch switch
        {
            >= '0' and <= '9' => ch - '0',
            >= '\u0660' and <= '\u0669' => ch - '\u0660',
            _ => ch - '\u06F0'
        };
    }
}
