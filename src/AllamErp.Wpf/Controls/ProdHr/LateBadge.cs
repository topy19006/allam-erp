using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AllamErp.Wpf.Controls.ProdHr;

/// <summary>
/// شارة تأخير واحدة بنفس الشكل في كل شاشات الإنتاج: «متأخر ٣ أيام».
/// بتختفي لو مفيش تأخير، فالشاشة بتنضف لوحدها.
/// </summary>
public sealed class LateBadge : Border
{
    public static readonly DependencyProperty DaysProperty = DependencyProperty.Register(
        nameof(Days), typeof(int), typeof(LateBadge), new PropertyMetadata(0, OnChanged));

    private readonly TextBlock _text = new();

    public LateBadge()
    {
        CornerRadius = new CornerRadius(999);
        Padding = new Thickness(8, 2, 8, 2);
        VerticalAlignment = VerticalAlignment.Center;
        HorizontalAlignment = HorizontalAlignment.Right;
        SetResourceReference(BackgroundProperty, "DangerSoftBrush");

        _text.FontSize = 11;
        _text.FontWeight = FontWeights.SemiBold;
        _text.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
        Child = _text;
        Refresh();
    }

    public int Days { get => (int)GetValue(DaysProperty); set => SetValue(DaysProperty, value); }

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => (d as LateBadge)?.Refresh();

    private void Refresh()
    {
        if (Days <= 0)
        {
            Visibility = Visibility.Collapsed;
            return;
        }

        Visibility = Visibility.Visible;
        _text.Text = Days == 1 ? "متأخر يوم" : Days == 2 ? "متأخر يومين" : $"متأخر {Days} أيام";
    }
}
