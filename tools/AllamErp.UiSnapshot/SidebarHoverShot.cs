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

        var pointer = false;
        try
        {
            if (row.IsLoaded && row.ActualWidth > 1 && row.ActualHeight > 1)
            {
                var point = row.PointToScreen(new Point(row.ActualWidth / 2, row.ActualHeight / 2));
                SetCursorPos((int)Math.Round(point.X), (int)Math.Round(point.Y));
                pump(300);
                pointer = row.IsMouseOver;
            }
        }
        catch (Exception)
        {
            // مفيش سطح تفاعلي — بنكمّل بالحالة الظاهرة تحت.
        }

        // المؤشر الحقيقي لوحده مش كفاية للقطة: في مسار الرندر مفيش كومبوزيتور بيحرّك الستوري بورد،
        // فـIsMouseOver بيبقى true والصف شكله لسه عادي. عشان كده بنثبّت الحالة الظاهرة بنفسنا
        // (خلفية الصف = Fill) وبنسجّل في اللوج إن ده تثبيت مش حركة اتحركت.
        var fill = Find(row, "Fill");
        if (fill is null) return pointer ? "pointer" : "no-fill";

        fill.BeginAnimation(UIElement.OpacityProperty, null);
        fill.Opacity = 1;
        return pointer ? "pointer+fill" : "fallback-fill";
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
