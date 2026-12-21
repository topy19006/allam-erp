using System.Globalization;
using System.Windows;
using System.Collections.Specialized;
using System.Windows.Media;

namespace AllamErp.Wpf.Controls;

/// <summary>Small trend line drawn beside a KPI value.</summary>
public sealed class Sparkline : FrameworkElement
{
    public static readonly DependencyProperty PointsProperty = DependencyProperty.Register(
        nameof(Points), typeof(IReadOnlyList<double>), typeof(Sparkline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(Sparkline),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<double>? Points
    {
        get => (IReadOnlyList<double>?)GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property != PointsProperty) return;
        if (e.OldValue is INotifyCollectionChanged oldCollection)
            oldCollection.CollectionChanged -= OnPointsChanged;
        if (e.NewValue is INotifyCollectionChanged newCollection)
            newCollection.CollectionChanged += OnPointsChanged;
        InvalidateVisual();
    }

    private void OnPointsChanged(object? sender, NotifyCollectionChangedEventArgs e) => InvalidateVisual();

    public Brush Stroke
    {
        get => (Brush)GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var points = Points;
        if (points is null || points.Count < 2 || ActualWidth <= 0 || ActualHeight <= 0) return;

        var max = points.Max();
        var min = points.Min();
        var span = max - min;
        if (span <= 0) span = 1;

        var pen = new Pen(Stroke, 1.6) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        var figure = new PathFigure { StartPoint = Map(points, 0, min, span), IsClosed = false };
        for (var i = 1; i < points.Count; i++)
        {
            figure.Segments.Add(new LineSegment(Map(points, i, min, span), true));
        }

        var geometry = new PathGeometry(new[] { figure });
        drawingContext.DrawGeometry(null, pen, geometry);
    }

    private Point Map(IReadOnlyList<double> points, int index, double min, double span)
    {
        var x = ActualWidth * index / (points.Count - 1);
        var y = ActualHeight - 2 - (ActualHeight - 4) * (points[index] - min) / span;
        return new Point(x, y);
    }
}

/// <summary>Smooth area chart with a highlighted point and a dark tooltip.</summary>
public sealed class AreaChart : FrameworkElement
{
    public static readonly DependencyProperty PointsProperty = DependencyProperty.Register(
        nameof(Points), typeof(IReadOnlyList<double>), typeof(AreaChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LabelsProperty = DependencyProperty.Register(
        nameof(Labels), typeof(IReadOnlyList<string>), typeof(AreaChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TooltipsProperty = DependencyProperty.Register(
        nameof(Tooltips), typeof(IReadOnlyList<string>), typeof(AreaChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LineBrushProperty = DependencyProperty.Register(
        nameof(LineBrush), typeof(Brush), typeof(AreaChart),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(0x14, 0x65, 0x4A)), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MutedBrushProperty = DependencyProperty.Register(
        nameof(MutedBrush), typeof(Brush), typeof(AreaChart),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80)), FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<double>? Points
    {
        get => (IReadOnlyList<double>?)GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == PointsProperty)
        {
            if (e.OldValue is INotifyCollectionChanged oldCollection)
                oldCollection.CollectionChanged -= OnPointsChanged;
            if (e.NewValue is INotifyCollectionChanged newCollection)
                newCollection.CollectionChanged += OnPointsChanged;
        }

        InvalidateVisual();
    }

    private void OnPointsChanged(object? sender, NotifyCollectionChangedEventArgs e) => InvalidateVisual();

    public IReadOnlyList<string>? Labels
    {
        get => (IReadOnlyList<string>?)GetValue(LabelsProperty);
        set => SetValue(LabelsProperty, value);
    }

    public IReadOnlyList<string>? Tooltips
    {
        get => (IReadOnlyList<string>?)GetValue(TooltipsProperty);
        set => SetValue(TooltipsProperty, value);
    }

    public Brush LineBrush
    {
        get => (Brush)GetValue(LineBrushProperty);
        set => SetValue(LineBrushProperty, value);
    }

    public Brush MutedBrush
    {
        get => (Brush)GetValue(MutedBrushProperty);
        set => SetValue(MutedBrushProperty, value);
    }

    private static readonly FontFamily ArabicFont = new("/AllamErp;component/Assets/Fonts/#Tajawal");

    protected override void OnRender(DrawingContext dc)
    {
        var values = Points;
        if (values is null || values.Count < 2 || ActualWidth <= 20 || ActualHeight <= 40) return;

        const double padX = 12;
        const double padTop = 42;
        const double padBottom = 28;
        var plotWidth = ActualWidth - padX * 2;
        var plotHeight = ActualHeight - padTop - padBottom;
        if (plotHeight <= 0) return;

        var max = values.Max();
        if (max <= 0) max = 1;
        var peak = values.Max() * 1.18;

        var pts = new Point[values.Count];
        for (var i = 0; i < values.Count; i++)
        {
            var x = padX + plotWidth * i / (values.Count - 1);
            var y = padTop + plotHeight - plotHeight * values[i] / peak;
            pts[i] = new Point(x, y);
        }

        var line = BuildSmooth(pts, false);
        var area = BuildSmooth(pts, true);
        var fill = new LinearGradientBrush(
            Color.FromArgb(0x38, 0x14, 0x65, 0x4A),
            Color.FromArgb(0x00, 0x14, 0x65, 0x4A), 90);
        dc.DrawGeometry(fill, null, area);
        dc.DrawGeometry(null, new Pen(LineBrush, 2.2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, line);

        // Axis labels
        var labels = Labels;
        if (labels is not null)
        {
            for (var i = 0; i < labels.Count && i < pts.Length; i++)
            {
                var text = Text(labels[i], 10, MutedBrush, FontWeights.Normal);
                dc.DrawText(text, new Point(pts[i].X - text.Width / 2, ActualHeight - padBottom + 8));
            }
        }

        DrawAxis(dc, values, padTop, plotHeight, padX, plotWidth);

        // Tooltip on the highest point
        var highlight = Array.IndexOf(values.ToArray(), values.Max());
        var anchor = pts[highlight];
        var tooltip = Tooltips is not null && highlight < Tooltips.Count ? Tooltips[highlight] : null;
        if (tooltip is null) return;

        var lines = tooltip.Split('\n');
        var texts = lines.Select(l => Text(l, 10.5, Brushes.White, FontWeights.SemiBold)).ToArray();
        const double lineHeight = 16;
        var boxWidth = texts.Max(t => t.Width) + 22;
        var boxHeight = texts.Length * lineHeight + 12;
        var boxX = Math.Clamp(anchor.X - boxWidth / 2, 4, Math.Max(4, ActualWidth - boxWidth - 4));
        var boxY = Math.Max(2, anchor.Y - boxHeight - 12);

        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1A)), null,
            new Rect(boxX, boxY, boxWidth, boxHeight), 8, 8);
        var textY = boxY + 6;
        foreach (var text in texts)
        {
            dc.DrawText(text, new Point(boxX + (boxWidth - text.Width) / 2, textY));
            textY += lineHeight;
        }
    }

    /// <summary>Right-hand value axis with four grid lines, plus a dot on every point.</summary>
    private void DrawAxis(DrawingContext dc, IReadOnlyList<double> values, double padTop, double plotHeight,
        double padX, double plotWidth)
    {
        var peak = values.Max() * 1.18;
        var steps = 4;
        var pen = new Pen(new SolidColorBrush(Color.FromArgb(0x40, 0x6B, 0x61, 0x54)), 1)
        {
            DashStyle = new DashStyle(new double[] { 3, 4 }, 0)
        };

        for (var i = 0; i <= steps; i++)
        {
            var value = peak * i / steps;
            var y = padTop + plotHeight - plotHeight * i / steps;
            dc.DrawLine(pen, new Point(padX, y), new Point(padX + plotWidth, y));

            var label = Text(((int)Math.Round(value)).ToString("N0"), 9.5, MutedBrush, FontWeights.Normal);
            dc.DrawText(label, new Point(ActualWidth - label.Width - 2, y - label.Height - 1));
        }

        var dotFill = new SolidColorBrush(Color.FromRgb(0xFF, 0xFC, 0xF6));
        var dotPen = new Pen(LineBrush, 1.6);
        foreach (var value in values)
        {
            var index = Array.IndexOf(values.ToArray(), value);
            var x = padX + plotWidth * index / Math.Max(1, values.Count - 1);
            var y = padTop + plotHeight - plotHeight * value / peak;
            dc.DrawEllipse(dotFill, dotPen, new Point(x, y), 3.4, 3.4);
        }
    }

    private FormattedText Text(string value, double size, Brush brush, FontWeight weight) =>
        new(value, CultureInfo.GetCultureInfo("ar-EG"), FlowDirection.RightToLeft,
            new Typeface(ArabicFont, FontStyles.Normal, weight, FontStretches.Normal), size, brush, 1.0);

    private static Geometry BuildSmooth(IReadOnlyList<Point> pts, bool closeToBottom)
    {
        var figure = new PathFigure { IsClosed = closeToBottom, IsFilled = closeToBottom };
        if (closeToBottom)
        {
            figure.StartPoint = new Point(pts[0].X, pts[^1].Y + 200);
            figure.Segments.Add(new LineSegment(pts[0], true));
        }
        else
        {
            figure.StartPoint = pts[0];
        }

        for (var i = 0; i < pts.Count - 1; i++)
        {
            var p0 = i == 0 ? pts[0] : pts[i - 1];
            var p1 = pts[i];
            var p2 = pts[i + 1];
            var p3 = i + 2 < pts.Count ? pts[i + 2] : pts[^1];

            var c1 = new Point(p1.X + (p2.X - p0.X) / 6, p1.Y + (p2.Y - p0.Y) / 6);
            var c2 = new Point(p2.X - (p3.X - p1.X) / 6, p2.Y - (p3.Y - p1.Y) / 6);
            figure.Segments.Add(new BezierSegment(c1, c2, p2, true));
        }

        if (closeToBottom)
        {
            figure.Segments.Add(new LineSegment(new Point(pts[^1].X, pts[^1].Y + 200), true));
        }

        return new PathGeometry(new[] { figure });
    }
}
