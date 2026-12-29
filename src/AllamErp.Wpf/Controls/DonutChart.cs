using System.Collections;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Media;

namespace AllamErp.Wpf.Controls;

/// <summary>قطعة في رسم الدونات: اسم، قيمة، ولون جاي من توكنز الشاشة.</summary>
public sealed class DonutSlice
{
    public DonutSlice(string label, double value, Brush brush)
    {
        Label = label;
        Value = value;
        Brush = brush;
    }

    public string Label { get; }
    public double Value { get; }
    public Brush Brush { get; }
}

/// <summary>
/// بند ١٨١: دونات حسب السبب. بيرسم حلقة مقسومة بنسبة كل قيمة، والفراغ في النص بيفضل للشاشة
/// عشان تحط فيه الإجمالي. مفيش ألوان جوه الكنترول — كل قطعة بتيجي بلونها من التوكنز.
/// </summary>
public sealed class DonutChart : FrameworkElement
{
    public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
        nameof(ItemsSource), typeof(IEnumerable), typeof(DonutChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BaseBrushProperty = DependencyProperty.Register(
        nameof(BaseBrush), typeof(Brush), typeof(DonutChart),
        new FrameworkPropertyMetadata(Brushes.Transparent, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty RingThicknessProperty = DependencyProperty.Register(
        nameof(RingThickness), typeof(double), typeof(DonutChart),
        new FrameworkPropertyMetadata(26d, FrameworkPropertyMetadataOptions.AffectsRender));

    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public Brush? BaseBrush
    {
        get => (Brush?)GetValue(BaseBrushProperty);
        set => SetValue(BaseBrushProperty, value);
    }

    public double RingThickness
    {
        get => (double)GetValue(RingThicknessProperty);
        set => SetValue(RingThicknessProperty, value);
    }

    /// <summary>
    /// الـViewModel بيعمل Clear() + Add() على نفس الكولكشن، فالقيمة مابتتغيّرش والرسم مابيتحدّثش
    /// (الكارت كان بيفضل فاضي). الاشتراك في CollectionChanged بيخلي الرسم يتبع المحتوى.
    /// </summary>
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == ItemsSourceProperty)
        {
            if (e.OldValue is INotifyCollectionChanged oldItems) oldItems.CollectionChanged -= OnItemsChanged;
            if (e.NewValue is INotifyCollectionChanged newItems) newItems.CollectionChanged += OnItemsChanged;
        }

        InvalidateVisual();
    }

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e) => InvalidateVisual();

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 4) return;

        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var outer = size / 2 - 1;
        var inner = Math.Max(0, outer - Math.Max(6, RingThickness));

        if (BaseBrush is not null)
        {
            var ring = new CombinedGeometry(GeometryCombineMode.Exclude,
                new EllipseGeometry(center, outer, outer), new EllipseGeometry(center, inner, inner));
            ring.Freeze();
            dc.DrawGeometry(BaseBrush, null, ring);
        }

        var slices = new List<DonutSlice>();
        if (ItemsSource is not null)
        {
            foreach (var item in ItemsSource)
                if (item is DonutSlice slice && slice.Value > 0) slices.Add(slice);
        }

        var total = slices.Sum(s => s.Value);
        if (total <= 0) return;

        var clip = new CombinedGeometry(GeometryCombineMode.Exclude,
            new EllipseGeometry(center, outer, outer), new EllipseGeometry(center, inner, inner));
        clip.Freeze();
        dc.PushClip(clip);

        var angle = -90d;
        foreach (var slice in slices)
        {
            var sweep = 360d * slice.Value / total;
            var gap = Math.Min(1.6d, sweep / 4);
            var from = angle + gap;
            var to = angle + sweep - gap;
            if (to > from)
            {
                var geometry = Pie(center, outer, from, to);
                dc.DrawGeometry(slice.Brush, null, geometry);
            }

            angle += sweep;
        }

        dc.Pop();
    }

    private static Geometry Pie(Point center, double radius, double fromAngle, double toAngle)
    {
        Point At(double degrees)
        {
            var radians = degrees * Math.PI / 180d;
            return new Point(center.X + radius * Math.Cos(radians), center.Y + radius * Math.Sin(radians));
        }

        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(center, true, true);
            context.LineTo(At(fromAngle), true, false);
            context.ArcTo(At(toAngle), new Size(radius, radius), 0, toAngle - fromAngle > 180,
                SweepDirection.Clockwise, true, false);
            context.LineTo(center, true, false);
        }

        geometry.Freeze();
        return geometry;
    }
}
