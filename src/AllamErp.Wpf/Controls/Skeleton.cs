using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AllamErp.Wpf.Controls;

/// <summary>شكل الهيكل الرمادي: جدول (صفوف وأعمدة) أو كارت (عنوان + رقم + سطور).</summary>
public enum SkeletonVariant
{
    Table,
    Card
}

/// <summary>
/// بند ٢٧: هيكل تحميل بدل الفراغ الأبيض — أعمدة رمادية بنفس شكل الجدول أو الكارت اللي جاي،
/// وموجة ضوء واحدة بتعدّي عليها بهدوء عشان الشاشة تبان بتجهّز مش واقفة.
///
/// الموجة Transform بس (TranslateTransform على شريط واحد فوق الأعمدة)، ومقصوصة جوه الهيكل،
/// فمفيش re-layout لكل عمود ومفيش أكتر من عنصر متحرك واحد لكل هيكل.
/// في وضع «تقليل الحركة»: نفس الأعمدة بالظبط، من غير موجة.
/// </summary>
public sealed class Skeleton : Border
{
    public static readonly DependencyProperty RowsProperty = DependencyProperty.Register(
        nameof(Rows), typeof(int), typeof(Skeleton), new PropertyMetadata(7, OnShapeChanged));

    public static readonly DependencyProperty RowHeightProperty = DependencyProperty.Register(
        nameof(RowHeight), typeof(double), typeof(Skeleton), new PropertyMetadata(34d, OnShapeChanged));

    public static readonly DependencyProperty VariantProperty = DependencyProperty.Register(
        nameof(Variant), typeof(SkeletonVariant), typeof(Skeleton),
        new PropertyMetadata(SkeletonVariant.Table, OnShapeChanged));

    private static readonly double[] Columns = { 1.6, 2.4, 1.4, 1.0 };

    private readonly Grid _root = new();
    private readonly StackPanel _panel = new();
    private readonly Border _band;
    private readonly TranslateTransform _bandSlide = new();
    private Storyboard? _sweep;
    private bool _held;

    public Skeleton()
    {
        CornerRadius = new CornerRadius(14);
        Padding = new Thickness(14);
        SetResourceReference(BackgroundProperty, "CardBrush");
        SetResourceReference(BorderBrushProperty, "BorderBrushSoft");
        BorderThickness = new Thickness(1);

        _root.ClipToBounds = true;

        _band = new Border
        {
            Width = 220,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Stretch,
            IsHitTestVisible = false,
            RenderTransform = _bandSlide
        };

        _root.Children.Add(_panel);
        _root.Children.Add(_band);
        Child = _root;

        Build();

        Loaded += (_, _) => StartSweep();
        Unloaded += (_, _) => StopSweep();
        SizeChanged += (_, _) =>
        {
            if (!IsLoaded) return;
            StopSweep();
            StartSweep();
        };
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

    public SkeletonVariant Variant
    {
        get => (SkeletonVariant)GetValue(VariantProperty);
        set => SetValue(VariantProperty, value);
    }

    private static void OnShapeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        (d as Skeleton)?.Build();

    private void Build()
    {
        _panel.Children.Clear();

        if (Variant == SkeletonVariant.Card)
        {
            BuildCard();
            return;
        }

        // سطر عنوان أعرض شوية، وبعده صفوف الجدول
        _panel.Children.Add(Block(Math.Max(10, RowHeight * 0.34), 180));
        var count = Math.Max(1, Rows);
        for (var index = 0; index < count; index++)
        {
            _panel.Children.Add(Row());
        }
    }

    private void BuildCard()
    {
        _panel.Children.Add(Block(Math.Max(9, RowHeight * 0.32), 140));
        _panel.Children.Add(Block(Math.Max(16, RowHeight * 0.86), 190, 12));
        _panel.Children.Add(Block(Math.Max(8, RowHeight * 0.3), 220, 10));
        _panel.Children.Add(Block(Math.Max(8, RowHeight * 0.3), 160, 6));
    }

    private FrameworkElement Row()
    {
        var grid = new Grid { Height = Math.Max(18, RowHeight) };

        for (var column = 0; column < Columns.Length; column++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Columns[column], GridUnitType.Star) });

            var bar = Bar(Math.Max(7, RowHeight * 0.38));
            bar.Margin = new Thickness(column == 0 ? 0 : 10, 0, 10, 0);
            Grid.SetColumn(bar, column);
            grid.Children.Add(bar);
        }

        return grid;
    }

    private FrameworkElement Block(double height, double width, double topMargin = 0)
    {
        var bar = Bar(height);
        bar.Width = width;
        bar.Margin = new Thickness(0, topMargin, 0, 0);
        bar.HorizontalAlignment = HorizontalAlignment.Right;
        return bar;
    }

    private static Border Bar(double height)
    {
        var bar = new Border
        {
            Height = height,
            CornerRadius = new CornerRadius(Math.Min(8, height / 2)),
            VerticalAlignment = VerticalAlignment.Center
        };
        bar.SetResourceReference(BackgroundProperty, "Surface2Brush");
        return bar;
    }

    private void StartSweep()
    {
        if (_sweep is not null || !Effects.Enabled) return;

        var band = Math.Max(80, Effects.Number("FxSkeletonBand", 220));
        var width = ActualWidth > 0 ? ActualWidth : 640;

        _band.Width = band;
        _band.Background = Effects.Brush("FxSkeletonSweepBrush");

        // الموجة بتمشي مع اتجاه القراءة: في العربي (RTL) بتدخل من اليمين وتخرج شمال،
        // زي ما بتدخل من الشمال وتخرج يمين في LTR. الإشارة بتتحسب من FlowDirection
        // مش رقم ثابت، عشان الحركة تفضل صح لو التطبيق اتشغّل LTR.
        //
        // الإزاحة بتتحسب من مكان الشريط الحقيقي مش من صفر: WPF بيعكس محاذاة
        // HorizontalAlignment.Left في RTL، فالشريط بيقف على اليمين — والإزاحة من
        // صفر كانت بتخليه يبدأ من نص الهيكل ويخرج بره اليمين بدل ما يعدّي مرة واحدة.
        _bandSlide.BeginAnimation(TranslateTransform.XProperty, null);
        _bandSlide.X = 0;
        var rtl = FlowDirection == System.Windows.FlowDirection.RightToLeft;
        var baseX = BandBaseX(rtl ? width - band : 0);
        var from = (rtl ? width + band : -band) - baseX;
        var to = (rtl ? -band : width + band) - baseX;
        _bandSlide.X = from;

        var animation = new DoubleAnimation(from, to, Effects.Time("FxSkeletonSweep", 1400))
        {
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };

        var storyboard = new Storyboard();
        storyboard.Children.Add(animation);
        Storyboard.SetTarget(animation, _band);
        Storyboard.SetTargetProperty(animation, new PropertyPath("(UIElement.RenderTransform).(TranslateTransform.X)"));

        // ميزانية الحركة: هيكل واحد = عنصر متحرك واحد
        if (!Effects.TryEnter())
        {
            _band.Visibility = Visibility.Collapsed;
            return;
        }

        _held = true;
        try
        {
            storyboard.Begin(_band, true);
            _sweep = storyboard;
        }
        catch (InvalidOperationException)
        {
            // عنصر مش متحمّل في نافذة (اختبار/أداة): نسيب الهيكل ثابت من غير ما نكسر الشاشة
            _sweep = null;
            _held = false;
            Effects.Leave();
            _band.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>
    /// مكان الشريط الأساسي (قبل الإزاحة) جوه الهيكل — بيتقاس من الشجرة المرسومة،
    /// عشان يبقى صح في LTR وRTL من غير ما نفترض اتجاه المحاذاة.
    /// </summary>
    private double BandBaseX(double fallback)
    {
        try
        {
            return _band.TranslatePoint(new Point(0, 0), this).X;
        }
        catch (InvalidOperationException)
        {
            // مش متحمّل في شجرة (اختبار/أداة): نرجع التقدير الحسابي
            return fallback;
        }
    }

    private void StopSweep()
    {
        if (_sweep is not null)
        {
            _sweep.Stop(_band);
            _sweep = null;
        }

        if (_held)
        {
            _held = false;
            Effects.Leave();
        }
    }
}
