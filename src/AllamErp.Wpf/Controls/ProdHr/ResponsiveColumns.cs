using System.Windows;
using System.Windows.Controls;

namespace AllamErp.Wpf.Controls.ProdHr;

/// <summary>
/// على العرض الضيق الأعمدة الأقل أهمية بتختفي والأهم بيفضل، بدل ما الجدول يتقص.
/// بتتظبط من XAML: ResponsiveColumns.HideBelow="1000" ResponsiveColumns.HideColumns="4,6"
/// </summary>
public static class ResponsiveColumns
{
    public static readonly DependencyProperty HideBelowProperty = DependencyProperty.RegisterAttached(
        "HideBelow", typeof(double), typeof(ResponsiveColumns), new PropertyMetadata(0d, OnChanged));

    public static readonly DependencyProperty HideColumnsProperty = DependencyProperty.RegisterAttached(
        "HideColumns", typeof(string), typeof(ResponsiveColumns), new PropertyMetadata(string.Empty, OnChanged));

    public static void SetHideBelow(DependencyObject element, double value) => element.SetValue(HideBelowProperty, value);
    public static double GetHideBelow(DependencyObject element) => (double)element.GetValue(HideBelowProperty);

    public static void SetHideColumns(DependencyObject element, string value) => element.SetValue(HideColumnsProperty, value);
    public static string GetHideColumns(DependencyObject element) => (string)element.GetValue(HideColumnsProperty);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid grid) return;
        grid.SizeChanged -= OnSizeChanged;
        grid.SizeChanged += OnSizeChanged;
        grid.Loaded -= OnLoaded;
        grid.Loaded += OnLoaded;
        Apply(grid);
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is DataGrid grid) Apply(grid);
    }

    private static void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is DataGrid grid) Apply(grid);
    }

    private static void Apply(DataGrid grid)
    {
        var threshold = GetHideBelow(grid);
        var spec = GetHideColumns(grid);
        if (threshold <= 0 || string.IsNullOrWhiteSpace(spec)) return;

        var hide = grid.ActualWidth > 0 && grid.ActualWidth < threshold;
        foreach (var part in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(part, out var index)) continue;
            if (index < 0 || index >= grid.Columns.Count) continue;
            grid.Columns[index].Visibility = hide ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}
