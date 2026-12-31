using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using AllamErp.Wpf.Theme;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// عدّاد أرقام زي مكتبة NumberFlow: الرقم بيتحرك من قيمته القديمة للجديدة بدل ما يقفز،
/// وكل خانة رقم بتلف لرقمها الجديد لوحدها (roll) جوه نافذة مقصوصة.
///
/// الشكل: النص بيتقسم خانات — كل رقم بيتعرض في عمود رأسي فيه ٠..٩ والعمود بيتزح
/// بـTranslateTransform لحد الرقم المطلوب. الفواصل (٬ و٫ والإشارة والأقواس) خانات ثابتة
/// مبتتحركش. مفيش أي حركة على Width ولا Margin ولا FontSize — ترانسفورم وشفافية بس،
/// وده اللي بيخلّي الحركة على الـcompositor من غير إعادة تخطيط.
///
/// الحركة: سبرينج A من ورقة الحركة (stiffness 520 / damping 38 ≈ 260ms، بدون تجاوز).
/// لو «تقليل الحركة» مفعّل في ويندوز أو الجهاز بطيء، بترجع لمدد v6 (140ms، EaseOut)
/// من غير أي تغيير في الشكل — نفس الخانات بتلف، بس بسرعة أقدم.
///
/// التنسيق: الأرقام لاتينية دايماً (InvariantCulture) بفواصل آلاف وخانتين عشريتين
/// حسب <see cref="Format"/>، والنص الرقمي بيتعرض LTR جوه أي شاشة عربية — نفس قاعدة
/// ArFormat.Isolate في باقي البرنامج. أي نص مش رقمي (زي «—» أو «3 موظفين») بيتعرض
/// كـTextBlock عادي بالاتجاه العربي، بدون أي لف.
/// </summary>
public sealed class AnimatedNumber : Panel
{
    /// <summary>أقصى عدد خانات بتتحرك في نفس اللحظة على مستوى البرنامج كله.</summary>
    public const int DefaultMaxLiveCells = 40;

    /// <summary>أرقام السبرينج A — نفس أرقام ورقة الحركة.</summary>
    public const double SpringStiffness = 520;
    public const double SpringDamping = 38;

    /// <summary>مدد v6 اللي بنرجع لها مع تقليل الحركة (DurBase / DurFast من Motion.xaml).</summary>
    public const int ReducedRollMs = 140;
    public const int ReducedFadeMs = 90;

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(decimal), typeof(AnimatedNumber),
        new FrameworkPropertyMetadata(0m, FrameworkPropertyMetadataOptions.AffectsMeasure, OnSourceChanged));

    /// <summary>نص جاهز من الـViewModel (بيتغلّب على Value لو مش null).</summary>
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(AnimatedNumber),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure, OnSourceChanged));

    public static readonly DependencyProperty FormatProperty = DependencyProperty.Register(
        nameof(Format), typeof(string), typeof(AnimatedNumber),
        new FrameworkPropertyMetadata("N0", FrameworkPropertyMetadataOptions.AffectsMeasure, OnSourceChanged));

    /// <summary>السالب بين قوسين زي MoneyFormat («(8,352.50)») بدل علامة ناقص.</summary>
    public static readonly DependencyProperty ParenthesesForNegativeProperty = DependencyProperty.Register(
        nameof(ParenthesesForNegative), typeof(bool), typeof(AnimatedNumber),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsMeasure, OnSourceChanged));

    /// <summary>أول قيمة بتظهر بتلف من صفر (زي Counter القديم) — مقفولة في الاختبارات.</summary>
    public static readonly DependencyProperty AnimateOnLoadProperty = DependencyProperty.Register(
        nameof(AnimateOnLoad), typeof(bool), typeof(AnimatedNumber), new PropertyMetadata(true));

    /// <summary>مكان الأرقام جوه العرض المتاح: يمين (افتراضي) أو شمال أو نص.</summary>
    public static readonly DependencyProperty HorizontalContentAlignmentProperty = DependencyProperty.Register(
        nameof(HorizontalContentAlignment), typeof(HorizontalAlignment), typeof(AnimatedNumber),
        new FrameworkPropertyMetadata(HorizontalAlignment.Right, FrameworkPropertyMetadataOptions.AffectsArrange));

    private readonly List<Cell> _cells = new();
    private readonly List<NumberTrack> _tracks = new();

    private TextBlock? _fallback;
    private string? _targetText;
    private string? _builtText;
    private BuildMode _buildMode = BuildMode.Instant;
    private double _cellHeight = 16;
    private double _cellWidth = 8;
    private readonly List<Rect> _arranged = new();

    public AnimatedNumber()
    {
        // الأرقام بتترتب من الشمال لليمين دايماً: الـFlowDirection الموروث RTL بيقلب
        // ترتيب الأبناء في WPF، فـ«486,940» كانت هتتقرا «049,684». التثبيت هنا محلي
        // ومش بيأثر على اتجاه النص البديل (بياخد RTL بنفسه).
        FlowDirection = FlowDirection.LeftToRight;

        // خروج العنصر من الشجرة بيقفل حركته: مفيش تِك بيفضل شغّال على عنصر مش معروض.
        Unloaded += (_, _) => CancelTracks();
    }

    /// <summary>الحركة خلصت (أو اتلغت) — الاختبارات بتستناه بدل ما تلف على مؤقت.</summary>
    public event EventHandler? Settled;

    public decimal Value
    {
        get => (decimal)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public string? Text
    {
        get => (string?)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string Format
    {
        get => (string)GetValue(FormatProperty);
        set => SetValue(FormatProperty, value);
    }

    public bool ParenthesesForNegative
    {
        get => (bool)GetValue(ParenthesesForNegativeProperty);
        set => SetValue(ParenthesesForNegativeProperty, value);
    }

    public bool AnimateOnLoad
    {
        get => (bool)GetValue(AnimateOnLoadProperty);
        set => SetValue(AnimateOnLoadProperty, value);
    }

    public HorizontalAlignment HorizontalContentAlignment
    {
        get => (HorizontalAlignment)GetValue(HorizontalContentAlignmentProperty);
        set => SetValue(HorizontalContentAlignmentProperty, value);
    }

    /// <summary>النص اللي العدّاد رايح عليه (بعد التنسيق).</summary>
    public string CurrentText => _targetText ?? string.Empty;

    public int DigitCellCount => _cells.Count(cell => cell.IsDigit);

    /// <summary>مكان كل خانة رقم بوحدة «خانة» (0..9) — نص الخانة الحالي أثناء الحركة.</summary>
    public IReadOnlyList<double> DigitPositions => _cells.Where(cell => cell.IsDigit).Select(cell => cell.Position).ToList();

    public bool IsAnimating => _tracks.Count > 0;

    /// <summary>مواضع الخانات بعد التخطيط (اختبار الترتيب من الشمال لليمين).</summary>
    internal IReadOnlyList<Rect> ArrangedCells => _arranged;

    // ===== مفاتيح الفحص =====

    /// <summary>سقف الخانات المتحركة في اللحظة (ورقة الحركة: 40).</summary>
    public static int MaxLiveCells { get; set; } = DefaultMaxLiveCells;

    /// <summary>تجبر مسار الحركة المخفّضة (مدد v6) في الاختبارات.</summary>
    public static bool? ForceReducedMotion { get; set; }

    /// <summary>
    /// الاختبار بيدوّر التِك بنفسه بدل مؤقت الـDispatcher. لكل ثريد قيمته:
    /// اختبار بيدوّر الحركة بنفسه مايوقفش مؤقت شاشة بتترسم في اختبار تاني على ثريد موازي.
    /// </summary>
    [ThreadStatic] private static bool _manualTicking;

    internal static bool ManualTicking
    {
        get => _manualTicking;
        set => _manualTicking = value;
    }

    internal static int LiveTrackCount => NumberSpring.LiveCount;

    /// <summary>خطوة حركة واحدة بخطوة زمن معروفة — الاختبار بيدوّرها بدل المؤقت.</summary>
    internal static int StepForTests(double milliseconds) => NumberSpring.StepForTests(milliseconds);

    /// <summary>الحركة المخفّضة: إعدادات ويندوز أو جهاز بطيء (قلبين أو أقل).</summary>
    internal static bool ReducedMotion =>
        ForceReducedMotion ?? (!ThemeService.AnimationsEnabled || Environment.ProcessorCount <= 2);

    // ===== التنسيق =====

    /// <summary>
    /// رقم كنص العرض: لاتيني دايماً، فواصل آلاف، والسالب بين قوسين لو مطلوب.
    /// القيمة اللي بتتقرب لصفر مابتتعرضش كسالب («(0.00)» ممنوعة).
    /// </summary>
    public static string FormatValue(decimal value, string? format, bool parentheses)
    {
        var pattern = string.IsNullOrWhiteSpace(format) ? "N0" : format!;
        var decimals = DecimalsOf(pattern);
        var rounded = Math.Round(value, decimals, MidpointRounding.AwayFromZero);
        if (rounded == 0m) rounded = 0m;

        if (parentheses && rounded < 0m)
            return "(" + Math.Abs(rounded).ToString(pattern, CultureInfo.InvariantCulture) + ")";

        return rounded.ToString(pattern, CultureInfo.InvariantCulture);
    }

    /// <summary>عدد المنازل العشرية في نمط تنسيق («N2» → 2، «#,##0.###» → 3، «N0» → 0).</summary>
    internal static int DecimalsOf(string pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern)) return 0;

        var trimmed = pattern.Trim();

        // تنسيق قياسي (N2 / F1 / C0 …): المنازل هي الرقم اللي بعد الحرف، والحرف لوحده
        // بياخد الافتراضي بتاعه. من غير الحالة دي «N2» كانت بتتقري صفر منازل،
        // فالقيمة كانت بتتقرب لجنيه كامل قبل العرض.
        if (char.IsLetter(trimmed[0]))
        {
            if (trimmed.Length > 1 && int.TryParse(trimmed[1..], out var standard)) return standard;
            return char.ToUpperInvariant(trimmed[0]) switch
            {
                'N' or 'F' or 'C' or 'P' => 2,
                'E' => 6,
                _ => 0
            };
        }

        var dot = pattern.IndexOf('.');
        if (dot < 0) return 0;

        var decimals = 0;
        for (var i = dot + 1; i < pattern.Length; i++)
        {
            var ch = pattern[i];
            if (ch is '0' or '#') decimals++;
            else break;
        }

        return decimals;
    }

    /// <summary>النص كله أرقام وعلامات رقم (فواصل/إشارة/أقواس/نسبة) — يستحق اللف بالخانات.</summary>
    internal static bool IsNumericText(string text)
    {
        if (text.Length == 0) return false;

        foreach (var ch in text)
        {
            if (char.IsAsciiDigit(ch)) continue;
            if (ch is ',' or '.' or '-' or '+' or '(' or ')' or '%' or ' ' or '\u00A0' or '\u202A' or '\u202C') continue;
            return false;
        }

        return true;
    }

    // ===== دورة الحياة =====

    private static void OnSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((AnimatedNumber)d).Apply();

    private void Apply()
    {
        var text = Text ?? FormatValue(Value, Format, ParenthesesForNegative);
        ApplyText(text);
    }

    private void ApplyText(string text)
    {
        if (string.Equals(text, _targetText, StringComparison.Ordinal)) return;

        var previous = _targetText;
        _targetText = text;

        // أول نص: العنصر بيتقيس بعد كده، فالبناء (ومعاه الحركة) بيحصل في MeasureOverride
        // عشان الخط يكون اتحل من الأب (كارت الـKPI بيحدد 34px مثلاً).
        if (_builtText is null || previous is null)
        {
            _buildMode = _builtText is null && AnimateOnLoad ? BuildMode.FromZero : BuildMode.Fade;
            InvalidateMeasure();
            return;
        }

        if (SameShape(previous, text))
        {
            RollDigits(text);
            return;
        }

        // عدد الأرقام أو مواضع الفواصل اتغيّر (999 ← 1,000): مفيش خانة بتقابل خانة،
        // فبنعيد البناء وندخل بتلاشي بدل ما نلف أرقام مش بتاعت بعض.
        _buildMode = BuildMode.Fade;
        InvalidateMeasure();
    }

    private static bool SameShape(string previous, string next)
    {
        if (previous.Length != next.Length) return false;
        if (!IsNumericText(previous) || !IsNumericText(next)) return false;

        for (var i = 0; i < previous.Length; i++)
        {
            var a = previous[i];
            var b = next[i];
            if (char.IsAsciiDigit(a) && char.IsAsciiDigit(b)) continue;
            if (a != b) return false;
        }

        return true;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (!string.Equals(_builtText, _targetText, StringComparison.Ordinal)) Build(_targetText ?? string.Empty);

        if (_fallback is not null)
        {
            _fallback.Measure(availableSize);
            return _fallback.DesiredSize;
        }

        var width = 0d;
        var height = 0d;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            width += child.DesiredSize.Width;
            height = Math.Max(height, child.DesiredSize.Height);
        }

        return new Size(width, Math.Max(height, _cellHeight));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (_fallback is not null)
        {
            _fallback.Arrange(new Rect(0, 0, finalSize.Width, finalSize.Height));
            return finalSize;
        }

        var total = 0d;
        foreach (UIElement child in InternalChildren) total += child.DesiredSize.Width;

        var start = HorizontalContentAlignment switch
        {
            HorizontalAlignment.Left => 0d,
            HorizontalAlignment.Center => (finalSize.Width - total) / 2,
            _ => finalSize.Width - total
        };
        if (start < 0) start = 0;

        var y = Math.Max(0, (finalSize.Height - _cellHeight) / 2);
        var x = start;
        _arranged.Clear();
        foreach (UIElement child in InternalChildren)
        {
            var width = child.DesiredSize.Width;
            var rect = new Rect(x, y, width, _cellHeight);
            child.Arrange(rect);
            _arranged.Add(rect);
            x += width;
        }

        return finalSize;
    }

    // ===== البناء =====

    private void Build(string text)
    {
        CancelTracks();
        InternalChildren.Clear();
        _cells.Clear();
        _fallback = null;
        _builtText = text;

        var mode = _buildMode;
        _buildMode = BuildMode.Instant;

        if (!IsNumericText(text))
        {
            BuildFallback(text, mode == BuildMode.Fade || mode == BuildMode.FromZero);
            return;
        }

        var metrics = MeasureMetrics();
        _cellHeight = metrics.Height;
        _cellWidth = metrics.Width;

        var fromZero = mode == BuildMode.FromZero;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (char.IsAsciiDigit(ch)) AddDigitCell(ch - '0', fromZero);
            else AddStaticCell(ch);
        }

        if (mode == BuildMode.Fade)
        {
            Opacity = 0;
            StartTrack(0, 1, ReducedMotion ? ReducedFadeMs : 0, value => Opacity = value);
        }
        else
        {
            Opacity = 1;
        }
    }

    private void BuildFallback(string text, bool fade)
    {
        var block = new TextBlock
        {
            Text = text,
            FlowDirection = FlowDirection.RightToLeft,
            TextAlignment = TextAlignment.Right,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = EffectiveFontFamily(),
            FontSize = EffectiveFontSize(),
            FontWeight = EffectiveFontWeight(),
            FontStyle = EffectiveFontStyle(),
            IsHitTestVisible = false
        };
        _fallback = block;
        InternalChildren.Add(block);

        if (fade)
        {
            Opacity = 0;
            StartTrack(0, 1, ReducedMotion ? ReducedFadeMs : 0, value => Opacity = value);
        }
        else
        {
            Opacity = 1;
        }
    }

    private void AddDigitCell(int digit, bool fromZero)
    {
        var strip = new TextBlock
        {
            Text = "0\n1\n2\n3\n4\n5\n6\n7\n8\n9",
            FontFamily = EffectiveFontFamily(),
            FontSize = EffectiveFontSize(),
            FontWeight = EffectiveFontWeight(),
            FontStyle = EffectiveFontStyle(),
            LineHeight = _cellHeight,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.NoWrap,
            Width = _cellWidth,
            IsHitTestVisible = false
        };
        Typography.SetNumeralAlignment(strip, FontNumeralAlignment.Tabular);

        var shift = new TranslateTransform();
        strip.RenderTransform = shift;

        var host = new Border
        {
            Width = _cellWidth,
            Height = _cellHeight,
            ClipToBounds = true,
            Child = strip
        };

        var cell = new Cell { Element = host, Shift = shift, IsDigit = true, Position = fromZero ? 0 : digit };
        shift.Y = -cell.Position * _cellHeight;
        _cells.Add(cell);
        InternalChildren.Add(host);

        if (fromZero) Roll(cell, digit);
    }

    private void AddStaticCell(char ch)
    {
        var block = new TextBlock
        {
            Text = ch.ToString(),
            FontFamily = EffectiveFontFamily(),
            FontSize = EffectiveFontSize(),
            FontWeight = EffectiveFontWeight(),
            FontStyle = EffectiveFontStyle(),
            LineHeight = _cellHeight,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            TextAlignment = TextAlignment.Center,
            IsHitTestVisible = false
        };
        Typography.SetNumeralAlignment(block, FontNumeralAlignment.Tabular);

        var cell = new Cell { Element = block, IsDigit = false };
        _cells.Add(cell);
        InternalChildren.Add(block);
    }

    private void RollDigits(string text)
    {
        // الخانات بترتيب النص واحد لواحد (SameShape ضمنت ده)، فمؤشر الخانة = مؤشر الحرف.
        for (var i = 0; i < _cells.Count && i < text.Length; i++)
        {
            var cell = _cells[i];
            if (!cell.IsDigit) continue;
            Roll(cell, text[i] - '0');
        }
    }

    /// <summary>لف خانة واحدة لرقمها الجديد — ولا حركة لو الرقم هو هو.</summary>
    private void Roll(Cell cell, int digit)
    {
        if (Math.Abs(cell.Position - digit) < 0.0001)
        {
            SetPosition(cell, digit);
            return;
        }

        // سقف الخانات المتحركة: اللي مالوش مكان بيتنقل فورًا (الشكل نفسه، من غير حركة).
        if (NumberSpring.LiveCount >= MaxLiveCells)
        {
            SetPosition(cell, digit);
            return;
        }

        Cancel(cell);
        var from = cell.Position;
        cell.Track = StartTrack(from, digit, ReducedMotion ? ReducedRollMs : 0, value =>
        {
            cell.Position = value;
            if (cell.Shift is not null) cell.Shift.Y = -value * _cellHeight;
        }, () => cell.Track = null);
    }

    private void SetPosition(Cell cell, double position)
    {
        Cancel(cell);
        cell.Position = position;
        if (cell.Shift is not null) cell.Shift.Y = -position * _cellHeight;
    }

    private NumberTrack StartTrack(double from, double to, int durationMs, Action<double> apply, Action? done = null)
    {
        var track = new NumberTrack
        {
            From = from,
            To = to,
            Position = from,
            DurationMs = durationMs,
            Epsilon = Math.Max(0.5 / Math.Max(1d, _cellHeight), 0.002),
            Apply = apply
        };

        track.Done = () =>
        {
            done?.Invoke();
            _tracks.Remove(track);
            if (_tracks.Count == 0) Settled?.Invoke(this, EventArgs.Empty);
        };

        track.Apply(track.Position);
        _tracks.Add(track);
        NumberSpring.Run(track);
        return track;
    }

    private void Cancel(Cell cell)
    {
        if (cell.Track is null) return;
        NumberSpring.Cancel(cell.Track);
        _tracks.Remove(cell.Track);
        cell.Track = null;
    }

    private void CancelTracks()
    {
        foreach (var track in _tracks.ToList()) NumberSpring.Cancel(track);
        _tracks.Clear();
        foreach (var cell in _cells) cell.Track = null;
        BeginAnimation(OpacityProperty, null);
        Opacity = 1;
    }

    // ===== الخطوط =====

    private FontFamily EffectiveFontFamily() => TextElement.GetFontFamily(this);

    private double EffectiveFontSize()
    {
        var size = TextElement.GetFontSize(this);
        return size > 0 ? size : 12d;
    }

    private FontWeight EffectiveFontWeight() => TextElement.GetFontWeight(this);

    private FontStyle EffectiveFontStyle() => TextElement.GetFontStyle(this);

    private (double Width, double Height) MeasureMetrics()
    {
        var height = 0d;
        var width = 0d;

        for (var digit = 0; digit <= 9; digit++)
        {
            var probe = new TextBlock
            {
                Text = digit.ToString(CultureInfo.InvariantCulture),
                FontFamily = EffectiveFontFamily(),
                FontSize = EffectiveFontSize(),
                FontWeight = EffectiveFontWeight(),
                FontStyle = EffectiveFontStyle()
            };
            Typography.SetNumeralAlignment(probe, FontNumeralAlignment.Tabular);
            probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            height = Math.Max(height, probe.DesiredSize.Height);
            width = Math.Max(width, probe.DesiredSize.Width);
        }

        // الخانة مربعة القدر مش مربعة الشكل: العرض بيسع أعرض رقم، والارتفاع سطر واحد.
        return (Math.Ceiling(width) + 0.5, Math.Ceiling(height));
    }

    private enum BuildMode
    {
        Instant,
        FromZero,
        Fade
    }

    private sealed class Cell
    {
        public FrameworkElement Element { get; init; } = null!;
        public TranslateTransform? Shift { get; init; }
        public bool IsDigit { get; init; }
        public double Position { get; set; }
        public NumberTrack? Track { get; set; }
    }
}

/// <summary>
/// مسار حركة واحد: قيمة من <see cref="From"/> لـ<see cref="To"/>، إما بسبرينج
/// (DurationMs = 0) أو بمدة ثابتة مع EaseOut (مسار تقليل الحركة).
/// </summary>
internal sealed class NumberTrack
{
    public double From { get; init; }
    public double To { get; init; }
    public double Position { get; set; }
    public double Velocity { get; set; }
    public int DurationMs { get; init; }
    public double ElapsedMs { get; set; }
    public bool AllowOvershoot { get; init; }

    /// <summary>مسافة التوقف: ٠٫٥px محوّلة لوحدة الخانة (بيحددها العنصر اللي بيلف).</summary>
    public double Epsilon { get; init; } = 0.01;
    public Action<double> Apply { get; init; } = _ => { };
    public Action? Done { get; set; }
    public bool Finished { get; set; }

    /// <summary>مضخة الثريد اللي بتدير التِك (لكل Dispatcher مؤقتها وتِكاتها).</summary>
    internal NumberSpring.Pump? Owner { get; set; }
}

/// <summary>
/// محرك السبرينج المشترك للعدّادات: مؤقت واحد لكل التِكات الشغّالة (مش مؤقت لكل خانة)،
/// وكل خانة بتتحسب بالتكامل المباشر: a = -k(x - target) - c·v.
///
/// سبرينج A (k=520, c=38): ζ ≈ 0.83 — بيوصل في ≈260ms من غير تجاوز (بنقصّه عند الهدف).
/// </summary>
internal static class NumberSpring
{
    /// <summary>
    /// تِكات كل ثريد (Dispatcher) لوحده. التِك بيمسك عنصر واجهة مملوك لثريد واحد،
    /// فمؤقت ثريد تاني مايقدرش يحرّكه: قبل كده كان فيه مؤقت واحد لكل البرنامج،
    /// وأول ثريد يعمله هو اللي كان بيحرّك تِكات كل الثريدات — وده كان بيرمي
    /// InvalidOperationException في اختبارات الشاشات (كل شاشة بتفتح على ثريد STA جديد).
    /// </summary>
    internal sealed class Pump
    {
        public readonly List<NumberTrack> Tracks = new();
        public DispatcherTimer? Timer;
        public Stopwatch? Clock;
        public double LastMs;
    }

    private static readonly ConditionalWeakTable<Dispatcher, Pump> Pumps = new();

    /// <summary>
    /// عدد الخانات المتحركة على ثريد الواجهة الحالي. السقف (٤٠) بيخص الـUI thread الواحد:
    /// العدّاد اللي في اختبار على ثريد تاني مش بينافس شاشة بتترسم على ثريدها.
    /// </summary>
    internal static int LiveCount => Current.Tracks.Count;

    private static Pump Current => Pumps.GetValue(Dispatcher.CurrentDispatcher, _ => new Pump());

    internal static void Run(NumberTrack track)
    {
        var pump = Current;
        track.Owner = pump;
        track.Finished = false;
        pump.Tracks.Add(track);

        if (AnimatedNumber.ManualTicking) return;
        EnsureTimer(pump);
    }

    internal static void Cancel(NumberTrack track)
    {
        if (track.Finished) return;
        track.Finished = true;

        var pump = track.Owner;
        if (pump is not null && pump.Tracks.Remove(track) && pump.Tracks.Count == 0) StopTimer(pump);
    }

    /// <summary>خطوة واحدة لكل تِكات الثريد الحالي — الاختبار بيدوّرها بنفسه.</summary>
    internal static int StepForTests(double milliseconds)
    {
        var pump = Current;
        var finished = 0;
        for (var i = pump.Tracks.Count - 1; i >= 0; i--)
        {
            var track = pump.Tracks[i];
            if (!Step(track, milliseconds / 1000d)) continue;

            pump.Tracks.RemoveAt(i);
            track.Finished = true;
            track.Done?.Invoke();
            finished++;
        }

        return finished;
    }

    private static void EnsureTimer(Pump pump)
    {
        if (pump.Timer is not null) return;

        pump.Clock = Stopwatch.StartNew();
        pump.LastMs = 0;
        pump.Timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
        pump.Timer.Tick += (_, _) => Tick(pump);
        pump.Timer.Start();
    }

    private static void StopTimer(Pump pump)
    {
        pump.Timer?.Stop();
        pump.Timer = null;
        pump.Clock = null;
    }

    private static void Tick(Pump pump)
    {
        if (pump.Clock is null || pump.Tracks.Count == 0)
        {
            StopTimer(pump);
            return;
        }

        var now = pump.Clock.Elapsed.TotalMilliseconds;
        var delta = Math.Clamp(now - pump.LastMs, 1d, 50d);
        pump.LastMs = now;
        StepForTests(delta);

        if (pump.Tracks.Count == 0) StopTimer(pump);
    }

    private static bool Step(NumberTrack track, double seconds)
    {
        if (track.DurationMs > 0)
        {
            track.ElapsedMs += seconds * 1000d;
            var progress = Math.Min(1d, track.ElapsedMs / track.DurationMs);
            var eased = 1d - Math.Pow(1d - progress, 3d);
            track.Position = track.From + (track.To - track.From) * eased;
            track.Apply(track.Position);
            return progress >= 1d;
        }

        var stiffness = AnimatedNumber.SpringStiffness;
        var damping = AnimatedNumber.SpringDamping;

        var acceleration = -stiffness * (track.Position - track.To) - damping * track.Velocity;
        track.Velocity += acceleration * seconds;
        var next = track.Position + track.Velocity * seconds;

        // سبرينج A من غير تجاوز: أول ما القيمة تعدّي الهدف بتقف عليه.
        if (!track.AllowOvershoot && (next - track.To) * (track.From - track.To) < 0)
        {
            next = track.To;
            track.Velocity = 0;
        }

        track.Position = next;
        track.Apply(track.Position);

        if (Math.Abs(track.Position - track.To) > track.Epsilon || Math.Abs(track.Velocity) > 0.05) return false;

        track.Position = track.To;
        track.Apply(track.Position);
        return true;
    }
}
