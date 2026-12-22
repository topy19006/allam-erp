using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// بند ٢٧: هيكل تحميل بدل الدوّار — صفوف رمادية بنفس شكل الجدول اللي جاي،
/// بتنوّر وتطفي بهدوء عشان الشاشة تبان بتجهّز مش واقفة.
/// </summary>
public sealed class Skeleton : Border
{
    public static readonly DependencyProperty RowsProperty = DependencyProperty.Register(
        nameof(Rows), typeof(int), typeof(Skeleton), new PropertyMetadata(7, OnRowsChanged));

    public static readonly DependencyProperty RowHeightProperty = DependencyProperty.Register(
        nameof(RowHeight), typeof(double), typeof(Skeleton), new PropertyMetadata(34d, OnRowsChanged));

    private readonly StackPanel _panel = new();
    private Storyboard? _shimmer;

    public Skeleton()
    {
        CornerRadius = new CornerRadius(14);
        Padding = new Thickness(14);
        SetResourceReference(BackgroundProperty, "CardBrush");
        SetResourceReference(BorderBrushProperty, "BorderBrushSoft");
        BorderThickness = new Thickness(1);
        Child = _panel;
        Build();
        Loaded += (_, _) => StartShimmer();
        Unloaded += (_, _) => StopShimmer();
    }

    public int Rows
    {
        get => (int)GetValue(RowsProperty);
        set => SetValue(RowsProperty, value);
    }

    public double RowHeight
    {
        get => (double)GetValue(RowHeightProperty);
        set => SetValue(RowHeightProperty, value);
    }

    private static void OnRowsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        (d as Skeleton)?.Build();

    private void Build()
    {
        _panel.Children.Clear();
        var count = Math.Max(1, Rows);

        // سطر عنوان أعرض شوية، وبعده صفوف الجدول.
        _panel.Children.Add(Bar(RowHeight, 0.55));
        for (var index = 0; index < count; index++)
        {
            _panel.Children.Add(Bar(RowHeight, index == count - 1 ? 0.8 : 1));
        }
    }

    private UIElement Bar(double height, double widthShare)
    {
        var bar = new Border
        {
            Height = height,
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(0, 6, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Opacity = 0.7
        };
        if (widthShare < 1)
        {
            bar.HorizontalAlignment = HorizontalAlignment.Right;
            bar.Width = 220 * widthShare + 60;
        }

        bar.SetResourceReference(BackgroundProperty, "Surface2Brush");
        return bar;
    }

    private void StartShimmer()
    {
        if (_shimmer is not null) return;

        var pulse = new DoubleAnimation(0.45, 0.95, TimeSpan.FromMilliseconds(900))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };

        _shimmer = new Storyboard();
        _shimmer.Children.Add(pulse);
        Storyboard.SetTarget(pulse, this);
        Storyboard.SetTargetProperty(pulse, new PropertyPath(OpacityProperty));
        _shimmer.Begin(this, true);
    }

    private void StopShimmer()
    {
        _shimmer?.Stop(this);
        _shimmer = null;
        Opacity = 1;
    }
}
