using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace AllamErp.Wpf.Controls.ProdHr;

/// <summary>
/// كارت رقم واحد بنفس شكل كروت الرئيسية: شريط حالة ٣px على الجنب وخلفية بدرجة ٨٪ من نفس اللون.
/// اللون بيتغيّر مع الوضع الليلي لأنه بياخد التوكنز بـDynamicResource.
/// </summary>
public sealed class KpiCard : Border
{
    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label), typeof(string), typeof(KpiCard), new PropertyMetadata(string.Empty, OnChanged));

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(string), typeof(KpiCard), new PropertyMetadata(AllamErp.Wpf.Formatting.MoneyFormat.Placeholder, OnChanged));

    public static readonly DependencyProperty HintProperty = DependencyProperty.Register(
        nameof(Hint), typeof(string), typeof(KpiCard), new PropertyMetadata(string.Empty, OnChanged));

    /// <summary>danger أو warning أو success أو neutral.</summary>
    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(
        nameof(Tone), typeof(string), typeof(KpiCard), new PropertyMetadata("neutral", OnChanged));

    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(KpiCard), new PropertyMetadata(string.Empty, OnChanged));

    private readonly Border _tint = new();
    private readonly Border _stripe = new();
    private readonly TextBlock _glyph = new();
    private readonly TextBlock _label = new();
    // رقم الكارت عدّاد بيتحرك من القيمة القديمة للجديدة (NumberFlow) — بدل TextBlock ثابت.
    private readonly AllamErp.Wpf.Controls.AnimatedNumber _value = new() { AnimateOnLoad = true };
    private readonly TextBlock _hint = new();

    public KpiCard()
    {
        CornerRadius = new CornerRadius(14);
        BorderThickness = new Thickness(1);
        Padding = new Thickness(0);
        Margin = new Thickness(0, 0, 10, 0);
        MinHeight = 84;
        SetResourceReference(BackgroundProperty, "CardBrush");
        SetResourceReference(BorderBrushProperty, "BorderBrushSofter");
        Effect = (System.Windows.Media.Effects.Effect?)TryFindResource("CardShadow");

        _tint.CornerRadius = new CornerRadius(13);
        _tint.Opacity = 0.08;
        _tint.IsHitTestVisible = false;

        // الشريط بيقعد في أول عمود من تخطيط الكارت، فالعمود الأول هو بداية الخلية
        // في اتجاه الصفحة — يمين في RTL وشمال في LTR — من غير HorizontalAlignment
        // (Right/Left في WPF بتتقري في اتجاه الأب، فكان بيلزق على الشمال).
        _stripe.Width = 3;
        _stripe.Margin = new Thickness(0, 10, 0, 10);
        _stripe.CornerRadius = new CornerRadius(2);

        _glyph.FontFamily = new FontFamily("Segoe MDL2 Assets");
        _glyph.FontSize = 15;
        _glyph.VerticalAlignment = VerticalAlignment.Center;
        _glyph.Margin = new Thickness(0, 0, 8, 0);

        _label.FontSize = 11;
        _label.TextWrapping = TextWrapping.Wrap;
        _label.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryInkBrush");

        _value.SetResourceReference(TextElement.FontSizeProperty, "FontKpi");
        TextElement.SetFontWeight(_value, FontWeights.Bold);
        // في RTL الـRight بيتقلب شمال، فالرقم بياخد عرض الكارت كله ويتصف يمين جوه نفسه
        _value.HorizontalAlignment = HorizontalAlignment.Stretch;
        _value.Margin = new Thickness(0, 2, 0, 0);
        _value.SetResourceReference(TextElement.ForegroundProperty, "InkBrush");

        _hint.FontSize = 11;
        _hint.Margin = new Thickness(0, 2, 0, 0);
        _hint.TextWrapping = TextWrapping.Wrap;
        _hint.SetResourceReference(TextBlock.ForegroundProperty, "Ink4Brush");

        var text = new StackPanel { Margin = new Thickness(16, 12, 18, 12) };
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(_glyph);
        head.Children.Add(_label);
        text.Children.Add(head);
        text.Children.Add(_value);
        text.Children.Add(_hint);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumnSpan(_tint, 2);
        grid.Children.Add(_tint);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        Grid.SetColumn(_stripe, 0);
        grid.Children.Add(_stripe);
        Child = grid;

        Refresh();
    }

    public string Label { get => (string)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public string Value { get => (string)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public string Hint { get => (string)GetValue(HintProperty); set => SetValue(HintProperty, value); }
    public string Tone { get => (string)GetValue(ToneProperty); set => SetValue(ToneProperty, value); }
    public string Glyph { get => (string)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => (d as KpiCard)?.Refresh();

    private void Refresh()
    {
        _label.Text = Label;
        _value.Text = Value;
        _hint.Text = Hint;
        _hint.Visibility = string.IsNullOrWhiteSpace(Hint) ? Visibility.Collapsed : Visibility.Visible;
        _glyph.Text = Glyph;
        _glyph.Visibility = string.IsNullOrWhiteSpace(Glyph) ? Visibility.Collapsed : Visibility.Visible;

        var key = Tone switch
        {
            "danger" => "DangerBrush",
            "warning" => "WarningBrush",
            "success" => "SuccessBrush",
            "info" => "InfoBrush",
            _ => "Ink4Brush"
        };
        _tint.SetResourceReference(BackgroundProperty, key);
        _stripe.SetResourceReference(BackgroundProperty, key);
        _glyph.SetResourceReference(TextBlock.ForegroundProperty, key);
    }
}
