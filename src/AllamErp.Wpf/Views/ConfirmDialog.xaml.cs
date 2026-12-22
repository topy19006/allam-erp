using System.Threading.Tasks;
using System.Windows;

namespace AllamErp.Wpf.Views;

/// <summary>
/// ديالوج تأكيد واحد لكل البرنامج: بيقول اسم العنصر اللي بيتم حذفه، وزر التأكيد أحمر على الشمال.
/// الاستخدام: <c>if (!await ConfirmDialog.AskAsync(this, "صنف", "قطن أبيض")) return;</c>
/// </summary>
public partial class ConfirmDialog : Window
{
    private bool _confirmed;

    public ConfirmDialog()
    {
        InitializeComponent();
    }

    /// <summary>بيسأل المستخدم قبل الحذف. بيرجع true لو أكد.</summary>
    public static async Task<bool> AskAsync(Window? owner, string itemKind, string itemName, string? confirmText = null)
    {
        var dialog = new ConfirmDialog
        {
            Owner = owner ?? System.Windows.Application.Current?.MainWindow
        };
        dialog.TitleText.Text = $"متأكد من حذف {itemKind}؟";
        dialog.BodyText.Text = $"«{itemName}» هيتشال من القايمة. العملية دي مش بترجع بعد التأكيد.";
        if (!string.IsNullOrWhiteSpace(confirmText)) dialog.ConfirmButton.Content = confirmText;

        dialog.ShowDialog();
        return await Task.FromResult(dialog._confirmed);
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
