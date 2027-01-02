using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// كيبورد الحوار اللي **جوه** الشاشة: لوحة بتظهر فوق الشاشة بستارة
/// (<c>Background="{DynamicResource OverlayBrush}"</c>) — مش <c>Window</c>.
///
/// ليه محتاج سلوك لوحده: <c>Window</c> بياخد Esc من <c>IsCancel</c> و«الافتراضي» من
/// <c>IsDefault</c> و<b>بيسجن التركيز</b> لأنه focus scope. اللوحة اللي جوه شاشة مالهاش
/// أي حاجة من دول: الستارة بتمنع الماوس بس، والكيبورد بيفضل ماشي على الشاشة اللي وراها.
/// النتيجة على شاشة السلك سكرين: المستخدم بيفتح «تسجيل التشغيل»، ويدوس Esc عشان يقفل
/// اللوحة — الشل بياخد الـEsc (مربوط بـ«رجوع» على مستوى النافذة) وبيطلّعه من الشاشة كلها.
///
/// اللي بيعمله لما <c>IsOpen</c> يبقى <c>true</c>:
/// <list type="number">
/// <item>التركيز بيروح أول حقل إدخال ظاهر جوه اللوحة (مش على زر التأكيد).</item>
/// <item><c>Tab</c> بيلف جوه اللوحة (<c>TabNavigation=Cycle</c>) — مايخرجش للشاشة اللي وراها.</item>
/// <item><c>Esc</c> بينفّذ <c>CancelCommand</c> وبيوقف الحدث، فمايوصلش لـ«رجوع» بتاع الشل.</item>
/// <item><c>Enter</c> بينفّذ <c>ConfirmCommand</c> لو اتبعت (زي أي ديالوج: Enter = موافق).</item>
/// </list>
/// </summary>
public static class OverlayDialog
{
    public static readonly DependencyProperty IsOpenProperty = DependencyProperty.RegisterAttached(
        "IsOpen", typeof(bool), typeof(OverlayDialog), new PropertyMetadata(false, OnIsOpenChanged));

    public static void SetIsOpen(DependencyObject element, bool value) => element.SetValue(IsOpenProperty, value);

    public static bool GetIsOpen(DependencyObject element) => (bool)element.GetValue(IsOpenProperty);

    /// <summary>أمر الإلغاء — Esc بينفّذه. من غيره Esc بيفضل رايح للشل (ويعني «رجوع»).</summary>
    public static readonly DependencyProperty CancelCommandProperty = DependencyProperty.RegisterAttached(
        "CancelCommand", typeof(ICommand), typeof(OverlayDialog), new PropertyMetadata(null));

    public static void SetCancelCommand(DependencyObject element, ICommand? value) =>
        element.SetValue(CancelCommandProperty, value);

    public static ICommand? GetCancelCommand(DependencyObject element) =>
        (ICommand?)element.GetValue(CancelCommandProperty);

    /// <summary>أمر التأكيد — Enter بينفّذه. اختياري: لوحة مالهاش تأكيد (معاينة/قراءة) بتسيبه فاضي.</summary>
    public static readonly DependencyProperty ConfirmCommandProperty = DependencyProperty.RegisterAttached(
        "ConfirmCommand", typeof(ICommand), typeof(OverlayDialog), new PropertyMetadata(null));

    public static void SetConfirmCommand(DependencyObject element, ICommand? value) =>
        element.SetValue(ConfirmCommandProperty, value);

    public static ICommand? GetConfirmCommand(DependencyObject element) =>
        (ICommand?)element.GetValue(ConfirmCommandProperty);

    private static void OnIsOpenChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement panel) return;

        panel.PreviewKeyDown -= OnPanelKeyDown;
        if (e.NewValue is not true) return;

        // التركيز بيلف جوه اللوحة ومايخرجش للشاشة اللي وراها.
        KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.Cycle);
        panel.PreviewKeyDown += OnPanelKeyDown;

        // بعد ما اللوحة تترسم: أول حقل، وإلا أول عنصر بيتاخد عليه تركيز.
        panel.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => FocusFirst(panel, retried: false)));
    }

    private static void OnPanelKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not FrameworkElement panel) return;

        if (e.Key == Key.Escape)
        {
            var cancel = GetCancelCommand(panel);
            if (cancel?.CanExecute(null) == true)
            {
                cancel.Execute(null);
                e.Handled = true;
            }

            return;
        }

        if (e.Key != Key.Enter) return;

        // الكومبو المفتوح بياخد Enter لنفسه (اختيار من القايمة) — مانحجزش قبله.
        if (Keyboard.FocusedElement is ComboBox) return;

        var confirm = GetConfirmCommand(panel);
        if (confirm?.CanExecute(null) == true)
        {
            confirm.Execute(null);
            e.Handled = true;
        }
    }

    /// <summary>أول حقل إدخال ظاهر جوه اللوحة، وإلا أول عنصر بيتاخد عليه تركيز.</summary>
    private static void FocusFirst(FrameworkElement panel, bool retried)
    {
        if (!panel.IsVisible)
        {
            // الستارة لسه ما اتظهرتش (أو اتقفلت خلاص) — محاولة واحدة تانية بعد ما الواجهة تفضى.
            if (!retried && GetIsOpen(panel))
                panel.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
                    new Action(() => FocusFirst(panel, retried: true)));

            return;
        }

        FrameworkElement? first = null;
        foreach (var element in Descendants(panel))
        {
            if (element is not FrameworkElement field || !field.IsVisible || !field.IsEnabled) continue;
            if (!field.Focusable || !KeyboardNavigation.GetIsTabStop(field)) continue;

            if (IsInput(field))
            {
                first = field;
                break;
            }

            first ??= field;
        }

        if (first is not null) Keyboard.Focus(first);
    }

    private static bool IsInput(FrameworkElement element) => element switch
    {
        TextBox box => !box.IsReadOnly,
        PasswordBox => true,
        ComboBox => true,
        DatePicker => true,
        _ => false
    };

    private static IEnumerable<FrameworkElement> Descendants(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement element) yield return element;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }
}

/// <summary>
/// Enter على كومبو **مقفول** بيفتح القايمة.
///
/// ليه: WPF بيفتح الكومبو بـF4 أو Alt+↓ بس، وEnter مابيعملش حاجة — فالحدث بيطلع لفوق
/// لحد الزر الافتراضي في الديالوج، والمستخدم اللي عايز يفتح القايمة بيدوس Enter فيحفظ
/// الفورم وهو لسه ماختارش. في الشاشات اللي مالهاش زر افتراضي، Enter بيسكت خالص.
///
/// class handler مش ستايل: ٩٠ كومبو من ٢٩٧ مش شايلين <c>AppComboBox</c>، فالستايل بيسيبهم
/// بره. زي <c>ImplicitMotion.Install</c> — بيتنده مرة واحدة من <c>App.OnStartup</c>.
///
/// الحد الآمن: الخلية اللي بتتعدّل في جدول بتتساب لحالها — هناك Enter معناه «ثبّت التعديل»،
/// و<see cref="TableKeyboard"/> بيسيبها هي كمان.
/// </summary>
public static class ComboKeys
{
    private static bool _installed;

    /// <summary>بيتنده مرة واحدة من App.OnStartup قبل ما أي نافذة تفتح.</summary>
    public static void Install()
    {
        if (_installed) return;
        _installed = true;

        EventManager.RegisterClassHandler(typeof(ComboBox), Keyboard.PreviewKeyDownEvent,
            new KeyEventHandler(OnPreviewKeyDown));
    }

    private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not ComboBox combo || e.Key != Key.Enter) return;

        // مفتوح: القايمة هي اللي بتاخد Enter (اختيار) — مانلمسهاش.
        if (combo.IsDropDownOpen) return;

        // خلية جدول بتتعدّل: Enter بيثبّت التعديل، مش بيفتح قايمة.
        if (InsideEditingCell(combo)) return;

        combo.IsDropDownOpen = true;
        e.Handled = true;
    }

    private static bool InsideEditingCell(DependencyObject element)
    {
        for (var current = element; current is not null;)
        {
            if (current is DataGridCell cell) return cell.IsEditing;
            current = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return false;
    }
}
