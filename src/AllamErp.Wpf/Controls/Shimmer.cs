using System;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// شيمر خفيف بيعدّي مرة واحدة على الزر الأساسي عند التحميل — مش في كل hover:
/// <c>controls:Shimmer.Once="True"</c> على الزر (بجانب ستايل PrimaryButton).
///
/// الشيمر طبقة Adorner فوق الزر (EffectOverlay) مقصوصة على حوافه، والحركة
/// Transform بس (TranslateTransform على الشريط) — مفيش أي تغيير في قالب الزر ولا في شجرته.
/// بيشتغل مرة واحدة لكل زر. في وضع «تقليل الحركة» بيمشي بمدد v6 (٢٢٠ms) بدل ٢٦٠ — الشكل زي ما هو.
/// </summary>
public static class Shimmer
{
    public static readonly DependencyProperty OnceProperty = DependencyProperty.RegisterAttached(
        "Once", typeof(bool), typeof(Shimmer), new PropertyMetadata(false, OnChanged));

    public static void SetOnce(DependencyObject element, bool value) => element.SetValue(OnceProperty, value);

    public static bool GetOnce(DependencyObject element) => (bool)element.GetValue(OnceProperty);

    private static readonly ConditionalWeakTable<FrameworkElement, object> Played = new();

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement host) return;

        if (e.NewValue is not true)
        {
            host.Loaded -= HostLoaded;
            return;
        }

        if (host.IsLoaded) Play(host);
        else host.Loaded += HostLoaded;
    }

    private static void HostLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement host) return;
        host.Loaded -= HostLoaded;

        // بعد ما الـlayout يخلص، عشان عرض الزر وارتفاعه يبقوا معروفين
        host.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => Play(host)));
    }

    /// <summary>بيشغّل الشيمر مرة واحدة للزر ده. بيرجع false لو اشتغل قبل كده أو الحركة مقفولة.</summary>
    public static bool Play(FrameworkElement host) => PlayCore(host, null);

    /// <summary>
    /// بيثبّت الشريط عند نسبة معيّنة (0 قبل الزر، 1 بعد آخر الزر) من غير حركة —
    /// للقطات الدليل والفحص بس، عشان الصورة تبقى حتمية.
    /// </summary>
    public static bool PlayAt(FrameworkElement host, double progress) =>
        PlayCore(host, Math.Max(0, Math.Min(1, progress)));

    private static bool PlayCore(FrameworkElement host, double? progress)
    {
        if (Played.TryGetValue(host, out _)) return false;
        if (host.ActualWidth < 8 || host.ActualHeight < 8) return false;

        var layer = AdornerLayer.GetAdornerLayer(host);
        if (layer is null) return false;
        if (!Effects.TryEnter()) return false;

        Played.Add(host, new object());

        var band = Math.Max(40, Effects.Number("FxShimmerWidth", 130));
        var radius = Effects.Number("FxCornerRadius", 14);
        var overlay = new EffectOverlay(host, Effects.Brush("FxShimmerBrush"), radius,
            Effects.Number("FxShimmerOpacity", 0.55));

        var slide = new TranslateTransform();
        var group = new TransformGroup();
        group.Children.Add(slide);

        // الشيمر بيمشي مع اتجاه القراءة: في العربي (RTL) بيدخل من اليمين ويطلع شمال.
        // الإشارة بتتحسب من FlowDirection مش رقم ثابت، عشان الحركة تفضل صح في LTR.
        // الميل بيتعكس مع الاتجاه كمان، عشان شكل الشريط يبقى صورة مرآة مش ميل ثابت.
        var rtl = host.FlowDirection == FlowDirection.RightToLeft;
        group.Children.Add(new SkewTransform(rtl ? 16 : -16, 0));
        overlay.Surface.RenderTransform = group;
        overlay.Surface.Width = band;
        overlay.Surface.Height = host.ActualHeight;
        layer.Add(overlay);

        var from = rtl ? host.ActualWidth + 24 : -band - 24;
        var to = rtl ? -band - 24 : host.ActualWidth + 24;

        if (progress is double fixedProgress)
        {
            slide.X = from + ((to - from) * fixedProgress);
            return true;
        }

        var animation = new DoubleAnimation(from, to, Effects.Time("FxShimmerDuration", 260))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.HoldEnd
        };
        animation.Completed += (_, _) =>
        {
            layer.Remove(overlay);
            Effects.Leave();
        };

        try
        {
            slide.BeginAnimation(TranslateTransform.XProperty, animation);
        }
        catch (InvalidOperationException)
        {
            layer.Remove(overlay);
            Effects.Leave();
            return false;
        }

        return true;
    }
}
