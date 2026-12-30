using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// إحساس عمق خفيف على صف القائمة تحت الماوس — transform طبقي (scale + رفعة + skew صغير)،
/// ومربع الأيقونة بيميل في الاتجاه المعاكس (parallax). كل الأنواع دي موجودة في System.Windows.Media،
/// فمفيش اعتماد على Projection/Matrix3DProjection (مش ظاهرين لمشروع البناء المؤقت).
/// السقوف من ورقة الحركة: skew ≤ 0.4°/0.2° للصف و0.6° معاكس للأيقونة، scale ≤ 1.05 للأيقونة.
/// </summary>
public static class Tilt3D
{
    private const double RowSkewX = 0.4;
    private const double RowSkewY = 0.2;
    private const double IconSkewX = -0.6;
    private const double IconScale = 1.05;

    private sealed class Layers
    {
        public SkewTransform? RowSkew;
        public SkewTransform? IconSkew;
        public ScaleTransform? IconScale;
    }

    private static readonly ConditionalWeakTable<FrameworkElement, Layers> Cache = new();

    /// <summary>بيتحرك مع الدخول، ويرجع للأصل مع الخروج. الحركة على transform بس — مفيش re-layout.</summary>
    public static void Depth(FrameworkElement row, bool entering)
    {
        if (!AllamErp.Wpf.Theme.MotionEngine.Enabled) return;

        var layers = Cache.GetValue(row, Build);
        var duration = row.TryFindResource("MotionBase") is Duration d ? d : new Duration(TimeSpan.FromMilliseconds(180));
        var ease = row.TryFindResource("MotionEaseOut") as IEasingFunction;

        Animate(layers.RowSkew, SkewTransform.AngleXProperty, entering ? RowSkewX : 0, duration, ease);
        Animate(layers.RowSkew, SkewTransform.AngleYProperty, entering ? RowSkewY : 0, duration, ease);
        Animate(layers.IconSkew, SkewTransform.AngleXProperty, entering ? IconSkewX : 0, duration, ease);
        Animate(layers.IconScale, ScaleTransform.ScaleXProperty, entering ? IconScale : 1, duration, ease);
        Animate(layers.IconScale, ScaleTransform.ScaleYProperty, entering ? IconScale : 1, duration, ease);
    }

    private static Layers Build(FrameworkElement row)
    {
        var layers = new Layers();

        // ١) الصف: بنضيف SkewTransform جوّه نفس الـTransformGroup اللي الستايل بيحرّكه
        //    (الفهارس ٠ و١ محفوظة للـScale والـTranslate، فالإضافة في الآخر مش بتكسرهم).
        if (row.RenderTransform is TransformGroup group)
        {
            layers.RowSkew = new SkewTransform(0, 0);
            group.Children.Add(layers.RowSkew);
        }
        else
        {
            var own = new TransformGroup();
            layers.RowSkew = new SkewTransform(0, 0);
            own.Children.Add(layers.RowSkew);
            row.RenderTransform = own;
        }

        // ٢) مربع الأيقونة: ميل معاكس + تكبير بسيط = إحساس parallax
        if (FindIconSquare(row) is { } icon)
        {
            layers.IconSkew = new SkewTransform(0, 0);
            layers.IconScale = new ScaleTransform(1, 1);
            var own = new TransformGroup();
            own.Children.Add(layers.IconSkew);
            own.Children.Add(layers.IconScale);
            icon.RenderTransformOrigin = new Point(0.5, 0.5);
            icon.RenderTransform = own;
        }

        return layers;
    }

    private static FrameworkElement? FindIconSquare(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement { Width: 26, Height: 26 } square) return square;
            if (FindIconSquare(child) is { } nested) return nested;
        }

        return null;
    }

    private static void Animate(Animatable? target, DependencyProperty property, double to, Duration duration,
        IEasingFunction? ease)
    {
        if (target is null) return;
        target.BeginAnimation(property,
            new DoubleAnimation(to, duration) { EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd });
    }
}
