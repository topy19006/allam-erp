using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// «لا توجد بيانات» جوه أي جدول فاضي — بدل ما الشاشة تسيب فراغ أبيض من غير كلام.
///
/// الاستخدام في XAML:
///   &lt;DataGrid controls:EmptyState.Message="مفيش طلبات شراء داخلي — اضغط «طلب جديد» فوق" ... /&gt;
///
/// الرسالة بتتحط في نص الجدول، وبتظهر وتختفي لوحدها مع تغيّر عدد الصفوف،
/// فمش محتاج تربطها بأي خاصية في الـViewModel.
/// </summary>
public static class EmptyState
{
    public static readonly DependencyProperty MessageProperty = DependencyProperty.RegisterAttached(
        "Message", typeof(string), typeof(EmptyState), new PropertyMetadata(null, OnMessageChanged));

    public static void SetMessage(DependencyObject element, string? value) => element.SetValue(MessageProperty, value);

    public static string? GetMessage(DependencyObject element) => (string?)element.GetValue(MessageProperty);

    private static readonly DependencyProperty OverlayProperty = DependencyProperty.RegisterAttached(
        "Overlay", typeof(TextBlock), typeof(EmptyState), new PropertyMetadata(null));

    private static void OnMessageChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid grid) return;
        if (e.NewValue is not string message || string.IsNullOrWhiteSpace(message)) return;

        grid.Loaded -= OnGridLoaded;
        grid.Loaded += OnGridLoaded;
        if (grid.IsLoaded) Attach(grid, message);
    }

    private static void OnGridLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not DataGrid grid) return;
        var message = GetMessage(grid);
        if (!string.IsNullOrWhiteSpace(message)) Attach(grid, message!);
    }

    private static void Attach(DataGrid grid, string message)
    {
        if (grid.GetValue(OverlayProperty) is TextBlock existing)
        {
            existing.Text = message;
            Update(existing, grid);
            return;
        }

        if (grid.Parent is not Panel host) return;

        var overlay = new TextBlock
        {
            Text = message,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(24, 0, 24, 0),
            IsHitTestVisible = false,
            FontSize = 13,
            Foreground = (Brush?)Application.Current?.TryFindResource("SecondaryInkBrush") ?? Brushes.Gray,
        };

        // نفس مكان الجدول بالظبط، فوقه — فالرسالة بتقع في نص الجدول مش في سطر صغير.
        if (host is Grid parentGrid)
        {
            Grid.SetRow(overlay, Grid.GetRow(grid));
            Grid.SetColumn(overlay, Grid.GetColumn(grid));
            if (Grid.GetRowSpan(grid) > 1) Grid.SetRowSpan(overlay, Grid.GetRowSpan(grid));
            if (Grid.GetColumnSpan(grid) > 1) Grid.SetColumnSpan(overlay, Grid.GetColumnSpan(grid));
        }
        else if (host is DockPanel dock)
        {
            DockPanel.SetDock(overlay, DockPanel.GetDock(grid));
        }

        host.Children.Add(overlay);
        grid.SetValue(OverlayProperty, overlay);
        overlay.Tag = grid;

        grid.ItemContainerGenerator.ItemsChanged += (_, _) => Update(overlay, grid);
        if (grid.ItemsSource is INotifyCollectionChanged incc)
            incc.CollectionChanged += (_, _) => Update(overlay, grid);

        Update(overlay, grid);
    }

    private static void Update(TextBlock overlay, DataGrid grid)
    {
        var empty = grid.Items.Count == 0;
        overlay.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        // الجدول نفسه بيفضل زي ما هو — بس بنخلي العناوين تبان فوق الرسالة.
        Panel.SetZIndex(overlay, 10);
    }
}
