using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace AllamErp.Wpf.Views;

/// <summary>
/// ديالوج تأكيد واحد لكل البرنامج: نفس الشكل ونفس الأزرار ونفس الكيبورد في كل الشاشات.
/// الاستخدام: <c>if (!await ConfirmDialog.ConfirmDeleteAsync(this, "صنف", name)) return;</c>
/// </summary>
public partial class ConfirmDialog : Window
{
    private bool _confirmed;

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
    public static Task<bool> AskAsync(Window? owner, string title, string body, string confirmText,
        bool danger = false)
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

        dialog.ShowDialog();
        return Task.FromResult(dialog._confirmed);
    }

    private void OnConfirm(object sender, RoutedEventArgs e)
    {
        _confirmed = true;
        DialogResult = true;
        Close();
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        _confirmed = false;
        DialogResult = false;
        Close();
    }
}
