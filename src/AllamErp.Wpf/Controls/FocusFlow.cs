using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AllamErp.Shared;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// أول حقل إدخال **ظاهر** في الشاشة بياخد التركيز أول ما الشاشة تفتح.
///
/// ليه: أول Tab في شاشة إدخال كان بيروح على أول كنترول في الشجرة، وده في معظم الشاشات
/// زرار تنقّل («رجوع» / «حفظ الأمر»). المستخدم يدوس Tab ثم Enter وهو فاكن نفسه في أول خانة
/// فيطلع من الشاشة ويضيّع اللي عمله. لما التركيز يبدأ في أول حقل، الـTab بعد كده بيتنقل
/// بين الحقول نفسها.
///
/// وليه «ظاهر» بالذات: <c>Keyboard.Focus</c> على حقل تحت الطية بيخلي WPF ينادي
/// <c>BringIntoView</c> على الحقل، فالشاشة بتفتح معمولة سكرول على آخرها. الرئيسية كانت
/// بتفتح على كارت «هدف الشهر» اللي في آخر الصفحة (حقل الهدف الشهري)، والمستخدم مش شايف
/// «أهلاً مدير» ولا أول الكروت. الحقل اللي مش ظاهر مابياخدش تركيز — والحقل اللي تحت الطية
/// الشاشة بترجع لفوق بدل ما تقف على آخرها.
///
/// بيتحط مرة واحدة على حاوية الشاشة في الشل (ScreenHost)، فبيشتغل على كل الشاشات من
/// غير أي تعديل في الشاشات نفسها. لو الشاشة مفيهاش حقل إدخال مبيعملش حاجة، ولو الشاشة
/// فيها حقول بس كلها برّه الجزء الظاهر (زي الرئيسية) مابيسحبش الشاشة عليها، ولو التركيز
/// أصلًا جوّه الشاشة (المستخدم بيتنقل بينها) مابيسرقوش.
/// </summary>
public static class FocusFlow
{
    public static readonly DependencyProperty FirstFieldProperty = DependencyProperty.RegisterAttached(
        "FirstField", typeof(bool), typeof(FocusFlow), new PropertyMetadata(false, OnFirstFieldChanged));

    /// <summary>الهاندلر محفوظ على الحاوية نفسها عشان نقدر نفكّه من غير ما نعمل واحد جديد كل مرة.</summary>
    private static readonly DependencyProperty ContentHandlerProperty = DependencyProperty.RegisterAttached(
        "ContentHandler", typeof(EventHandler), typeof(FocusFlow), new PropertyMetadata(null));

    /// <summary>محاولة واحدة زيادة لو الشاشة كانت لسه بتتبني وقت أول نداء.</summary>
    private static readonly DependencyProperty RetriedProperty = DependencyProperty.RegisterAttached(
        "Retried", typeof(bool), typeof(FocusFlow), new PropertyMetadata(false));

    public static void SetFirstField(DependencyObject element, bool value) => element.SetValue(FirstFieldProperty, value);

    public static bool GetFirstField(DependencyObject element) => (bool)element.GetValue(FirstFieldProperty);

    private static void OnFirstFieldChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ContentControl host) return;

        var content = DependencyPropertyDescriptor.FromProperty(ContentControl.ContentProperty, typeof(ContentControl));
        if (content is not null)
        {
            if (host.GetValue(ContentHandlerProperty) is EventHandler previous)
                content.RemoveValueChanged(host, previous);

            if (e.NewValue is true)
            {
                EventHandler handler = (_, _) =>
                {
                    host.SetValue(RetriedProperty, false);
                    Queue(host);
                };
                host.SetValue(ContentHandlerProperty, handler);
                content.AddValueChanged(host, handler);
            }
        }

        if (e.NewValue is not true) return;

        host.Loaded += (_, _) => Queue(host);
        if (host.IsLoaded) Queue(host);
    }

    // أوفرهيدين مش قيمة افتراضية: DispatcherPriority.Loaded حقل static readonly مش ثابت
    // وقت الكومبايل، فمينفعش يبقى default parameter (CS1736).
    private static void Queue(ContentControl host) => Queue(host, DispatcherPriority.Loaded);

    private static void Queue(ContentControl host, DispatcherPriority priority) =>
        host.Dispatcher.BeginInvoke(priority, new Action(() => FocusFirst(host)));

    private static void FocusFirst(ContentControl host)
    {
        if (!host.IsVisible || !host.IsEnabled) return;

        // المستخدم بيتنقّل بين الحقول بنفسه — مانسرقش التركيز منه.
        if (Keyboard.FocusedElement is DependencyObject focused && IsInside(focused, host)) return;

        var any = false;
        var unmeasured = false;
        var below = false;

        foreach (var element in Inputs(host))
        {
            if (element is not FrameworkElement field) continue;

            any = true;

            switch (Reach(field, host))
            {
                case FocusReach.Visible:
                    Keyboard.Focus(field);
                    return;

                // الشاشة لسه بتترسم — بنستنى دورة تانية بدل ما نقرر على قياس ناقص.
                case FocusReach.Unknown:
                    unmeasured = true;
                    break;

                case FocusReach.Below:
                    below = true;
                    break;
            }
        }

        // فيه حقل تحت الطية: مانفوّسوش عليه (ده اللي بيسحب الشاشة)، ونرجّع الشاشة لفوق.
        if (below) ScrollToTop(host);

        if (any && !unmeasured) return;

        // الشاشة كانت لسه بتتبني (محتوى متأخر أو تحميل) — محاولة تانية لما الواجهة تفضى،
        // مرة واحدة بس عشان مايبقاش فيه لفّ مستمر على الشاشات اللي مفيهاش حقول أصلًا.
        if (host.GetValue(RetriedProperty) is true) return;
        host.SetValue(RetriedProperty, true);
        Queue(host, DispatcherPriority.ApplicationIdle);
    }

    /// <summary>حقول الإدخال بترتيب الشجرة البصري.</summary>
    private static IEnumerable<UIElement> Inputs(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);

            if (child is UIElement element)
            {
                if (!element.IsVisible || !element.IsEnabled) continue;
                if (IsInput(element)) yield return element;
            }

            foreach (var nested in Inputs(child)) yield return nested;
        }
    }

    /// <summary>
    /// الحقل ظاهر ولا لأ. بنقيس جوه كل حاوية بتسكرول حواليه: لو مش ظاهر في واحدة منهم،
    /// فهو مش ظاهر للمستخدم مهما كان جوه التانية.
    /// </summary>
    private static FocusReach Reach(FrameworkElement element, ContentControl host)
    {
        var height = element.ActualHeight;
        var viewers = Viewers(element, host);

        if (viewers.Count == 0) return Measure(element, host, host.ActualHeight, height);

        foreach (var viewer in viewers)
        {
            var viewport = viewer.ViewportHeight > 0 ? viewer.ViewportHeight : viewer.ActualHeight;
            var reach = Measure(element, viewer, viewport, height);
            if (reach is not (FocusReach.Visible or FocusReach.Unknown)) return reach;
        }

        return FocusReach.Visible;
    }

    private static FocusReach Measure(FrameworkElement element, Visual viewport, double viewportHeight, double height)
    {
        try
        {
            var top = element.TransformToAncestor(viewport).Transform(new Point(0, 0)).Y;
            return FocusViewport.Reach(top, height, viewportHeight);
        }
        catch (InvalidOperationException)
        {
            // مش في نفس الشجرة البصرية — حقل مش قادرين نقيسه مش سبب نمنع التركيز.
            return FocusReach.Visible;
        }
    }

    private static List<ScrollViewer> Viewers(DependencyObject element, DependencyObject stopAt)
    {
        var viewers = new List<ScrollViewer>();
        for (var current = Parent(element); current is not null && !ReferenceEquals(current, stopAt); current = Parent(current))
            if (current is ScrollViewer viewer) viewers.Add(viewer);

        return viewers;
    }

    /// <summary>الشاشة تفتح من فوق: سكرول الشاشة يرجع لأوله لو كان اتحرك.</summary>
    private static void ScrollToTop(DependencyObject host)
    {
        if (FindViewer(host) is { } viewer && viewer.VerticalOffset > 0) viewer.ScrollToTop();
    }

    private static ScrollViewer? FindViewer(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer viewer) return viewer;
            if (FindViewer(child) is { } nested) return nested;
        }

        return null;
    }

    /// <summary>
    /// الحقول اللي المستخدم بيكتب فيها. الحقل المقفول (IsReadOnly) مش هدف، والقوايم
    /// والتواريخ بتتحسب حقول إدخال لأن المستخدم بيدخلها بالكيبورد برضه.
    /// </summary>
    private static bool IsInput(UIElement element) => element switch
    {
        TextBox box => !box.IsReadOnly && box.IsTabStop,
        PasswordBox password => password.IsTabStop,
        ComboBox combo => combo.IsTabStop,
        DatePicker picker => picker.IsTabStop,
        _ => false
    };

    private static bool IsInside(DependencyObject element, DependencyObject root)
    {
        for (var current = element; current is not null; current = Parent(current))
            if (ReferenceEquals(current, root)) return true;

        return false;
    }

    private static DependencyObject? Parent(DependencyObject element) =>
        element is Visual or System.Windows.Media.Media3D.Visual3D
            ? VisualTreeHelper.GetParent(element)
            : LogicalTreeHelper.GetParent(element);
}
