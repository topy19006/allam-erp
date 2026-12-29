using System.Collections;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Media;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// بند ١٧٩: خطين على نفس الرسم — الفترة الحالية والفترة اللي قبلها.
/// الألوان بتيجي من الشاشة (DynamicResource) والكنترول بيرسم بس، عشان يفضل متوافق مع الوضع الليلي.
/// </summary>
public sealed class LineChart : FrameworkElement
{
    public static readonly DependencyProperty FirstPointsProperty = DependencyProperty.Register(
        nameof(FirstPoints), typeof(IEnumerable), typeof(LineChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SecondPointsProperty = DependencyProperty.Register(
        nameof(SecondPoints), typeof(IEnumerable), typeof(LineChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FirstBrushProperty = DependencyProperty.Register(
        nameof(FirstBrush), typeof(Brush), typeof(LineChart),
        new FrameworkPropertyMetadata(Brushes.SeaGreen, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SecondBrushProperty = DependencyProperty.Register(
        nameof(SecondBrush), typeof(Brush), typeof(LineChart),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(
        nameof(GridBrush), typeof(Brush), typeof(LineChart),
        new FrameworkPropertyMetadata(Brushes.LightGray, FrameworkPropertyMetadataOptions.AffectsRender));

    public IEnumerable? FirstPoints
    {
        get => (IEnumerable?)GetValue(FirstPointsProperty);
        set => SetValue(FirstPointsProperty, value);
    }

    public IEnumerable? SecondPoints
    {
        get => (IEnumerable?)GetValue(SecondPointsProperty);
        set => SetValue(SecondPointsProperty, value);
    }

    public Brush? FirstBrush
    {
        get => (Brush?)GetValue(FirstBrushProperty);
        set => SetValue(FirstBrushProperty, value);
    }

    public Brush? SecondBrush
    {
        get => (Brush?)GetValue(SecondBrushProperty);
        set => SetValue(SecondBrushProperty, value);
    }

    public Brush? GridBrush
    {
        get => (Brush?)GetValue(GridBrushProperty);
        set => SetValue(GridBrushProperty, value);
    }

    /// <summary>
    /// نفس حكاية الدونات: الـViewModel بيملأ الكولكشن بعد الـbinding (Clear + Add) فالقيمة نفسها
    /// مابتتغيّرش. من غير الاشتراك ده الخط كان بيفضل فاضي.
    /// </summary>
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == FirstPointsProperty)
        {
            if (e.OldValue is INotifyCollectionChanged oldFirst) oldFirst.CollectionChanged -= OnPointsChanged;
            if (e.NewValue is INotifyCollectionChanged newFirst) newFirst.CollectionChanged += OnPointsChanged;
        }
        else if (e.Property == SecondPointsProperty)
        {
            if (e.OldValue is INotifyCollectionChanged oldSecond) oldSecond.CollectionChanged -= OnPointsChanged;
            if (e.NewValue is INotifyCollectionChanged newSecond) newSecond.CollectionChanged += OnPointsChanged;
        }

        InvalidateVisual();
    }

    private void OnPointsChanged(object? sender, NotifyCollectionChangedEventArgs e) => InvalidateVisual();

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 8 || height <= 8) return;

        var first = Numbers(FirstPoints);
        var second = Numbers(SecondPoints);
        if (first.Count == 0 && second.Count == 0) return;

        var count = Math.Max(first.Count, second.Count);
        var max = Math.Max(1d, Math.Max(first.Count > 0 ? first.Max() : 0, second.Count > 0 ? second.Max() : 0));
        var padding = 6d;

        if (GridBrush is not null)
        {
            var gridPen = new Pen(GridBrush, 1) { DashStyle = new DashStyle(new double[] { 3, 3 }, 0) };
            gridPen.Freeze();
            for (var i = 0; i <= 3; i++)
            {
                var y = padding + (height - padding * 2) * i / 3d;
                dc.DrawLine(gridPen, new Point(padding, y), new Point(width - padding, y));
            }
        }

        DrawSeries(dc, first, count, max, width, height, padding, FirstBrush, withDots: true);
        DrawSeries(dc, second, count, max, width, height, padding, SecondBrush, withDots: false);
    }

    private static void DrawSeries(DrawingContext dc, List<double> values, int count, double max,
        double width, double height, double padding, Brush? brush, bool withDots)
    {
        if (brush is null || values.Count == 0) return;

        var pen = new Pen(brush, 2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();

        Point At(int index)
        {
            var x = count <= 1
                ? width / 2
                : padding + (width - padding * 2) * index / (count - 1d);
            var y = height - padding - (height - padding * 2) * (values[index] / max);
            return new Point(x, y);
        }

        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(At(0), false, false);
            for (var i = 1; i < values.Count; i++) context.LineTo(At(i), true, false);
        }

        geometry.Freeze();
        dc.DrawGeometry(null, pen, geometry);

        if (!withDots) return;
        var dotBrush = brush;
        for (var i = 0; i < values.Count; i++) dc.DrawEllipse(dotBrush, null, At(i), 2.5, 2.5);
    }

    private static List<double> Numbers(IEnumerable? source)
    {
        var list = new List<double>();
        if (source is null) return list;
        foreach (var item in source)
        {
            if (item is null) continue;
            list.Add(Convert.ToDouble(item, System.Globalization.CultureInfo.InvariantCulture));
        }

        return list;
    }
}
