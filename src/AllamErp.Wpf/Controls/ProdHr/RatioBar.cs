using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AllamErp.Wpf.Controls.ProdHr;

/// <summary>
/// شريط نسبة: المسار رمادي والتعبئة بتلوين الحالة. بيستخدم نجمة/نجمة فمحتاجش حساب بيكسل،
/// والألوان من التوكنز فبيبان صح في الدارك.
/// </summary>
public sealed class RatioBar : Border
{
    public static readonly DependencyProperty RatioProperty = DependencyProperty.Register(
        nameof(Ratio), typeof(double), typeof(RatioBar), new PropertyMetadata(0d, OnChanged));

    /// <summary>danger أو warning أو success أو primary.</summary>
    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(
        nameof(Tone), typeof(string), typeof(RatioBar), new PropertyMetadata("primary", OnChanged));

    public static readonly DependencyProperty BarHeightProperty = DependencyProperty.Register(
        nameof(BarHeight), typeof(double), typeof(RatioBar), new PropertyMetadata(8d, OnChanged));

    private readonly Grid _grid = new();
    private readonly Border _track = new();
    private readonly Border _fill = new();
    private readonly ColumnDefinition _fillColumn = new();
    private readonly ColumnDefinition _restColumn = new();

    public RatioBar()
    {
        CornerRadius = new CornerRadius(999);
        Height = 8;
        _grid.ColumnDefinitions.Add(_fillColumn);
        _grid.ColumnDefinitions.Add(_restColumn);

        _track.CornerRadius = new CornerRadius(999);
        _track.SetResourceReference(BackgroundProperty, "Surface3Brush");
        Grid.SetColumnSpan(_track, 2);

        _fill.CornerRadius = new CornerRadius(999);
        Grid.SetColumn(_fill, 0);
        _fill.SetResourceReference(BackgroundProperty, "PrimaryBrush");

        _grid.Children.Add(_track);
        _grid.Children.Add(_fill);
        Child = _grid;
        Refresh();
    }

    public double Ratio { get => (double)GetValue(RatioProperty); set => SetValue(RatioProperty, value); }
    public string Tone { get => (string)GetValue(ToneProperty); set => SetValue(ToneProperty, value); }
    public double BarHeight { get => (double)GetValue(BarHeightProperty); set => SetValue(BarHeightProperty, value); }

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => (d as RatioBar)?.Refresh();

    private void Refresh()
    {
        var ratio = double.IsNaN(Ratio) ? 0 : Math.Clamp(Ratio, 0, 1);

        // الارتفاع على ثلاث طبقات: العنصر نفسه، والمسار، والتعبئة. أي أب بيقيّد الارتفاع
        // كان بيخلّي الشريط خط رفيع ١–٢px، فـMinHeight بيمنع النزول تحت BarHeight.
        var height = Math.Max(2, BarHeight);
        Height = height;
        MinHeight = height;
        _grid.Height = height;
        _grid.MinHeight = height;
        _track.Height = height;
        _track.MinHeight = height;
        _fill.Height = height;
        _fill.MinHeight = height;
        _fillColumn.Width = new GridLength(ratio, GridUnitType.Star);
        _restColumn.Width = new GridLength(1 - ratio, GridUnitType.Star);
        _fill.Visibility = ratio <= 0.001 ? Visibility.Collapsed : Visibility.Visible;

        var key = Tone switch
        {
            "danger" => "DangerBrush",
            "warning" => "WarningBrush",
            "success" => "PrimaryBrush",
            "neutral" => "Ink4Brush",
            _ => "PrimaryBrush"
        };
        _fill.SetResourceReference(BackgroundProperty, key);
    }
}
