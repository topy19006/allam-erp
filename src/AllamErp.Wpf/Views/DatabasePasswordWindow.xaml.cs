using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using AllamErp.Infrastructure.Security;
using AllamErp.Shared;
using Microsoft.Win32;

namespace AllamErp.Wpf.Views;

/// <summary>
/// بند ٩: شاشة كلمة سر قاعدة البيانات قبل أي تشغيل.
/// بتغطي خمس حالات: قاعدة مشفّرة (فتح)، قاعدة مفتوحة (تفعيل التشفير أو «بعدين»)،
/// أول تشغيل (تعيين كلمة سر)، نسيان كلمة السر (كود الاسترجاع)،
/// وعرض كود الاسترجاع الجديد (نسخ / حفظ في ملف / تأكيد قبل الإنشاء).
/// </summary>
public partial class DatabasePasswordWindow : Window
{
    private enum Mode
    {
        Unlock,
        Create,
        Recovery,
        ShowCode
    }

    private const string SaveHint = "ملف نصي فيه الكود والتاريخ وخطوات فتح القاعدة.";

    private readonly string _databasePath;
    private readonly bool _isExistingDatabase;
    private Mode _mode;
    private string? _pendingPassphrase;
    private string? _pendingCode;
    private string? _recoveryPassphrase;
    private DispatcherTimer? _feedbackTimer;

    /// <summary>كلمة السر اللي هتفتح بيها القاعدة (أو null لو المستخدم اختار «بعدين»).</summary>
    public string? Passphrase { get; private set; }

    /// <summary>كود الاسترجاع لو اتعمل جديد في الشاشة دي — بيتعرض للمستخدم مرة واحدة.</summary>
    public string? NewRecoveryCode { get; private set; }

    public DatabasePasswordWindow(string databasePath, string? presetPassphrase = null)
    {
        // الارتفاع بيتحدد من مساحة العمل: على ٧٦٨ بيدخل، وعلى شاشة كبيرة بياخد راحته
        MaxHeight = SystemParameters.WorkArea.Height;
        InitializeComponent();
        _databasePath = databasePath;

        var exists = File.Exists(databasePath);
        _isExistingDatabase = exists;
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

        // المثبّت بيجهّز كلمة سر القاعدة (المستخدم مش هيشوفها)، فالمستخدم بيشوف شاشة
        // كود الاسترجاع بس — مرة واحدة، كبيرة، وبعدها البرنامج بيفتح.
        if (!string.IsNullOrWhiteSpace(presetPassphrase) && _mode == Mode.Create)
        {
            _pendingPassphrase = presetPassphrase;
            _pendingCode = DatabaseEncryption.NewRecoveryCode();
            Loaded += (_, _) => ShowCodeStep();
        }
        else
        {
            Loaded += (_, _) => PasswordInput.Focus();
        }
    }

    private void ShowMessage(string message)
    {
        MessageText.Text = message;
        MessagePanel.Visibility = Visibility.Visible;
    }

    private void ClearMessage() => MessagePanel.Visibility = Visibility.Collapsed;

    private void OnPrimary(object sender, RoutedEventArgs e)
    {
        switch (_mode)
        {
            case Mode.Recovery:
                UseRecoveryCode();
                return;
            case Mode.ShowCode:
                CommitWithRecoveryCode();
                return;
            case Mode.Unlock:
                Unlock();
                return;
        }

        BeginCreate();
    }

    private void Unlock()
    {
        var password = PasswordInput.Password;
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
                : "قفلنا الشاشة 15 دقيقة بسبب المحاولات الغلط. لو الكلمة ضاعت استخدم كود الاسترجاع");
            PasswordInput.Clear();
            PasswordInput.Focus();
            return;
        }

        DatabaseEncryption.ClearAttempts(_databasePath);
        Passphrase = password;
        DialogResult = true;
        Close();
    }

    /// <summary>
    /// الخطوة الأولى في الإنشاء/التفعيل: نتأكد من كلمة السر، ونولّد الكود، ونعرضه في الشاشة
    /// نفسها بدل بوكس رسالة. مفيش أي ملف بيتكتب ومفيش قاعدة بتتغير قبل تأكيد المستخدم.
    /// </summary>
    private void BeginCreate()
    {
        ClearMessage();
        var password = PasswordInput.Password;

        if (password.Length < 8)
        {
            ShowMessage("كلمة السر لازم تكون 8 حروف على الأقل");
            return;
        }

        if (PasswordInput.Password != ConfirmInput.Password)
        {
            ShowMessage("كلمتا السر غير متطابقتين");
            return;
        }

        // الرمز ده بيتعارض مع نص اتصال قاعدة البيانات، فالقاعدة كانت بتتشفر بكلمة مش قادرة تفتحها.
        if (password.Contains(';'))
        {
            ShowMessage("كلمة السر مينفعش تحتوي علامة «;» — استبدلها برمز تاني (زي @ أو # أو !)");
            return;
        }

        _pendingPassphrase = password;
        _pendingCode = DatabaseEncryption.NewRecoveryCode();
        ShowCodeStep();
    }

    private void ShowCodeStep()
    {
        if (_pendingPassphrase is null || _pendingCode is null) return;

        // شاشة مستقلة مش خطوة جوه النافذة دي: الكود أول حاجة العميل يشوفها، وبيتعرض مرة واحدة.
        var window = new RecoveryCodeWindow(_pendingCode) { Owner = this };
        if (window.ShowDialog() != true)
        {
            // قفل الشاشة من غير تأكيد: نرجع لخطوة كلمة السر بدل ما نكمل من غير ما يحفظ الكود.
            _mode = Mode.Create;
            PasswordPanel.Visibility = Visibility.Visible;
            ConfirmPanel.Visibility = Visibility.Visible;
            PrimaryButton.Content = _isExistingDatabase ? "شفّر القاعدة" : "إنشاء القاعدة";
            PrimaryButton.IsEnabled = true;
            ClearMessage();
            return;
        }

        ConfirmSavedCheck.IsChecked = true;
        CommitWithRecoveryCode();
    }

    /// <summary>بعد التأكيد: بنعمل قاعدة البيانات/التشفير، وبعدها بنكتب ملف الاسترجاع بنفس الكود المعروض.</summary>
    private void CommitWithRecoveryCode()
    {
        if (_pendingPassphrase is null || _pendingCode is null) return;

        if (ConfirmSavedCheck.IsChecked != true)
        {
            ShowMessage("علّم إنك حفظت الكود الأول عشان تكمّل.");
            return;
        }

        try
        {
            if (_recoveryPassphrase is not null && DatabaseEncryption.IsEncryptedFile(_databasePath))
            {
                // استرجاع بكود: تغيير كلمة السر من القديمة للي المستخدم كتبها دلوقتي.
                var rekey = DatabaseEncryption.ChangePassphrase(_databasePath, _recoveryPassphrase, _pendingPassphrase);
                if (rekey.IsFailure)
                {
                    ShowMessage(rekey.Error.Message);
                    return;
                }
            }
            else if (File.Exists(_databasePath) && !DatabaseEncryption.IsEncryptedFile(_databasePath))
            {
                var convert = DatabaseEncryption.ConvertToEncrypted(_databasePath, _pendingPassphrase);
                if (convert.IsFailure)
                {
                    ShowMessage(convert.Error.Message);
                    return;
                }
            }

            var written = DatabaseEncryption.WriteRecoveryCode(_databasePath, _pendingPassphrase, _pendingCode);
            if (written.IsFailure)
            {
                ShowMessage(written.Error.Message);
                return;
            }

            Passphrase = _pendingPassphrase;
            NewRecoveryCode = _pendingCode;
            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            ShowMessage("تعذر تفعيل التشفير: " + AllamErp.Application.Services.FriendlyErrors.Message(ex));
        }
    }

    private void OnSavedChanged(object sender, RoutedEventArgs e)
    {
        if (_mode != Mode.ShowCode) return;
        PrimaryButton.IsEnabled = ConfirmSavedCheck.IsChecked == true;
    }

    private void OnCopyCode(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_pendingCode)) return;

        try
        {
            Clipboard.SetText(_pendingCode);
            SetFeedback("اتنسخ ✓ — الصقه في مذكرة أو ملف عندك.");
        }
        catch (Exception ex)
        {
            SetFeedback("تعذر النسخ: " + AllamErp.Application.Services.FriendlyErrors.Message(ex));
        }
    }

    private void OnSaveCode(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_pendingCode)) return;

        var dialog = new SaveFileDialog
        {
            Title = "حفظ كود الاسترجاع",
            FileName = $"allam-recovery-code-{DateTime.Now:dd/MM/yyyy}.txt",
            DefaultExt = ".txt",
            Filter = "ملف نصي (*.txt)|*.txt",
            AddExtension = true,
            OverwritePrompt = true,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
        };

        if (dialog.ShowDialog(this) != true) return;

        try
        {
            File.WriteAllText(dialog.FileName, BuildRecoveryFileText(_pendingCode), new UTF8Encoding(true));
            SetFeedback("اتحفظ في: " + dialog.FileName);
        }
        catch (Exception ex)
        {
            SetFeedback("تعذر الحفظ: " + AllamErp.Application.Services.FriendlyErrors.Message(ex));
        }
    }

    private string BuildRecoveryFileText(string code)
    {
        var text = new StringBuilder();
        text.AppendLine("كود استرجاع قاعدة البيانات — علام تكستايل");
        text.AppendLine("==========================================");
        text.AppendLine();
        text.AppendLine("الكود:");
        text.AppendLine(code);
        text.AppendLine();
        text.AppendLine("تاريخ الإنشاء: " + DateTime.Now.ToString(AppDate.DisplayFormatWithTime));
        text.AppendLine("الجهاز: " + Environment.MachineName);
        text.AppendLine("مسار قاعدة البيانات: " + _databasePath);
        text.AppendLine();
        text.AppendLine("إزاي تستخدمه:");
        text.AppendLine("1) افتح البرنامج، وفي شاشة كلمة السر اضغط «نسيت كلمة السر — استخدم كود الاسترجاع».");
        text.AppendLine("2) الصق الكود ده في الخانة واضغط «استرجاع».");
        text.AppendLine("3) البرنامج هيطلب منك كلمة سر جديدة، والقاعدة هتفتح بكل بياناتها.");
        text.AppendLine();
        text.AppendLine("حافظ على الملف ده في مكان آمن. أي حد معاه الكود ده يقدر يفتح قاعدة البيانات.");
        return text.ToString();
    }

    private void SetFeedback(string message)
    {
        SaveFeedback.Text = message;

        _feedbackTimer?.Stop();
        _feedbackTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        _feedbackTimer.Tick += (_, _) =>
        {
            _feedbackTimer?.Stop();
            SaveFeedback.Text = SaveHint;
        };
        _feedbackTimer.Start();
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
        ClearMessage();
    }

    private void OnSkip(object sender, RoutedEventArgs e)
    {
        Passphrase = null;
        DialogResult = true;
        Close();
    }
}
