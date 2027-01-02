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
        window.PreviewKeyDown += async (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;

            // نافذة فيها تعديلات: Esc مابقاش يقفل وياخد الشغل معاه.
            // الحوارات اللي مالهاش إدخال (رسايل/تأكيدات/اختيار) مالهاش DataContext
            // منفّذ للواجهة دي، فبتفضل تقفل فورًا زي الأول.
            if (window.DataContext is AllamErp.Wpf.Shell.IUnsavedWork work && work.HasUnsavedChanges)
            {
                var choice = await ConfirmDialog.AskChoiceAsync(window,
                    "فيه تعديلات مش محفوظة",
                    "النافذة فيها تعديلات لسه ماتحفظتش. تحفظها قبل ما تقفل؟",
                    "احفظ", "اتجاهل واقفل", focusCancel: true);

                if (choice == ConfirmChoice.Cancel) return;
                if (choice == ConfirmChoice.Confirm)
                {
                    var command = window.DataContext?.GetType().GetProperty(work.SaveCommandName)?.GetValue(window.DataContext)
                        as System.Windows.Input.ICommand;
                    if (command?.CanExecute(null) == true) command.Execute(null);
                    return;   // مايقفلش: المستخدم يشوف نتيجة الحفظ الأول
                }
            }

            window.Close();
        };
    }
}
