using System.Globalization;
using AllamErp.Wpf.Formatting;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// دونات نسبة: قوس أخضر للنسبة السليمة وقوس أحمر للعيوب، وفي النص نسبة مكتوبة،
/// فتعرف حالة الأمر من الشكل قبل ما تقرا الرقم.
/// </summary>
public sealed class MeterDonut : Grid
{
    public static readonly DependencyProperty PercentProperty =
        DependencyProperty.Register(nameof(Percent), typeof(double), typeof(MeterDonut),
            new PropertyMetadata(0d, OnVisualChanged, CoercePercent));

    public static readonly DependencyProperty CaptionProperty =
        DependencyProperty.Register(nameof(Caption), typeof(string), typeof(MeterDonut),
            new PropertyMetadata(string.Empty, OnVisualChanged));

    public static readonly DependencyProperty ThicknessValueProperty =
        DependencyProperty.Register(nameof(ThicknessValue), typeof(double), typeof(MeterDonut),
            new PropertyMetadata(9d, OnVisualChanged));

    private readonly Path _good = new();
    private readonly Path _bad = new();
    private readonly TextBlock _value = new();
    private readonly TextBlock _caption = new();

    public MeterDonut()
    {
        Width = 76;
        Height = 76;

        _good.StrokeThickness = ThicknessValue;
        _good.StrokeStartLineCap = PenLineCap.Round;
        _good.StrokeEndLineCap = PenLineCap.Round;
        _good.SetResourceReference(Shape.StrokeProperty, "PrimaryBrush");

        _bad.StrokeThickness = ThicknessValue;
        _bad.StrokeStartLineCap = PenLineCap.Round;
        _bad.StrokeEndLineCap = PenLineCap.Round;
        _bad.SetResourceReference(Shape.StrokeProperty, "DangerBrush");

        _value.FontSize = 15;
        _value.FontWeight = FontWeights.Bold;
        _value.HorizontalAlignment = HorizontalAlignment.Center;
        _value.VerticalAlignment = VerticalAlignment.Center;
        _value.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");

        _caption.FontSize = 11;
        _caption.HorizontalAlignment = HorizontalAlignment.Center;
        _caption.Margin = new Thickness(0, 26, 0, 0);
        _caption.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryInkBrush");

        Children.Add(_good);
        Children.Add(_bad);
        Children.Add(_value);
        Children.Add(_caption);

        SizeChanged += (_, _) => Redraw();
        Loaded += (_, _) => Redraw();
        Redraw();
    }

    /// <summary>النسبة من ٠ لـ١٠٠ — الجزء الأحمر هو ١٠٠ ناقص النسبة.</summary>
    public double Percent
    {
        get => (double)GetValue(PercentProperty);
        set => SetValue(PercentProperty, value);
    }

    /// <summary>سطر تحت النسبة، زي «سليم» أو «عيوب».</summary>
    public string Caption
    {
        get => (string)GetValue(CaptionProperty);
        set => SetValue(CaptionProperty, value);
    }

    /// <summary>تخانة القوس.</summary>
    public double ThicknessValue
    {
        get => (double)GetValue(ThicknessValueProperty);
        set => SetValue(ThicknessValueProperty, value);
    }

    private static object CoercePercent(DependencyObject d, object value) =>
        Math.Clamp((double)value, 0d, 100d);

    private static void OnVisualChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((MeterDonut)d).Redraw();

    private void Redraw()
    {
        var size = Math.Min(ActualWidth > 0 ? ActualWidth : Width, ActualHeight > 0 ? ActualHeight : Height);
        if (double.IsNaN(size) || size <= 0) size = 76;

        var radius = (size / 2) - (ThicknessValue / 2) - 1;
        var center = new Point(size / 2, size / 2);

        _good.StrokeThickness = ThicknessValue;
        _bad.StrokeThickness = ThicknessValue;

        var percent = Percent;
        _good.Data = percent >= 99.95 ? FullCircle(center, radius) : Arc(center, radius, 0, percent);
        _bad.Data = percent >= 99.95 ? null : Arc(center, radius, percent, 100);

        _value.Text = ArFormat.Percent((decimal)percent, "N0");
        // نسبة LTR عشان تطلع "5%" مش "%5" جوه حاوية RTL
        _value.FlowDirection = FlowDirection.LeftToRight;
        _caption.Text = Caption;
    }

    private static Geometry FullCircle(Point center, double radius) =>
        new EllipseGeometry(center, radius, radius);

    /// <summary>قوس من نسبة البداية لنسبة النهاية (٩٠ درجة = ربع لفة، والبداية فوق).</summary>
    private static Geometry Arc(Point center, double radius, double fromPercent, double toPercent)
    {
        var sweep = Math.Max(0, Math.Min(360, (toPercent - fromPercent) * 3.6));
        if (sweep <= 0.01 || radius <= 0) return Geometry.Empty;

        static Point PointAt(Point c, double r, double angle)
        {
            var radians = (angle - 90) * Math.PI / 180;
            return new Point(c.X + (r * Math.Cos(radians)), c.Y + (r * Math.Sin(radians)));
        }

        var startAngle = fromPercent * 3.6;
        var start = PointAt(center, radius, startAngle);
        var end = PointAt(center, radius, startAngle + sweep);

        var figure = new PathFigure { StartPoint = start, IsClosed = false, IsFilled = false };
        figure.Segments.Add(new ArcSegment(end, new Size(radius, radius), 0, sweep > 180,
            SweepDirection.Clockwise, true));

        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        geometry.Freeze();
        return geometry;
    }
}
