using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AllamErp.Wpf.Controls;

namespace AllamErp.Wpf.Views;

/// <summary>
/// القائمة الجانبية v3 (272px): هيدر / إجراءات سريعة / بحث / مجموعات بأقسامها / فوتر.
/// الملف ده لوحده ملك البيلد — مفيش شاشة تانية بتعدّل فيه.
/// إحساس العمق بيتعلّق من هنا مش من XAML: الـtransform الطبقي (skew + scale) بيتعمل في الكود
/// على الصف اللي تحت الماوس بس، فالـXAML مابيشوفش أي نوع 3D.
/// </summary>
public partial class ShellSidebar : UserControl
{
    public ShellSidebar()
    {
        InitializeComponent();

        // الأحداث بترتد من الصف للشريط — بنمسكها هنا ونختار الصف من الأصل.
        AddHandler(Mouse.MouseEnterEvent, new MouseEventHandler(OnPointerEnter), true);
        AddHandler(Mouse.MouseLeaveEvent, new MouseEventHandler(OnPointerLeave), true);

        SidebarSearch.PreviewKeyDown += OnSearchKeyDown;
    }

    /// <summary>Ctrl+K من أي مكان في البرنامج بيركّز على الخانة دي (ShellWindow بينده عليها).</summary>
    public void FocusSearch()
    {
        SidebarSearch.Focus();
        SidebarSearch.SelectAll();
    }

    /// <summary>Enter بيفتح لوحة البحث، وEsc بيفضي الخانة ويرجّع الفوكس للشاشة.</summary>
    private void OnSearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            SidebarSearch.Clear();
            FocusManager.SetFocusedElement(this, null);
            Keyboard.ClearFocus();
            e.Handled = true;
            return;
        }

        if (e.Key != Key.Enter) return;

        if (DataContext is ViewModels.ShellViewModel viewModel && viewModel.SearchCommand.CanExecute(null))
            viewModel.SearchCommand.Execute(null);
        e.Handled = true;
    }

    private void OnPointerEnter(object sender, MouseEventArgs e)
    {
        if (RowOf(e.OriginalSource as DependencyObject) is { } row) Tilt3D.Depth(row, true);
    }

    private void OnPointerLeave(object sender, MouseEventArgs e)
    {
        if (RowOf(e.OriginalSource as DependencyObject) is { } row) Tilt3D.Depth(row, false);
    }

    /// <summary>
    /// الصف اللي بياخد العمق = زرار جواه مربع أيقونة ٢٦×٢٦ (صف المستوى الأول).
    /// الفروع (٢٤) وأزرار البحث والطي والفوتر مابتاخدش ميل — المواصفة بتمنع الحركة دي على العناصر الصغيرة والمتكررة.
    /// </summary>
    private static Button? RowOf(DependencyObject? source)
    {
        var node = source;
        while (node is not null && node is not ShellSidebar)
        {
            if (node is Button button) return HasIconSquare(button) ? button : null;
            node = VisualTreeHelper.GetParent(node);
        }

        return null;
    }

    private static bool HasIconSquare(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement { Width: 26, Height: 26 }) return true;
            if (HasIconSquare(child)) return true;
        }

        return false;
    }
}
