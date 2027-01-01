using System.Windows;
using System.Windows.Input;

namespace AllamErp.Wpf.Views;

/// <summary>
/// Esc بيقفل النوافذ اللي مالهاش زر إلغاء (الأسعار، الدعم، معاينة الرسمة، التفعيل، حول القسم).
/// النوافذ اللي عندها زر إلغاء بتاخد Esc من <c>IsCancel="True"</c> على الزر نفسه، مش من هنا،
/// عشان الإلغاء يعدّي على نفس المسار اللي بيحفظ النتيجة (DialogResult).
/// </summary>
public static class DialogKeys
{
    public static void CloseOnEscape(this Window window)
    {
        window.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            window.Close();
        };
    }
}
