using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;

namespace AllamErp.UiSnapshot;

/// <summary>
/// بيحط صف في القائمة الجانبية في حالة التحويم قبل اللقطة.
///
/// الأول بيجرّب **مؤشر ماوس حقيقي**: SetCursorPos فوق منتصف الصف، وبعدها بيقرا IsMouseOver.
/// لو السطح تفاعلي، الـtrue بييجي من WPF نفسه والحركة بتحصل بمشغّل الـXAML بتاعها
/// (نفس اللي المستخدم بيشوفه بالظبط).
///
/// لو مفيش سطح تفاعلي (سطح المكتب مش موجود)، بيحط الحالة الظاهرة اللي التحويم بيوصلها
/// (خلفية الصف) وبيرجّع mode=fallback-fill — عشان اللوج يقول الحقيقة ومحدش يفتكرها تحويم حقيقي.
///
/// داخلي عن قصد: الأداة دي مش بتتشحن مع البرنامج، ومفيش أي حاجة في التطبيق بتعرف عنها حاجة.
/// </summary>
internal static class SidebarHoverShot
{
    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    /// <summary>بيرجّع طريقة التحويم: pointer / fallback-fill / no-row / no-fill.</summary>
    internal static string Apply(FrameworkElement? row, Action<int> pump)
    {
        if (row is null) return "no-row";

        try
        {
            if (row.IsLoaded && row.ActualWidth > 1 && row.ActualHeight > 1)
            {
                var point = row.PointToScreen(new Point(row.ActualWidth / 2, row.ActualHeight / 2));
                SetCursorPos((int)Math.Round(point.X), (int)Math.Round(point.Y));
                pump(300);
                if (row.IsMouseOver) return "pointer";
            }
        }
        catch (Exception)
        {
            // مفيش سطح تفاعلي — بنكمّل بالحالة الظاهرة تحت.
        }

        // تثبيت الـFill اتشال: التجربة أثبتت إن التعديل على الشجرة مش بيوصل للصورة اللي بتطلع
        // من مسار الرندر (اللقطتين طلعوا متطابقين بايت ببايت)، فوجوده كان بيوعد بحاجة مش بتحصل.
        var fill = Find(row, "Fill");
        if (fill is null) return "no-fill";

        fill.BeginAnimation(UIElement.OpacityProperty, null);
        fill.Opacity = 1;
        return "fallback-fill";
    }

    private static UIElement? Find(DependencyObject root, string name)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement element && element.Name == name) return element;

            var found = Find(child, name);
            if (found is not null) return found;
        }

        return null;
    }
}
