using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using AllamErp.Wpf.Theme;

namespace AllamErp.Wpf.Views.Screens;

/// <summary>
/// حركة شاشة الرئيسية: الكروت بتدخل واحدة ورا التانية بإزاحة ١٢px وتلاشي.
///
/// الأرقام والمنحنى من محرك السبرينج في الكور (MotionTokens / SpringMotion):
/// سبرينج A = 520/38 ≈ 260ms من غير تجاوز. بيتحرك Transform وOpacity بس
/// (مفيش Width/Height/Margin بيتحركوا، فمفيش re-layout)، والكروت المتحركة
/// في اللحظة 8 — أقل من حد الـ40.
///
/// البدائل جوه المحرك نفسه: «تقليل الحركة» = مفيش حركة، وجهاز بطيء = مدد v6 (140ms)
/// بنفس الشكل — مش محتاجين نكررها هنا.
/// </summary>
public static class DashboardMotion
{
    /// <summary>بين كل كارت والتاني.</summary>
    public const int StepMs = 40;

    /// <summary>إزاحة الدخول لتحت — نفس رقم انتقال الشاشة من ورقة الحركة.</summary>
    public static readonly double OffsetY = MotionTokens.ScreenOffsetPx;

    /// <summary>الكروت بتدخل بالتتابع على سبرينج A. لو الحركة مقفولة، كل حاجة بتظهر زي ما هي.</summary>
    public static void StaggerIn(IReadOnlyList<FrameworkElement?> elements)
    {
        if (elements.Count == 0) return;

        var index = 0;
        foreach (var element in elements)
        {
            if (element is null) continue;

            // المحرك بيكتب على TranslateTransform موجود؛ بنضمن إنه موجود قبل ما نبدأ.
            var slide = element.RenderTransform as TranslateTransform;
            if (slide is null || slide.IsFrozen)
            {
                slide = new TranslateTransform();
                element.RenderTransform = slide;
            }

            var delay = index * StepMs;
            index++;

            element.Opacity = 0;
            slide.Y = OffsetY;

            SpringMotion.Attach(element, SpringProperty.Opacity, 1, SpringProfile.Surface, delay, null);
            SpringMotion.Attach(element, SpringProperty.TranslateY, 0, SpringProfile.Surface, delay, null);
        }
    }
}


/// <summary>
/// شارت أعمدة «حركة الإنتاج» في الرئيسية: عمود لكل يوم، بينمو من خط الأساس لفوق.
///
/// الحركة هنا مش layout: عنصر واحد بيرسم نفسه تاني كل إطار (Reveal)، مفيش Width/Height
/// بيتحركوا ومفيش re-measure لكل عمود، فالعدد المتحرك في اللحظة عنصر واحد بس.
/// المنحنى هو منحنى المحرك (SpringEasingFunction)، ولو الحركة مقفولة أو الجهاز بطيء
/// بيرجع لمدد v6 من ورقة الحركة — نفس الشكل.
///
/// الاتجاه LeftToRight زي AreaChart: الشل RTL بيعمل مرايا للرسم، فأسماء الأيام كانت بتطلع معكوسة.
/// </summary>
public sealed class DashboardBarChart : FrameworkElement
{
    private static readonly FontFamily ArabicFont = new("/AllamErp;component/Assets/Fonts/#Alexandria");

    public DashboardBarChart()
    {
        FlowDirection = FlowDirection.LeftToRight;
        ClipToBounds = true;
        Loaded += (_, _) => Play();
    }

    public static readonly DependencyProperty PointsProperty = DependencyProperty.Register(
        nameof(Points), typeof(IReadOnlyList<double>), typeof(DashboardBarChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LabelsProperty = DependencyProperty.Register(
        nameof(Labels), typeof(IReadOnlyList<string>), typeof(DashboardBarChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TooltipsProperty = DependencyProperty.Register(
        nameof(Tooltips), typeof(IReadOnlyList<string>), typeof(DashboardBarChart),
        new FrameworkPropertyMetadata(null));

    public static readonly DependencyProperty BarBrushProperty = DependencyProperty.Register(
        nameof(BarBrush), typeof(Brush), typeof(DashboardBarChart),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(0x0E, 0x6B, 0x4E)),
            FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MutedBrushProperty = DependencyProperty.Register(
        nameof(MutedBrush), typeof(Brush), typeof(DashboardBarChart),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80)),
            FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty RevealProperty = DependencyProperty.Register(
        nameof(Reveal), typeof(double), typeof(DashboardBarChart),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<double>? Points
    {
        get => (IReadOnlyList<double>?)GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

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

    public Brush BarBrush
    {
        get => (Brush)GetValue(BarBrushProperty);
        set => SetValue(BarBrushProperty, value);
    }

    public Brush MutedBrush
    {
        get => (Brush)GetValue(MutedBrushProperty);
        set => SetValue(MutedBrushProperty, value);
    }

    /// <summary>٠ = أعمدة مسطّحة، ١ = الطول الكامل. بيتحرك مرة واحدة عند الفتح.</summary>
    private double Reveal
    {
        get => (double)GetValue(RevealProperty);
        set => SetValue(RevealProperty, value);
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

    /// <summary>الأعمدة بتطلع لفوق في ٢٦٠ms بمنحنى المحرك من غير تجاوز.</summary>
    private void Play()
    {
        if (!ThemeService.AnimationsEnabled)
        {
            BeginAnimation(RevealProperty, null);
            SetCurrentValue(RevealProperty, 1d);
            InvalidateVisual();
            return;
        }

        // نفس بدائل المحرك: جهاز بطيء أو «تقليل حركة» = مدة v6 بنفس الشكل.
        var legacy = ReducedMotion.IsEnabled || PerformanceGuard.SlowDevice;
        var duration = new Duration(TimeSpan.FromMilliseconds(legacy ? MotionTokens.LegacyBaseMs : MotionTokens.SurfaceMs));
        IEasingFunction easing = legacy ? MotionTokens.LegacyEase() : new SpringEasingFunction();

        var grow = new DoubleAnimation(0d, 1d, duration)
        {
            EasingFunction = easing,
            FillBehavior = FillBehavior.HoldEnd
        };
        BeginAnimation(RevealProperty, grow);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var values = Points;
        var texts = Tooltips;
        if (values is null || texts is null || values.Count == 0 || texts.Count == 0) return;

        const double padLeft = 10d;
        const double padRight = 46d;
        var plotWidth = ActualWidth - padLeft - padRight;
        if (plotWidth <= 0) return;

        var slot = plotWidth / values.Count;
        if (slot <= 0) return;

        var x = e.GetPosition(this).X - padLeft;
        var index = (int)(x / slot);
        index = Math.Clamp(index, 0, Math.Min(values.Count, texts.Count) - 1);
        ToolTip = texts[index];
    }

    protected override void OnRender(DrawingContext dc)
    {
        var values = Points;
        if (values is null || values.Count == 0 || ActualWidth <= 60 || ActualHeight <= 60) return;

        const double padLeft = 10d;
        const double padRight = 46d;
        const double padTop = 14d;
        const double padBottom = 24d;
        var plotWidth = ActualWidth - padLeft - padRight;
        var plotHeight = ActualHeight - padTop - padBottom;
        if (plotWidth <= 0 || plotHeight <= 0) return;

        var max = 0d;
        for (var i = 0; i < values.Count; i++)
            if (values[i] > max) max = values[i];
        if (max <= 0) max = 1;

        var peak = max * 1.12;
        var baseline = padTop + plotHeight;
        var reveal = Math.Clamp(Reveal, 0d, 1d);

        // شبكة أفقية + أرقام المحور على اليمين
        var gridColor = MutedBrush is SolidColorBrush muted ? muted.Color : Color.FromRgb(0x7A, 0x72, 0x61);
        var gridPen = new Pen(new SolidColorBrush(Color.FromArgb(0x2E, gridColor.R, gridColor.G, gridColor.B)), 1)
        {
            DashStyle = new DashStyle(new double[] { 3, 5 }, 0)
        };

        const int steps = 3;
        for (var i = 0; i <= steps; i++)
        {
            var y = baseline - plotHeight * i / steps;
            dc.DrawLine(gridPen, new Point(padLeft, y), new Point(padLeft + plotWidth, y));

            var axis = Text(((int)Math.Round(peak * i / steps)).ToString("N0", CultureInfo.InvariantCulture),
                9.5, MutedBrush, FontWeights.Normal);
            dc.DrawText(axis, new Point(padLeft + plotWidth + 8, y - axis.Height / 2));
        }

        var slot = plotWidth / values.Count;
        var barWidth = Math.Min(slot * 0.56, 46d);
        if (barWidth < 4) barWidth = 4;

        for (var i = 0; i < values.Count; i++)
        {
            var height = plotHeight * values[i] / peak * reveal;
            if (height < 1) height = 1;
            var left = padLeft + slot * i + (slot - barWidth) / 2;
            var rect = new Rect(left, baseline - height, barWidth, height);
            dc.DrawGeometry(BarBrush, null, RoundedTop(rect, 7));
        }

        var labels = Labels;
        if (labels is null) return;

        for (var i = 0; i < labels.Count && i < values.Count; i++)
        {
            var text = Text(labels[i], 10, MutedBrush, FontWeights.Normal);
            var left = padLeft + slot * i + (slot - text.Width) / 2;
            left = Math.Clamp(left, 0, Math.Max(0, ActualWidth - text.Width));
            dc.DrawText(text, new Point(left, ActualHeight - padBottom + 6));
        }
    }

    /// <summary>عمود بحواف عليا مدوّرة وقاعدة مستقيمة.</summary>
    private static Geometry RoundedTop(Rect rect, double radius)
    {
        var r = Math.Min(radius, Math.Min(rect.Width / 2, rect.Height));
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(rect.Left, rect.Bottom), true, true);
            ctx.LineTo(new Point(rect.Left, rect.Top + r), true, false);
            ctx.ArcTo(new Point(rect.Left + r, rect.Top), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
            ctx.LineTo(new Point(rect.Right - r, rect.Top), true, false);
            ctx.ArcTo(new Point(rect.Right, rect.Top + r), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
            ctx.LineTo(new Point(rect.Right, rect.Bottom), true, false);
        }

        geometry.Freeze();
        return geometry;
    }

    private FormattedText Text(string value, double size, Brush brush, FontWeight weight) =>
        new(value, CultureInfo.GetCultureInfo("ar-EG"), FlowDirection.RightToLeft,
            new Typeface(ArabicFont, FontStyles.Normal, weight, FontStretches.Normal), size, brush, 1.0);
}
