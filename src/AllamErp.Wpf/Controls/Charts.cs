using System.Globalization;
using System.Windows;
using System.Collections.Specialized;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace AllamErp.Wpf.Controls;

/// <summary>Small trend line drawn beside a KPI value.</summary>
public sealed class Sparkline : FrameworkElement
{
    /// <summary>
    /// الرسم جوه عنصر في شل RTL بيتعمله مرايا، فالنص والخطوط بتطلع معكوسة أو طالعة بره الحدود.
    /// الاتجاه هنا LeftToRight عشان الرسم يتحسب زي ما هو، وClipToBounds يقص أي نقطة بره الكارت.
    /// </summary>
    public Sparkline()
    {
        FlowDirection = FlowDirection.LeftToRight;
        ClipToBounds = true;
    }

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
    /// <summary>
    /// الشل RTL بيعمل مرايا لرسم العنصر، فأسماء الأيام تحت الشارت كانت بتطلع معكوسة
    /// («لاثلاثلا» بدل «الثلاثاء»). الرسم هنا LeftToRight عشان الـFormattedText يترسم صح.
    /// </summary>
    public AreaChart()
    {
        FlowDirection = FlowDirection.LeftToRight;
        ClipToBounds = true;
    }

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

    private Popup? _tooltip;
    private TextBlock? _tooltipText;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var values = Points;
        if (values is null || values.Count < 2) return;

        var padX = 12d;
        var plotWidth = ActualWidth - padX * 2;
        if (plotWidth <= 0) return;

        var position = e.GetPosition(this);
        var index = (int)Math.Round((position.X - padX) / plotWidth * (values.Count - 1));
        index = Math.Clamp(index, 0, values.Count - 1);

        _tooltip ??= CreateTooltip();
        var text = Tooltips is not null && index < Tooltips.Count ? Tooltips[index] : $"{(values[index]).ToString("N0", CultureInfo.InvariantCulture)}";
        if (_tooltipText is not null) _tooltipText.Text = text;

        _tooltip.HorizontalOffset = position.X - 40;
        _tooltip.VerticalOffset = Math.Max(0, position.Y - 54);
        _tooltip.IsOpen = true;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_tooltip is not null) _tooltip.IsOpen = false;
    }

    private Popup CreateTooltip()
    {
        _tooltipText = new TextBlock
        {
            Foreground = Brushes.White,
            FontFamily = ArabicFont,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center
        };

        var content = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x19, 0x15, 0x12)),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 6, 10, 6),
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                Color = Color.FromRgb(0x2C, 0x20, 0x12),
                BlurRadius = 24,
                ShadowDepth = 6,
                Opacity = 0.34,
                Direction = 270
            },
            Child = _tooltipText
        };

        return new Popup
        {
            PlacementTarget = this,
            Placement = PlacementMode.Relative,
            AllowsTransparency = true,
            IsHitTestVisible = false,
            Child = content
        };
    }

    private static readonly FontFamily ArabicFont = new("/AllamErp;component/Assets/Fonts/#Tajawal");

    protected override void OnRender(DrawingContext dc)
    {
        var values = Points;
        if (values is null || values.Count < 2 || ActualWidth <= 20 || ActualHeight <= 40) return;

        // مساحة على اليمين لأرقام المحور — قبل كده كانت الأرقام بتترسم فوق آخر نقطة وبتتقص.
        const double padLeft = 12;
        const double padRight = 66;
        const double padTop = 18;
        const double padBottom = 26;
        var plotWidth = ActualWidth - padLeft - padRight;
        var plotHeight = ActualHeight - padTop - padBottom;
        if (plotWidth <= 0 || plotHeight <= 0) return;

        var max = values.Max();
        if (max <= 0) max = 1;
        var peak = max * 1.18;
        var baseline = padTop + plotHeight;

        var pts = new Point[values.Count];
        for (var i = 0; i < values.Count; i++)
        {
            var x = padLeft + plotWidth * i / (values.Count - 1);
            var y = baseline - plotHeight * values[i] / peak;
            pts[i] = new Point(x, y);
        }

        var line = BuildSmooth(pts, false);
        var area = BuildSmooth(pts, true, baseline);

        // التدرّج والألوان من الـLineBrush نفسه، مش ألوان مكتوبة بالإيد.
        var accent = LineBrush is SolidColorBrush sb ? sb.Color : Color.FromRgb(0x0E, 0x6B, 0x4E);
        var fill = new LinearGradientBrush(
            Color.FromArgb(0x33, accent.R, accent.G, accent.B),
            Color.FromArgb(0x00, accent.R, accent.G, accent.B), 90);
        dc.DrawGeometry(fill, null, area);
        dc.DrawGeometry(null, new Pen(LineBrush, 2.2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, line);

        // أسماء الأيام تحت المحور، وسطّية على كل نقطة
        var labels = Labels;
        if (labels is not null)
        {
            for (var i = 0; i < labels.Count && i < pts.Length; i++)
            {
                var text = Text(labels[i], 10, MutedBrush, FontWeights.Normal);
                var x = Math.Clamp(pts[i].X - text.Width / 2, 0, Math.Max(0, ActualWidth - text.Width));
                dc.DrawText(text, new Point(x, ActualHeight - padBottom + 6));
            }
        }

        DrawAxis(dc, values, padTop, plotHeight, padLeft, plotWidth, peak, baseline);
    }

    /// <summary>محور القيم على اليمين + خطوط الشبكة + نقطة على كل قيمة.</summary>
    private void DrawAxis(DrawingContext dc, IReadOnlyList<double> values, double padTop, double plotHeight,
        double padLeft, double plotWidth, double peak, double baseline)
    {
        if (peak <= 0) return;

        var gridColor = MutedBrush is SolidColorBrush mb ? mb.Color : Color.FromRgb(0x7A, 0x72, 0x61);
        var pen = new Pen(new SolidColorBrush(Color.FromArgb(0x33, gridColor.R, gridColor.G, gridColor.B)), 1)
        {
            DashStyle = new DashStyle(new double[] { 3, 4 }, 0)
        };

        const int steps = 4;
        for (var i = 0; i <= steps; i++)
        {
            var value = peak * i / steps;
            var y = baseline - plotHeight * i / steps;
            dc.DrawLine(pen, new Point(padLeft, y), new Point(padLeft + plotWidth, y));

            var label = Text(((int)Math.Round(value)).ToString("N0", CultureInfo.InvariantCulture), 9.5, MutedBrush, FontWeights.Normal);
            dc.DrawText(label, new Point(padLeft + plotWidth + 10, y - label.Height / 2));
        }

        var dotFill = LineBrush;
        var dotPen = new Pen(LineBrush, 1.6);
        for (var i = 0; i < values.Count; i++)
        {
            var x = padLeft + plotWidth * i / Math.Max(1, values.Count - 1);
            var y = baseline - plotHeight * values[i] / peak;
            dc.DrawEllipse(Brushes.Transparent, dotPen, new Point(x, y), 3.4, 3.4);
            dc.DrawEllipse(dotFill, null, new Point(x, y), 1.8, 1.8);
        }
    }

    private FormattedText Text(string value, double size, Brush brush, FontWeight weight) =>
        new(value, CultureInfo.GetCultureInfo("ar-EG"), FlowDirection.RightToLeft,
            new Typeface(ArabicFont, FontStyles.Normal, weight, FontStretches.Normal), size, brush, 1.0);

    private static Geometry BuildSmooth(IReadOnlyList<Point> pts, bool closeToBottom, double baseline = 0)
    {
        var figure = new PathFigure { IsClosed = closeToBottom, IsFilled = closeToBottom };
        if (closeToBottom)
        {
            // المساحة بتتقفل على خط الأساس بتاع المحور، مش على ٢٠٠ بكسل تحت آخر نقطة.
            figure.StartPoint = new Point(pts[0].X, baseline);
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
            figure.Segments.Add(new LineSegment(new Point(pts[^1].X, baseline), true));
        }

        return new PathGeometry(new[] { figure });
    }
}
