using System.Windows;

namespace AllamErp.Wpf.Views;

/// <summary>نافذة تأكيد بكلمة المرور — للعمليات الخطيرة زي تبديل قاعدة التدريب (بند ٢٠٠).</summary>
public partial class PasswordPromptWindow : Window
{
    public PasswordPromptWindow(string title, string hint)
    {
        InitializeComponent();
        TitleText.Text = title;
        HintText.Text = hint;
        Loaded += (_, _) => Password.Focus();
    }

    public string Value => Password.Password;

    public void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
        Password.Clear();
        Password.Focus();
    }

    private void OnConfirm(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(Password.Password))
        {
            ShowError("اكتب كلمة المرور");
            return;
        }

        DialogResult = true;
    }
}
