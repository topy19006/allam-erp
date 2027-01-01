using System;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// تصغير تلقائي للنص اللي مش بيسع عرض الحاوية — بدل ما يتقص.
///
/// الاستخدام:
///   <code>
///   &lt;TextBlock controls:FitText.On="True" controls:FitText.MinFontSize="22"
///              controls:FitText.MaxFontSize="34" MaxWidth="{Binding ActualWidth, RelativeSource={RelativeSource AncestorType=WrapPanel}}" /&gt;
///   </code>
///
/// بيتصغّر بالتدريج لحد ما النص يدخل في المتاح، وبيقف عند <see cref="MinFontSizeProperty"/>
/// (الأرضية) — يعني النص بيتصغّر مش بيتقص، ولو حتى عند الأرضية لسه مش داخل بيسيب اللي بيحصل
/// للحاوية (قص/تجاوز) زي ما هو، مش بيصغّر أكتر من الأرضية.
/// </summary>
public static class FitText
{
    /// <summary>يشغّل التصغير التلقائي على TextBlock.</summary>
    public static readonly DependencyProperty OnProperty = DependencyProperty.RegisterAttached(
        "On", typeof(bool), typeof(FitText), new PropertyMetadata(false, OnOnChanged));

    /// <summary>أكبر حجم خط يُسمح بيه (الافتراضي: حجم الخط الحالي).</summary>
    public static readonly DependencyProperty MaxFontSizeProperty = DependencyProperty.RegisterAttached(
        "MaxFontSize", typeof(double), typeof(FitText), new PropertyMetadata(0d, OnOptionChanged));

    /// <summary>
    /// أرضية التصغير — مش بينزل تحتها. الافتراضي <b>٧٠٪ من الحجم الأصلي</b> (تحت الحجم ده الرقم
    /// بيبقى مش مقروء، وأسوأ من إنه يتقص). أي قيمة صريحة بتتغلب على الافتراضي.
    /// </summary>
    public static readonly DependencyProperty MinFontSizeProperty = DependencyProperty.RegisterAttached(
        "MinFontSize", typeof(double), typeof(FitText), new PropertyMetadata(double.NaN, OnOptionChanged));

    /// <summary>
    /// حجم الخط الأصلي للعنصر — بيتقرا مرة واحدة أول ما التصغير يتفعّل ويفضل ثابت.
    /// من غيره، <see cref="Fit"/> كان بياخد <c>text.FontSize</c> الحالي كأقصى، وأرضية
    /// ٧٠٪ منه؛ فأي تغيير نص متكرر (عدّاد أرقام بيعدّ من صفر للقيمة) كان بيصغّر الخط
    /// ٧٠٪ في كل خطوة — ٢٤ خطوة معناها حجم خط ≈ صفر، والنص بيختفي تمامًا رغم إن قيمته
    /// موجودة (كارت «إجمالي المبيعات» في ملف الطرف).
    /// </summary>
    private static readonly DependencyProperty BaseFontSizeProperty = DependencyProperty.RegisterAttached(
        "BaseFontSize", typeof(double), typeof(FitText), new PropertyMetadata(0d));

    public static void SetOn(DependencyObject element, bool value) => element.SetValue(OnProperty, value);
    public static bool GetOn(DependencyObject element) => (bool)element.GetValue(OnProperty);

    public static void SetMaxFontSize(DependencyObject element, double value) => element.SetValue(MaxFontSizeProperty, value);
    public static double GetMaxFontSize(DependencyObject element) => (double)element.GetValue(MaxFontSizeProperty);

    public static void SetMinFontSize(DependencyObject element, double value) => element.SetValue(MinFontSizeProperty, value);
    public static double GetMinFontSize(DependencyObject element) => (double)element.GetValue(MinFontSizeProperty);

    static void OnOnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock text) return;
        if ((bool)e.NewValue)
        {
            text.Loaded += OnLoaded;
            text.SizeChanged += OnSizeChanged;
            DependencyPropertyDescriptor
                .FromProperty(TextBlock.TextProperty, typeof(TextBlock))
                .AddValueChanged(text, OnTextChanged);

            // مفيش Fit فوري هنا: الستايل بيطبّق الـSetter بالترتيب، و«On» بيتحط قبل «FontSize»
            // في ستايلات الأرقام (KpiNumber مثلاً). القراءة الفورية كانت بتاخد حجم الخط الافتراضي
            // (١٢) كـ«الحجم الأصلي»، والأرضية تتحبس على ٧٠٪ منه (٨.٤px) — فالرقم الكبير يفضل
            // صغير للأبد مهما كان عرض الكارت. أول قياس بيحصل على Loaded بعد ما الستايل كله اتطبّق.
            if (text.IsLoaded) Fit(text);
        }
        else
        {
            text.Loaded -= OnLoaded;
            text.SizeChanged -= OnSizeChanged;
            DependencyPropertyDescriptor
                .FromProperty(TextBlock.TextProperty, typeof(TextBlock))
                .RemoveValueChanged(text, OnTextChanged);
        }
    }

    static void OnOptionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TextBlock text && GetOn(text)) Fit(text);
    }

    static void OnLoaded(object sender, RoutedEventArgs e) => Fit((TextBlock)sender);

    static void OnTextChanged(object? sender, EventArgs e)
    {
        if (sender is TextBlock text) Fit(text);
    }

    static void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged && sender is TextBlock text) Fit(text);
    }

    /// <summary>يظبط حجم الخط على أوسع حجم بيدخل في العرض المتاح.</summary>
    public static void Fit(TextBlock text)
    {
        if (text is null) return;

        // الأرضية والأقصى بيتقاسوا من الحجم الأصلي مش من الحالي: التصغير بيتحسب من جديد
        // في كل تغيير نص، ولو الأقصى هو الحالي الخط بيكبر مش بيرجع.

        var max = GetMaxFontSize(text);
        if (max <= 0) max = BaseFontSize(text);
        var min = GetMinFontSize(text);
        if (double.IsNaN(min) || min <= 0) min = Math.Round(max * 0.7, 1);
        if (min > max) min = max;

        // المتاح: MaxWidth لو محدد، وإلا العرض الفعلي (لما الحاوية بتقيّد العرض).
        var available = text.MaxWidth;
        if (double.IsNaN(available) || double.IsInfinity(available) || available <= 0)
            available = text.ActualWidth;
        if (available <= 1) return;

        var content = text.Text ?? string.Empty;
        if (content.Length == 0)
        {
            if (Math.Abs(text.FontSize - max) > 0.1) text.FontSize = max;
            return;
        }

        var typeface = new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch);
        var dpi = VisualTreeHelper.GetDpi(text).PixelsPerDip;

        double Width(double size) => new FormattedText(
            content,
            CultureInfo.CurrentUICulture,
            text.FlowDirection,
            typeface,
            size,
            Brushes.Black,
            dpi).WidthIncludingTrailingWhitespace;

        var size2 = max;
        if (Width(size2) > available)
        {
            // بحث ثنائي بين الأرضية والأقصى — أسرع من التنقيص خطوة بخطوة.
            var low = min;
            var high = max;
            while (high - low > 0.25)
            {
                var mid = (low + high) / 2;
                if (Width(mid) <= available) low = mid; else high = mid;
            }
            size2 = low;
        }

        if (Math.Abs(text.FontSize - size2) > 0.1) text.FontSize = size2;
    }

    /// <summary>الحجم الأصلي المحفوظ للعنصر، وبيتسجّل أول مرة لو لسه مش مسجّل.</summary>
    private static double BaseFontSize(TextBlock text)
    {
        var stored = (double)text.GetValue(BaseFontSizeProperty);
        if (stored > 0) return stored;

        var original = GetMaxFontSize(text);
        if (original <= 0 || double.IsNaN(original)) original = text.FontSize;
        if (original <= 0 || double.IsNaN(original)) original = 14d;

        // العنصر اللي لسه ما اتحمّلش ممكن يكون شايل الحجم الافتراضي (١٢) مش حجم الستايل —
        // بنرجّعه من غير ما نثبّته، فأول قراءة على Loaded بتاخد الحجم الحقيقي.
        if (!text.IsLoaded) return original;

        text.SetValue(BaseFontSizeProperty, original);
        return original;
    }
}
