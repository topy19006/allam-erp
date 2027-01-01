using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// ToolTip للنص اللي بيتقص فعلاً في خلية جدول:
/// <list type="bullet">
/// <item>بيتفعّل من ستايل <c>DataGridCell</c> في <c>Theme/Controls.xaml</c> — فكل الجداول بتاخده من غير كود في الشاشات.</item>
/// <item>القياس بـ<see cref="FormattedText"/> بنفس خط العنصر وحجمه، ومقارنته بالعرض المتاح.
/// النص اللي بيدخل كامل مابيتحطّش عليه ToolTip، عشان مايبقاش فيه فقاعة على كل خلية.</item>
/// <item>الغرض إن الاسم الطويل يفضل مقروء: العمود بيقص بـ<see cref="TextBlock.TextTrimming"/>،
/// والقيمة الكاملة بتظهر عند الوقوف على الخلية.</item>
/// </list>
/// </summary>
public static class TrimmedTooltip
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(TrimmedTooltip), new PropertyMetadata(false, OnEnabledChanged));

    public static void SetEnabled(DependencyObject element, bool value) => element.SetValue(EnabledProperty, value);

    public static bool GetEnabled(DependencyObject element) => (bool)element.GetValue(EnabledProperty);

    /// <summary>علامة داخلية: الـToolTip الحالي اللي إحنا اللي حاطّينه، مش الشاشة.</summary>
    private static readonly DependencyProperty OwnedProperty = DependencyProperty.RegisterAttached(
        "Owned", typeof(bool), typeof(TrimmedTooltip), new PropertyMetadata(false));

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock text || e.NewValue is not true) return;

        text.Loaded += (_, _) => Update(text);
        text.SizeChanged += (_, _) => Update(text);

        var textDescriptor = DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock));
        textDescriptor?.AddValueChanged(text, (_, _) => Update(text));
    }

    private static void Update(TextBlock text)
    {
        var value = text.Text;
        if (string.IsNullOrEmpty(value) || text.ActualWidth <= 0)
        {
            Release(text);
            return;
        }

        var typeface = new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch);
        var formatted = new FormattedText(
            value,
            CultureInfo.CurrentUICulture,
            text.FlowDirection,
            typeface,
            text.FontSize,
            Brushes.Black,
            VisualTreeHelper.GetDpi(text).PixelsPerDip);

        // نص محتاج عرض أكبر من المتاح = بيتقص فعلاً، والقيمة الكاملة تبقى في الـToolTip.
        var needed = formatted.WidthIncludingTrailingWhitespace + text.Padding.Left + text.Padding.Right;
        if (needed > text.ActualWidth + 0.5)
        {
            text.ToolTip = value;
            text.SetValue(OwnedProperty, true);
            return;
        }

        Release(text);
    }

    /// <summary>
    /// بيفضّي الـToolTip بس لو إحنا اللي حاطّينه — خلية الشاشة اللي ليها ToolTip من التمبلت
    /// بتفضل زي ما هي، عشان الأداة دي ما تمحوش تلميح صاحبه قصده.
    /// </summary>
    private static void Release(TextBlock text)
    {
        if ((bool)text.GetValue(OwnedProperty))
        {
            text.ToolTip = null;
            text.SetValue(OwnedProperty, false);
        }
    }
}
