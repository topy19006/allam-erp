using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AllamErp.Wpf.Converters;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// خلية الجدول: لو نصها رقمي (أرقام/فواصل آلاف/علامة نسبة/أقواس سالب) بيتعرض في فقرة LTR،
/// والنص العربي بيفضل RTL زي ما هو.
///
/// ليه؟ WPF بيتجاهل حروف التحكم في الاتجاه — العزل U+2066/U+2069 والتضمين U+202A/U+202C
/// الاتنين — وبيعتمد على اتجاه الفقرة في ترتيب العلامات المحايدة. فالنسبة السالبة كانت
/// تظهر «%67.9-» بدل «-67.9%» في أي خلية RTL، مهما كان نص الـformatter مظبوط.
///
/// ليه على الخلية مش على النص؟ لأن الستايل الصريح (ElementStyle) بيلغي الستايل الضمني
/// للنص، وأعمدة كتير في التطبيق بتحدد ElementStyle. الخلية هي المكان الوحيد اللي كل
/// الجداول بتشترك فيه، والسلوك بيدوّر على الـTextBlock جواها بنفسه.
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
        if (d is not FrameworkElement owner) return;

        if (e.NewValue is true)
        {
            owner.Loaded += OnLoaded;
            owner.DataContextChanged += OnDataContextChanged;
            owner.LayoutUpdated += OnLayoutUpdated;
            owner.Unloaded += OnUnloaded;
            if (owner.IsLoaded) Bind(owner);
        }
        else
        {
            owner.Loaded -= OnLoaded;
            owner.DataContextChanged -= OnDataContextChanged;
            owner.LayoutUpdated -= OnLayoutUpdated;
            owner.Unloaded -= OnUnloaded;
            Unbind(owner);
        }
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement owner) Bind(owner);
    }

    private static void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is FrameworkElement owner) Bind(owner);
    }

    private static void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement owner) return;
        owner.LayoutUpdated -= OnLayoutUpdated;
        Unbind(owner);
    }

    /// <summary>
    /// بيربط نص الخلية ويضبط اتجاهه. خلية الـDataGrid بتتعمل قبل ما الـTextBlock جواها
    /// يتولد، فلو النص لسه مش موجود بنستنى LayoutUpdated (بيتبعت تاني من هناك).
    /// </summary>
    private static void Bind(FrameworkElement owner)
    {
        var target = FindText(owner);
        if (target is null) return;

        if (owner.GetValue(BoundTextProperty) is TextBlock previous && !ReferenceEquals(previous, target))
        {
            TextDescriptor.RemoveValueChanged(previous, OnTextChanged);
        }

        owner.SetValue(BoundTextProperty, target);
        TextDescriptor.RemoveValueChanged(target, OnTextChanged);
        TextDescriptor.AddValueChanged(target, OnTextChanged);
        Apply(target);
    }

    private static void OnLayoutUpdated(object? sender, EventArgs e)
    {
        if (sender is not FrameworkElement owner) return;

        if (owner.GetValue(BoundTextProperty) is TextBlock)
        {
            owner.LayoutUpdated -= OnLayoutUpdated;
            return;
        }

        Bind(owner);
    }

    private static void Unbind(FrameworkElement owner)
    {
        if (owner.GetValue(BoundTextProperty) is not DependencyObject bound) return;
        TextDescriptor.RemoveValueChanged(bound, OnTextChanged);
        owner.ClearValue(BoundTextProperty);
    }

    private static readonly DependencyProperty BoundTextProperty = DependencyProperty.RegisterAttached(
        "BoundText", typeof(object), typeof(NumericCellFlow), new PropertyMetadata(null));

    /// <summary>الاتجاه الأصلي للعنصر قبل أي تعديل من السلوك.</summary>
    private static readonly DependencyProperty BaseDirectionProperty = DependencyProperty.RegisterAttached(
        "BaseDirection", typeof(FlowDirection), typeof(NumericCellFlow), new PropertyMetadata(FlowDirection.RightToLeft));

    private static void OnTextChanged(object? sender, EventArgs e)
    {
        if (sender is TextBlock block) Apply(block);
    }

    private static void Apply(FrameworkElement element)
    {
        var text = element switch
        {
            TextBlock block => block.Text,
            ContentControl content => content.Content as string,
            _ => null
        };

        // الاتجاه الأصلي (من الستايل) بيتحفظ أول مرة، وبنرجعه للنص غير الرقمي.
        // من غيره كنا بنفرض RTL على أي خلية مش رقم صريح — فخلية زي «▲ 100.0%»
        // كانت بتتقلب لـ«%100.0 ▲» رغم إن ستايلها LTR.
        var baseDirection = element.ReadLocalValue(BaseDirectionProperty) is FlowDirection saved
            ? saved
            : element.FlowDirection;
        element.SetValue(BaseDirectionProperty, baseDirection);

        if (NumericTextConverter.IsNumeric(text))
        {
            if (element.FlowDirection != FlowDirection.LeftToRight) element.FlowDirection = FlowDirection.LeftToRight;
            // الرقم بيفضل ملزوق بحافة عموده اليمين زي ما كان في التخطيط العربي.
            if (element is TextBlock numeric && numeric.TextAlignment != TextAlignment.Right)
            {
                numeric.TextAlignment = TextAlignment.Right;
            }
        }
        else if (element.FlowDirection != baseDirection)
        {
            element.FlowDirection = baseDirection;
        }
    }

    private static TextBlock? FindText(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBlock text) return text;

            var nested = FindText(child);
            if (nested is not null) return nested;
        }

        return null;
    }
}
