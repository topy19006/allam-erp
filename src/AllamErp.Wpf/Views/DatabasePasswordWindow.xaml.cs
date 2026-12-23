using System.IO;
using System.Windows;
using AllamErp.Infrastructure.Security;
using AllamErp.Shared;

namespace AllamErp.Wpf.Views;

/// <summary>
/// بند ٩: شاشة كلمة سر قاعدة البيانات قبل أي تشغيل.
/// بتغطي أربع حالات: قاعدة مشفّرة (فتح)، قاعدة مفتوحة (تفعيل التشفير أو «بعدين»)،
/// أول تشغيل (تعيين كلمة سر)، ونسيان كلمة السر (كود الاسترجاع).
/// </summary>
public partial class DatabasePasswordWindow : Window
{
    private enum Mode
    {
        Unlock,
        Create,
        Recovery
    }

    private readonly string _databasePath;
    private Mode _mode;

    /// <summary>كلمة السر اللي هتفتح بيها القاعدة (أو null لو المستخدم اختار «بعدين»).</summary>
    public string? Passphrase { get; private set; }

    /// <summary>كود الاسترجاع لو اتعمل جديد في الشاشة دي — بيتعرض للمستخدم مرة واحدة.</summary>
    public string? NewRecoveryCode { get; private set; }

    public DatabasePasswordWindow(string databasePath)
    {
        InitializeComponent();
        _databasePath = databasePath;

        var exists = File.Exists(databasePath);
        var encrypted = DatabaseEncryption.IsEncryptedFile(databasePath);
        _mode = encrypted ? Mode.Unlock : Mode.Create;

        if (_mode == Mode.Unlock)
        {
            TitleText.Text = "قاعدة البيانات مقفولة";
            HintText.Text = "اكتب كلمة سر قاعدة البيانات عشان البرنامج يفتح. الشغل محفوظ ومشفّر على الجهاز.";
            PrimaryButton.Content = "فتح";
            RecoveryButton.Visibility = DatabaseEncryption.HasRecoveryCode(databasePath)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
        else
        {
            TitleText.Text = exists ? "تفعيل تشفير قاعدة البيانات" : "أول تشغيل — كلمة سر قاعدة البيانات";
            HintText.Text = exists
                ? "قاعدة البيانات الحالية غير مشفّرة، وأي حد ياخد الملف يقدر يقرا الرواتب والأرصدة. " +
                  "اكتب كلمة سر، وهنعمل نسخة أمان ونشفّر الملف — من غير أي فقدان بيانات."
                : "اكتب كلمة سر قاعدة البيانات. هتتطلب منك كل مرة يفتح فيها البرنامج، " +
                  "وهنطلعلك كود استرجاع تحفظه لو نسيتها.";
            PrimaryButton.Content = exists ? "شفّر القاعدة" : "إنشاء القاعدة";
            ConfirmPanel.Visibility = Visibility.Visible;
            SkipButton.Visibility = exists ? Visibility.Visible : Visibility.Collapsed;
            RecoveryButton.Visibility = Visibility.Collapsed;
        }

        Loaded += (_, _) => PasswordInput.Focus();
    }

    private void ShowMessage(string message)
    {
        MessageText.Text = message;
        MessagePanel.Visibility = Visibility.Visible;
    }

    private void OnPrimary(object sender, RoutedEventArgs e)
    {
        if (_mode == Mode.Recovery)
        {
            UseRecoveryCode();
            return;
        }

        var password = PasswordInput.Password;

        if (_mode == Mode.Unlock)
        {
            var locked = DatabaseEncryption.LockedFor(_databasePath);
            if (locked is { } left)
            {
                ShowMessage($"محاولات كتير غلط. جرّب تاني بعد {Math.Ceiling(left.TotalMinutes)} دقيقة");
                return;
            }

            var verify = DatabaseEncryption.VerifyPassphrase(_databasePath, password);
            if (verify.IsFailure)
            {
                var attempts = DatabaseEncryption.RecordFailedAttempt(_databasePath);
                var remaining = Math.Max(0, DatabaseEncryption.MaxAttempts - attempts.Value);
                ShowMessage(remaining > 0
                    ? $"{verify.Error.Message}. باقي {remaining} محاولة قبل القفل"
                    : "قفلنا الشاشة ١٥ دقيقة بسبب المحاولات الغلط. لو الكلمة ضاعت استخدم كود الاسترجاع");
                PasswordInput.Clear();
                PasswordInput.Focus();
                return;
            }

            DatabaseEncryption.ClearAttempts(_databasePath);
            Passphrase = password;
            DialogResult = true;
            Close();
            return;
        }

        // إنشاء / تفعيل
        if (password.Length < 8)
        {
            ShowMessage("كلمة السر لازم تكون ٨ حروف على الأقل");
            return;
        }

        if (PasswordInput.Password != ConfirmInput.Password)
        {
            ShowMessage("كلمتا السر غير متطابقتين");
            return;
        }

        try
        {
            if (_recoveryPassphrase is not null && DatabaseEncryption.IsEncryptedFile(_databasePath))
            {
                // استرجاع بكود: تغيير كلمة السر من القديمة للي المستخدم كتبها دلوقتي.
                var rekey = DatabaseEncryption.ChangePassphrase(_databasePath, _recoveryPassphrase, password);
                if (rekey.IsFailure)
                {
                    ShowMessage(rekey.Error.Message);
                    return;
                }
            }
            else if (File.Exists(_databasePath) && !DatabaseEncryption.IsEncryptedFile(_databasePath))
            {
                var convert = DatabaseEncryption.ConvertToEncrypted(_databasePath, password);
                if (convert.IsFailure)
                {
                    ShowMessage(convert.Error.Message);
                    return;
                }
            }

            var recovery = DatabaseEncryption.CreateRecoveryCode(_databasePath, password);
            if (recovery.IsSuccess)
            {
                NewRecoveryCode = recovery.Value;
                MessageBoxResult copy;
                do
                {
                    copy = MessageBox.Show(
                        "كود الاسترجاع — بيتعرض مرة واحدة بس:\n\n" + recovery.Value +
                        "\n\nاكتبه في مكان آمن (ورقة في الخزنة أو ملف على تليفونك). " +
                        "من غيره، لو نسيت كلمة السر، مفيش طريقة تفتح البيانات.",
                        "كود استرجاع قاعدة البيانات", MessageBoxButton.OK, MessageBoxImage.Information);
                } while (copy != MessageBoxResult.OK);
            }

            Passphrase = password;
            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            ShowMessage("تعذر تفعيل التشفير: " + ex.Message);
        }
    }

    private void OnUseRecovery(object sender, RoutedEventArgs e)
    {
        _mode = Mode.Recovery;
        TitleText.Text = "استرجاع بكود الاسترجاع";
        HintText.Text = "اكتب كود الاسترجاع اللي اتطبع وقت التفعيل. هنفتح القاعدة ونطلب منك كلمة سر جديدة.";
        ConfirmPanel.Visibility = Visibility.Collapsed;
        PasswordPanel.Visibility = Visibility.Collapsed;
        RecoveryPanel.Visibility = Visibility.Visible;
        PrimaryButton.Content = "استرجاع";
        RecoveryButton.Visibility = Visibility.Collapsed;
        RecoveryInput.Focus();
    }

    private void UseRecoveryCode()
    {
        var unlocked = DatabaseEncryption.UnlockWithRecoveryCode(_databasePath, RecoveryInput.Text);
        if (unlocked.IsFailure)
        {
            ShowMessage(unlocked.Error.Message);
            return;
        }

        // بعد الاسترجاع بنطلب كلمة سر جديدة على طول.
        _mode = Mode.Create;
        TitleText.Text = "كلمة سر جديدة لقاعدة البيانات";
        HintText.Text = "الكود صح. اكتب كلمة سر جديدة — القاعدة هتتشفّر بيها من دلوقتي.";
        RecoveryPanel.Visibility = Visibility.Collapsed;
        PasswordPanel.Visibility = Visibility.Visible;
        ConfirmPanel.Visibility = Visibility.Visible;
        PrimaryButton.Content = "حفظ كلمة السر";
        PasswordInput.Clear();
        ConfirmInput.Clear();
        PasswordInput.Focus();
        _recoveryPassphrase = unlocked.Value;
    }

    private string? _recoveryPassphrase;

    private void OnSkip(object sender, RoutedEventArgs e)
    {
        Passphrase = null;
        DialogResult = true;
        Close();
    }
}
