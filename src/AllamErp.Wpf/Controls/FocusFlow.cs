using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// أول حقل إدخال في الشاشة بياخد التركيز أول ما الشاشة تفتح.
///
/// ليه: أول Tab في شاشة إدخال كان بيروح على أول كنترول في الشجرة، وده في معظم الشاشات
/// زرار تنقّل («رجوع» / «حفظ الأمر»). المستخدم يدوس Tab ثم Enter وهو فاكن نفسه في أول خانة
/// فيطلع من الشاشة ويضيّع اللي عمله. لما التركيز يبدأ في أول حقل، الـTab بعد كده بيتنقل
/// بين الحقول نفسها.
///
/// بيتحط مرة واحدة على حاوية الشاشة في الشل (ScreenHost)، فبيشتغل على كل الشاشات من
/// غير أي تعديل في الشاشات نفسها. لو الشاشة مفيهاش حقل إدخال (زي الرئيسية) مبيعملش حاجة،
/// ولو التركيز أصلًا جوّه الشاشة (المستخدم بيتنقل بينها) مابيسرقوش.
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

        if (FindFirstInput(host) is { } target)
        {
            Keyboard.Focus(target);
            return;
        }

        // الشاشة كانت لسه بتتبني (محتوى متأخر أو تحميل) — محاولة تانية لما الواجهة تفضى،
        // مرة واحدة بس عشان مايبقاش فيه لفّ مستمر على الشاشات اللي مفيهاش حقول أصلًا.
        if (host.GetValue(RetriedProperty) is true) return;
        host.SetValue(RetriedProperty, true);
        Queue(host, DispatcherPriority.ApplicationIdle);
    }

    private static IInputElement? FindFirstInput(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);

            if (child is UIElement element)
            {
                if (!element.IsVisible || !element.IsEnabled) continue;
                if (IsInput(element)) return element;
            }

            var nested = FindFirstInput(child);
            if (nested is not null) return nested;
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
