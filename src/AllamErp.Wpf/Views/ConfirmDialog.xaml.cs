using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace AllamErp.Wpf.Views;

/// <summary>نتيجة الديالوج: الزر الأساسي، ولا الزر البديل (زي «Excel» جنب «ملخص»)، ولا إلغاء.</summary>
public enum ConfirmChoice
{
    Confirm,
    Alternative,
    Cancel
}

/// <summary>
/// ديالوج تأكيد واحد لكل البرنامج: نفس الشكل ونفس الأزرار ونفس الكيبورد في كل الشاشات.
/// الاستخدام: <c>if (!await ConfirmDialog.ConfirmDeleteAsync(this, "صنف", name)) return;</c>
/// </summary>
public partial class ConfirmDialog : Window
{
    private ConfirmChoice _choice = ConfirmChoice.Cancel;

    public ConfirmDialog()
    {
        InitializeComponent();
    }

    /// <summary>تأكيد حذف: بيقول اسم العنصر اللي هيتشال، وزر التأكيد أحمر.</summary>
    public static Task<bool> ConfirmDeleteAsync(Window? owner, string itemKind, string itemName,
        string confirmText = "احذف") =>
        AskAsync(owner, $"متأكد من حذف {itemKind}؟",
            $"«{itemName}» هيتشال من القايمة. العملية دي مش بترجع بعد التأكيد.",
            confirmText, danger: true);

    /// <summary>أي تأكيد تاني (طباعة، اعتماد، إلغاء…). بيرجع true لو المستخدم أكد.</summary>
    public static async Task<bool> AskAsync(Window? owner, string title, string body, string confirmText,
        bool danger = false)
    {
        var choice = await AskChoiceAsync(owner, title, body, confirmText, null, danger);
        return choice == ConfirmChoice.Confirm;
    }

    /// <summary>
    /// سؤال باختيارين من غير زر إلغاء. إغلاق النافذة يُعامل كاختيار بديل، عشان يفضل المسار
    /// اللي ما يوقفش العملية هو الافتراضي.
    /// </summary>
    public static Task<ConfirmChoice> AskTwoChoiceAsync(Window? owner, string title, string body,
        string confirmText, string alternativeText, bool danger = false) =>
        AskChoiceCoreAsync(owner, title, body, confirmText, alternativeText, danger, includeCancel: false);

    /// <summary>
    /// سؤال باختيارين + إلغاء. بيستخدمه سقف الطباعة: «اطبع ملخص» ولا «Excel بكل الصفوف»؟
    /// الزر البديل بيظهر بس لما يتبعتله نص.
    /// </summary>
    public static Task<ConfirmChoice> AskChoiceAsync(Window? owner, string title, string body,
        string confirmText, string? alternativeText, bool danger = false) =>
        AskChoiceCoreAsync(owner, title, body, confirmText, alternativeText, danger, includeCancel: true);

    private static Task<ConfirmChoice> AskChoiceCoreAsync(Window? owner, string title, string body,
        string confirmText, string? alternativeText, bool danger, bool includeCancel)
    {
        var dialog = CreateChoiceDialog(owner, title, body, confirmText, alternativeText, danger, includeCancel);
        dialog.ShowDialog();
        return Task.FromResult(dialog._choice);
    }

    internal static ConfirmDialog CreateChoiceDialog(Window? owner, string title, string body,
        string confirmText, string? alternativeText, bool danger, bool includeCancel)
    {
        var dialog = new ConfirmDialog
        {
            Owner = owner ?? System.Windows.Application.Current?.MainWindow,
            Title = title
        };

        dialog.TitleText.Text = title;
        dialog.BodyText.Text = body;
        dialog.ConfirmButton.Content = confirmText;

        if (!danger)
        {
            if (dialog.TryFindResource("PrimaryButton") is Style primary) dialog.ConfirmButton.Style = primary;
            if (dialog.TryFindResource("InfoBrush") is System.Windows.Media.Brush info)
                dialog.IconText.Foreground = info;
            dialog.IconText.Text = "\uE946";
        }

        if (!string.IsNullOrWhiteSpace(alternativeText))
        {
            dialog.AlternativeButton.Content = alternativeText;
            dialog.AlternativeButton.Visibility = Visibility.Visible;
        }

        if (!includeCancel)
        {
            dialog.AlternativeButton.Style = (Style)dialog.FindResource("SecondaryButton");
            dialog.CancelButton.Visibility = Visibility.Collapsed;
            dialog.CancelButton.IsCancel = false;
            dialog._choice = ConfirmChoice.Alternative;
        }

        return dialog;
    }

    private void OnConfirm(object sender, RoutedEventArgs e)
    {
        _choice = ConfirmChoice.Confirm;
        DialogResult = true;
        Close();
    }

    private void OnAlternative(object sender, RoutedEventArgs e)
    {
        _choice = ConfirmChoice.Alternative;
        DialogResult = true;
        Close();
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        _choice = ConfirmChoice.Cancel;
        DialogResult = false;
        Close();
    }
}
