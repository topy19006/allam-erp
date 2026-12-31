using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using AllamErp.Wpf.Converters;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// خلية الجدول: لو النص رقمي (أرقام/فواصل آلاف/علامة نسبة/أقواس سالب) بيتعرض في فقرة LTR،
/// والنص العربي بيفضل RTL زي ما هو.
///
/// ليه؟ WPF بيتجاهل حروف التحكم في الاتجاه — العزل U+2066/U+2069 والتضمين U+202A/U+202C
/// الاتنين — وبيعتمد على اتجاه الفقرة في ترتيب العلامات المحايدة. فالنسبة السالبة كانت
/// تظهر «%67.9-» بدل «-67.9%» في أي خلية RTL، مهما كان نص الـformatter مظبوط.
/// الميكانيزم الوحيد اللي بيشتغل هو FlowDirection على العنصر نفسه، وده مكانه الواحد:
/// الستايل الضمني لنص خلية الـDataGrid في Theme/Controls.xaml.
/// </summary>
public static class NumericCellFlow
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(NumericCellFlow), new PropertyMetadata(false, OnEnabledChanged));

    public static void SetEnabled(DependencyObject element, bool value) => element.SetValue(EnabledProperty, value);

    public static bool GetEnabled(DependencyObject element) => (bool)element.GetValue(EnabledProperty);

    private static readonly DependencyPropertyDescriptor TextDescriptor =
        DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock));

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock block) return;

        if (e.NewValue is true)
        {
            TextDescriptor.AddValueChanged(block, OnTextChanged);
            block.Unloaded += OnUnloaded;
            Apply(block);
        }
        else
        {
            TextDescriptor.RemoveValueChanged(block, OnTextChanged);
            block.Unloaded -= OnUnloaded;
        }
    }

    private static void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is TextBlock block) TextDescriptor.RemoveValueChanged(block, OnTextChanged);
    }

    private static void OnTextChanged(object? sender, EventArgs e)
    {
        if (sender is TextBlock block) Apply(block);
    }

    private static void Apply(TextBlock block)
    {
        if (NumericTextConverter.IsNumeric(block.Text))
        {
            if (block.FlowDirection != FlowDirection.LeftToRight) block.FlowDirection = FlowDirection.LeftToRight;
            // الرقم بيفضل ملزوق بحافة عموده اليمين زي ما كان في التخطيط العربي.
            if (block.TextAlignment != TextAlignment.Right) block.TextAlignment = TextAlignment.Right;
        }
        else if (block.FlowDirection != FlowDirection.RightToLeft)
        {
            block.FlowDirection = FlowDirection.RightToLeft;
        }
    }
}
