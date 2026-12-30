using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AllamErp.Wpf.Controls;

namespace AllamErp.Wpf.Views;

/// <summary>
/// القائمة الجانبية v3 (272px): هيدر / إجراءات سريعة / بحث / مجموعات بأقسامها / فوتر.
/// الملف ده لوحده ملك البيلد — مفيش شاشة تانية بتعدّل فيه.
/// الإمالة 3D بتتعلّق من هنا مش من XAML: الـMatrix3DProjection بيتعمل في الكود
/// (الصف اللي تحت الماوس بس)، فالـXAML مابيشوفش النوع ده خالص.
/// </summary>
public partial class ShellSidebar : UserControl
{
    public ShellSidebar()
    {
        InitializeComponent();

        // الأحداث بترتد من الصف للشريط — بنمسكها هنا ونختار الصف من الأصل.
        AddHandler(Mouse.MouseEnterEvent, new MouseEventHandler(OnPointerEnter), true);
        AddHandler(Mouse.MouseLeaveEvent, new MouseEventHandler(OnPointerLeave), true);
    }

    private void OnPointerEnter(object sender, MouseEventArgs e)
    {
        if (RowOf(e.OriginalSource as DependencyObject) is { } row) Tilt3D.Tilt(row, true);
    }

    private void OnPointerLeave(object sender, MouseEventArgs e)
    {
        if (RowOf(e.OriginalSource as DependencyObject) is { } row) Tilt3D.Tilt(row, false);
    }

    /// <summary>
    /// الصف اللي بياخد 3D = زرار جواه مربع أيقونة ٢٦×٢٦ (صف المستوى الأول).
    /// الفروع (٢٤) وأزرار البحث والطي والفوتر مابتاخدش إمالة — المواصفة بتمنع الـ3D على العناصر الصغيرة والمتكررة.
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
