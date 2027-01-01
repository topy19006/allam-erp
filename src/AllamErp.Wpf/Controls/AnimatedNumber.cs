using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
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
/// الحركة: محرك السبرينج المشترك <see cref="SpringMotion"/> — سبرينج A (520/38 ≈ 260ms
/// بدون تجاوز) لكل خانة، وسبرينج التلاشي عند إعادة بناء الرقم. المحرك نفسه بيتولّى
/// «تقليل الحركة» والجهاز البطيء وسقف الـ٤٠ عنصر متحرك: في الحالات دي بيرجع لمدد v6
/// (90/140/220) بنفس الشكل، فالشاشة ماتقفش.
///
/// التنسيق: الأرقام لاتينية دايماً (InvariantCulture) بفواصل آلاف وخانتين عشريتين
/// حسب <see cref="Format"/>، والنص الرقمي بيتعرض LTR جوه أي شاشة عربية — نفس قاعدة
/// ArFormat.Isolate في باقي البرنامج. أي نص مش رقمي (زي «—» أو «3 موظفين») بيتعرض
/// كـTextBlock عادي بالاتجاه العربي، بدون أي لف.
/// </summary>
public sealed class AnimatedNumber : Panel
{
    /// <summary>مدد v6 اللي بيرجع لها المحرك مع تقليل الحركة (للتقرير والفحص).</summary>
    public const int ReducedRollMs = MotionTokens.LegacyBaseMs;
    public const int ReducedFadeMs = MotionTokens.LegacyFastMs;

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
    /// <summary>
    /// أول ظهور: لف من صفر (true) أو القيمة النهائية على طول (false، الافتراضي).
    /// الافتراضي «على طول» عن قصد: شاشة الفلوس أول ثانية لازم تعرض أرقامها الحقيقية،
    /// وأي رقم بيلف مع كل فتحة شاشة كان بيوصل بسقف الحركة (٤٠ عنصر) في الشاشات اللي
    /// فيها عشرات الأرقام. اللف بيفضل بيحصل عند تغيّر القيمة.
    /// </summary>
    public static readonly DependencyProperty AnimateOnLoadProperty = DependencyProperty.Register(
        nameof(AnimateOnLoad), typeof(bool), typeof(AnimatedNumber), new PropertyMetadata(false));

    /// <summary>مكان الأرقام جوه العرض المتاح: يمين (افتراضي) أو شمال أو نص.</summary>
    public static readonly DependencyProperty HorizontalContentAlignmentProperty = DependencyProperty.Register(
        nameof(HorizontalContentAlignment), typeof(HorizontalAlignment), typeof(AnimatedNumber),
        new FrameworkPropertyMetadata(HorizontalAlignment.Right, FrameworkPropertyMetadataOptions.AffectsArrange));

    private readonly List<Cell> _cells = new();
    private readonly List<Rect> _arranged = new();

    private TextBlock? _fallback;
    private string? _targetText;
    private string? _builtText;
    private bool _built;
    private BuildMode _buildMode = BuildMode.Instant;
    private double _cellHeight = 16;
    private double _cellWidth = 8;
    private readonly List<SpringHandle> _springs = new();

    public AnimatedNumber()
    {
        // الأرقام بتترتب من الشمال لليمين دايماً: الـFlowDirection الموروث RTL بيقلب
        // ترتيب الأبناء في WPF، فـ«486,940» كانت هتتقرا «049,684». التثبيت هنا محلي
        // ومش بيأثر على اتجاه النص البديل (بياخد RTL بنفسه).
        FlowDirection = FlowDirection.LeftToRight;

        // خروج العنصر من الشجرة بيقفل حركته: مفيش سبرينج بيفضل شغّال على عنصر مش معروض.
        Unloaded += (_, _) => CancelSprings();

        // القيمة الافتراضية للخاصية هي صفر، فـWPF مش بينادي OnSourceChanged لما حد يكتب
        // Value = 0 صريحة (القيمة الفعلية ما اتغيرتش). من غير السطر ده العدّاد اللي قيمته
        // صفر بيفضل فاضي خالص: مفيش نص ومفيش خانات.
        Apply();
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

    /// <summary>مكان كل خانة رقم بوحدة «خانة» (0..9) — بيقرا الترانسفورم نفسه.</summary>
    public IReadOnlyList<double> DigitPositions =>
        _cells.Where(cell => cell.IsDigit)
              .Select(cell =>
              {
                  if (_cellHeight <= 0) return cell.Target;
                  var baseOffset = cell.Strip is null ? -cell.Target * _cellHeight : cell.Strip.Margin.Top;
                  var delta = cell.Shift?.Y ?? 0;

                  // القسمة على ارتفاع الخانة بتطلّع كسور فاصلة عائمة (5.000000000000001)
                  // رغم إن الإزاحة نفسها مضبوطة — التقريب لـ٣ خانات بيرجّع وحدة «خانة»
                  // نظيفة، و«-0» بتتحوّل لصفر عشان أي مقارنة بعد كده تبقى بسيطة.
                  var position = Math.Round(-(baseOffset + delta) / _cellHeight, 3);
                  return position == 0d ? 0d : position;
              })
              .ToList();

    /// <summary>مواضع الخانات بعد التخطيط (اختبار الترتيب من الشمال لليمين).</summary>
    internal IReadOnlyList<Rect> ArrangedCells => _arranged;

    /// <summary>
    /// فيه سبرينج شغّال على العدّاد دلوقتي. المقبض بيرجع فاضي لما المحرك يختار
    /// مسار مدد v6 (تقليل حركة/جهاز بطيء/السقف) — فالحالة دي مش «حركة سبرينج».
    /// </summary>
    public bool IsAnimating => _springs.Any(spring => spring.IsActive);

    // ===== مفاتيح الفحص =====

    /// <summary>سبرينجات شغّالة على ثريد الواجهة الحالي (محرك البرنامج المشترك).</summary>
    internal static int LiveSpringCount => SpringMotion.ActiveAnimations;

    /// <summary>يجبّر مسار «تقليل الحركة» (مدد v6) في الاختبارات.</summary>
    internal static bool? ForceReducedMotion
    {
        get => _forceReduced;
        set
        {
            _forceReduced = value;
            ReducedMotion.Force(value);
        }
    }

    private static bool? _forceReduced;

    /// <summary>خطوة حركة واحدة بخطوة زمن معروفة — الاختبار بيدوّر ساعة المحرك بدل الرندر.</summary>
    internal static void StepForTests(double milliseconds) =>
        SpringMotion.Advance(TimeSpan.FromMilliseconds(milliseconds));

    /// <summary>تصفير محرك الحركة (بين اختبار واختبار).</summary>
    internal static void ResetMotionForTests() => SpringMotion.Reset();

    /// <summary>فيه حركة WPF (مسار v6) لسه ماسكة ترانسفورم أي خانة — للاختبار.</summary>
    internal bool HasHeldShift =>
        _cells.Any(cell => cell.Shift is { } shift && shift.HasAnimatedProperties);

    /// <summary>
    /// بينادي مسار «الحركة خلصت» زي ما محرك الحركة بينادي عليه، من غير ما يستنى
    /// مؤقت الرسم — الاختبار بيتأكد من القيمة النهائية على طول.
    /// </summary>
    internal void CompleteForTests() => OnSpringCompleted();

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

    /// <summary>
    /// النص كله أرقام وعلامات رقم — يستحق اللف بالخانات.
    ///
    /// القاعدة: شرطة سالبة أو قوس فتح في الأول (مرة واحدة)، وقوس قفل أو نسبة مئوية في
    /// الآخر، وجوّه أرقام (لاتينية أو عربي-هندي)، ونقطة عشرية واحدة كحد أقصى، وفاصلات آلاف
    /// قبلها بس وبين رقمين، ومسافة بين رقمين بس (فاصل مجموعات). أي محرف تاني — شرطة في
    /// النص، علامة زائد، حروف — يعني «مش رقم»، فالنص بيتعرض زي ما هو من غير أي لف.
    ///
    /// ده اللي بيمنع تاريخ زي 2027-01-01 أو مرجع زي 12-2027 إنه يتعدّد كأنه رقم.
    /// </summary>
    internal static bool IsNumericText(string text)
    {
        if (text.Length == 0) return false;

        var start = 0;
        var end = text.Length - 1;

        if (text[start] is '-' or '(') start++;
        if (end >= start && text[end] is '%' or ')') end--;
        if (start > end) return false;

        var digits = 0;
        var sawDot = false;
        var previousWasDigit = false;

        for (var i = start; i <= end; i++)
        {
            var ch = text[i];

            if (IsDigitChar(ch))
            {
                digits++;
                previousWasDigit = true;
                continue;
            }

            if (ch == '.')
            {
                if (sawDot) return false;
                sawDot = true;
                previousWasDigit = false;
                continue;
            }

            if (ch == ',')
            {
                // فاصلة الآلاف بتتكرر كل ٣ أرقام (12,345,678.90) — بس قبل العلامة العشرية
                // وبين رقمين، مش في الأول ولا في الآخر ولا ورا نقطة.
                if (sawDot || !previousWasDigit) return false;
                previousWasDigit = false;
                continue;
            }

            // مسافة فاصل مجموعات: بين رقمين بس، مش في الأول ولا في الآخر ولا مرتين ورا بعض.
            if (ch is ' ' or '\u00A0')
            {
                if (!previousWasDigit) return false;
                previousWasDigit = false;
                continue;
            }

            return false;
        }

        return digits > 0 && previousWasDigit;
    }

    /// <summary>رقم لاتيني أو عربي-هندي (٠-٩ أو ۰-۹).</summary>
    private static bool IsDigitChar(char ch) =>
        char.IsAsciiDigit(ch) || ch is >= '\u0660' and <= '\u0669' || ch is >= '\u06F0' and <= '\u06F9';

    /// <summary>
    /// كل الأرقام لاتينية. الخانات بترسم سطمبة ٠..٩ لاتينية، فالنص العربي-هندي بيتعرض
    /// كنص بالحرف (نفس قيمته) بدل ما نرسم أرقام لاتينية مكانه أو خانات فاضية.
    /// </summary>
    private static bool IsLatinDigits(string text)
    {
        foreach (var ch in text)
        {
            if (IsDigitChar(ch) && !char.IsAsciiDigit(ch)) return false;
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
            // أول ظهور: الوضع بيتحدد وقت البناء نفسه مش هنا — الـinitializer في XAML/الكود
            // بيحدد AnimateOnLoad بعد الـValue، فلازم نقراه في آخر لحظة قبل ما نبني.
            InvalidateMeasure();
            return;
        }

        if (SameShape(StripIsolation(previous), StripIsolation(text)))
        {
            RollDigits(StripIsolation(text));
            return;
        }

        // عدد الأرقام أو مواضع الفواصل اتغيّر (999 ← 1,000): مفيش خانة بتقابل خانة،
        // فبنعيد البناء وندخل بتلاشي بدل ما نلف أرقام مش بتاعت بعض.
        _buildMode = BuildMode.Fade;
        InvalidateMeasure();
    }

    /// <summary>بيشيل محارف العزل والاتجاه اللي مش بتترسم (U+202A..U+202E، U+2066..U+2069، U+200E/U+200F).</summary>
    private static string StripIsolation(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var builder = new System.Text.StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (ch is '\u202A' or '\u202B' or '\u202C' or '\u202D' or '\u202E'
                or '\u2066' or '\u2067' or '\u2068' or '\u2069'
                or '\u200E' or '\u200F') continue;
            builder.Append(ch);
        }

        return builder.ToString();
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
        CancelSprings();
        InternalChildren.Clear();
        _cells.Clear();
        _fallback = null;
        _builtText = text;

        // أول بناء: AnimateOnLoad ساعتها هو الحقيقة (مش القيمة اللي كانت وقت تغيير الـValue).
        var mode = _built ? _buildMode : AnimateOnLoad ? BuildMode.FromZero : BuildMode.Instant;

        // التلاشي بيبدأ من Opacity=0 ويستنى سبرينج. لو العنصر لسه مش محمّل (أو الرسم
        // بيحصل قبل ما محرك الحركة يدور — زي أداة اللقطات) مفيش سبرينج هيلحق يشتغل،
        // فالشاشة تفضل شفافة. في الحالة دي بنبني على طول.
        if (mode == BuildMode.Fade && !IsLoaded) mode = BuildMode.Instant;

        _built = true;
        _buildMode = BuildMode.Instant;

        // محارف العزل (U+202A/U+202C وغيرها) جاية مع نصوص MoneyFormat/Ltr — لو خدت خانة
        // بتزحزح الرقم كله وبيبان فاضي، فبنشيلها قبل التقسيم.
        var cellText = StripIsolation(text);
        if (!IsNumericText(cellText) || !IsLatinDigits(cellText))
        {
            BuildFallback(text, mode != BuildMode.Instant);
            return;
        }

        var metrics = MeasureMetrics();
        _cellHeight = metrics.Height;
        _cellWidth = metrics.Width;

        // مقاس مش متاح (خط لسه ماستقرش/عرض صفر): نص عادي بدل خانات بتترسم فاضية.
        if (_cellHeight <= 0 || _cellWidth <= 0)
        {
            BuildFallback(text, mode != BuildMode.Instant);
            return;
        }

        var fromZero = mode == BuildMode.FromZero;
        for (var i = 0; i < cellText.Length; i++)
        {
            var ch = cellText[i];
            if (char.IsAsciiDigit(ch)) AddDigitCell(ch - '0', fromZero);
            else AddStaticCell(ch);
        }

        if (mode == BuildMode.Fade) FadeIn();
        else Opacity = 1;
    }

    private void BuildFallback(string text, bool fade)
    {
        var block = new TextBlock
        {
            Text = text,
            // الاتجاه من النص نفسه: نص فيه عربي بيتقرا من اليمين، ونص أرقام ورموز بس
            // («0 / 11» · «48,720.00» · «82.1%») بيتقرا من الشمال. RTL على نص محايد
            // كان بيقلب ترتيب الشرطة والمسافات: «0 / 11» كانت تظهر «11 / 0».
            FlowDirection = HasArabic(text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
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

        if (fade) FadeIn();
        else Opacity = 1;
    }

    private void AddDigitCell(int digit, bool fromZero)
    {
        // الخانة = سطمبة من ١٠ سطور، كل سطر بارتفاع الخانة بالظبط، جوه Border بيقص.
        // مابنعتمدش على LineHeight في TextBlock واحد: لو الـpitch الفعلي ماطابقش
        // ارتفاع الخانة، الحركة بتوقف بين سطرين والرقم بيبان فاضي.
        var strip = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Width = _cellWidth,
            IsHitTestVisible = false
        };

        for (var line = 0; line <= 9; line++)
        {
            var block = new TextBlock
            {
                Text = line.ToString(CultureInfo.InvariantCulture),
                FontFamily = EffectiveFontFamily(),
                FontSize = EffectiveFontSize(),
                FontWeight = EffectiveFontWeight(),
                FontStyle = EffectiveFontStyle(),
                Foreground = TextElement.GetForeground(this),
                Width = _cellWidth,
                Height = _cellHeight,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.NoWrap,
                Padding = new Thickness(0),
                Margin = new Thickness(0),
                IsHitTestVisible = false
            };
            Typography.SetNumeralAlignment(block, FontNumeralAlignment.Tabular);
            strip.Children.Add(block);
        }

        var shift = new TranslateTransform();
        strip.RenderTransform = shift;

        var host = new Border
        {
            Width = _cellWidth,
            Height = _cellHeight,
            ClipToBounds = true,
            Child = strip
        };

        var cell = new Cell { Element = host, Strip = strip, Shift = shift, IsDigit = true, Target = fromZero ? 0 : digit };
        // الإزاحة الثابتة في الـlayout (Margin) — مش في RenderTransform: الترانسفورم
        // بيتصفّر لما محرك الحركة يتعامل مع العنصر، والرقم كان بيقف على السطر صفر.
        strip.Margin = new Thickness(0, -cell.Target * _cellHeight, 0, 0);
        shift.Y = 0;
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
        if (Math.Abs(cell.Target - digit) < 0.0001)
        {
            Snap(cell, digit);
            return;
        }

        var from = cell.Target;
        cell.Target = digit;
        if (cell.Strip is null) return;

        // الأساس في الـlayout (من الرقم القديم)، والترانسفورم بيلف الفرق بس.
        cell.Strip.Margin = new Thickness(0, -from * _cellHeight, 0, 0);
        ReleaseShift(cell);

        // المحرك المشترك بيتولّى السقف وتقليل الحركة والجهاز البطيء لوحده
        // (بيرجع لمدد v6 بنفس الشكل في الحالات دي).
        Track(SpringMotion.Attach(cell.Strip, SpringProperty.TranslateY, -(digit - from) * _cellHeight,
            SpringProfile.Surface, 0, OnSpringCompleted));
    }

    private void Snap(Cell cell, int digit)
    {
        if (cell.Strip is not null) SpringMotion.Detach(cell.Strip);
        cell.Target = digit;
        if (cell.Strip is not null) cell.Strip.Margin = new Thickness(0, -digit * _cellHeight, 0, 0);
        ReleaseShift(cell);
    }

    /// <summary>بعد ما الحركة تستقر: الإزاحة ترجع للـlayout والترانسفورم يتصفّر.</summary>
    private void SettleCells()
    {
        foreach (var cell in _cells)
        {
            if (cell.Strip is null) continue;
            cell.Strip.Margin = new Thickness(0, -cell.Target * _cellHeight, 0, 0);
            ReleaseShift(cell);
        }
    }

    /// <summary>
    /// بيفك أي حركة WPF ماسكة ترانسفورم الخانة ويرجّع الأساس لصفر.
    ///
    /// ليه؟ مسار مدد v6 (تقليل حركة / جهاز بطيء / سقف الـ٤٠ عنصر) بيعمل DoubleAnimation
    /// بـFillBehavior.HoldEnd: بعد ما تخلص بتفضل ماسكة القيمة النهائية، و«Y = 0» بيغيّر
    /// القيمة الأساسية بس ومش بيغلبها. النتيجة كانت خانة بتستقر مزحزحة ضعف المسافة —
    /// رقم غلط أو خانة فاضية — ولما تتحرك تاني بتبدأ من مكان الحركة القديمة مش من الرقم
    /// اللي معروض. السطر ده هو اللي بيضمن إن القيمة النهائية = الرقم الصح بالظبط.
    /// </summary>
    private static void ReleaseShift(Cell cell)
    {
        if (cell.Shift is null) return;
        cell.Shift.BeginAnimation(TranslateTransform.YProperty, null);
        cell.Shift.Y = 0;
    }

    /// <summary>فيه حرف عربي في النص؟ (النص العربي بيتقرا من اليمين، وغيره من الشمال).</summary>
    private static bool HasArabic(string text)
    {
        foreach (var ch in text)
        {
            if (ch is >= '\u0600' and <= '\u06FF') return true;
        }

        return false;
    }

    private void FadeIn()
    {
        Opacity = 0;
        Track(SpringMotion.Attach(this, SpringProperty.Opacity, 1, SpringProfile.Fade, 0, OnSpringCompleted));
    }

    private void Track(SpringHandle handle)
    {
        _springs.RemoveAll(spring => !spring.IsActive);
        if (handle.IsActive) _springs.Add(handle);
    }

    private void OnSpringCompleted()
    {
        _springs.RemoveAll(spring => !spring.IsActive);
        if (_springs.Count > 0) return;
        SettleCells();
        Settled?.Invoke(this, EventArgs.Empty);
    }

    private void CancelSprings()
    {
        foreach (var cell in _cells)
        {
            if (cell.Strip is not null) SpringMotion.Detach(cell.Strip);
            if (cell.Strip is null) continue;

            // الخروج من الشجرة في نص اللف مايسيبش الخانة على الرقم القديم.
            cell.Strip.Margin = new Thickness(0, -cell.Target * _cellHeight, 0, 0);
            ReleaseShift(cell);
        }

        SpringMotion.Detach(this);
        _springs.Clear();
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

        // الخانة مربعة القدر مش مربعة الشكل: العرض بيسع أعرض رقم، والارتفاع سطر واحد
        // طبيعي للخط. من غير Math.Ceiling: تقريب لتحت كان بيقص السطر جوه الخانة.
        return (Math.Ceiling(width) + 0.5, Math.Max(height, 1));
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
        public FrameworkElement? Strip { get; init; }
        public TranslateTransform? Shift { get; init; }
        public bool IsDigit { get; init; }
        public double Target { get; set; }
    }
}
