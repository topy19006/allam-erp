using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public partial class LoginViewModel : ObservableObject
{
    private readonly AuthService _auth;
    private readonly FirstRunSetupService? _firstRun;
    private readonly UserSessionService? _sessions;
    private readonly SecurityAuditService? _audit;
    private readonly SettingsService _settings;

    [ObservableProperty] private string userName = string.Empty;
    [ObservableProperty] private string password = string.Empty;
    [ObservableProperty] private string? errorMessage;
    [ObservableProperty] private bool isBusy;

    /// <summary>بند ٦: أول تشغيل — المدير بيعيّن كلمة السر قبل أي دخول.</summary>
    [ObservableProperty] private bool isFirstRun;
    [ObservableProperty] private string firstRunPassword = string.Empty;
    [ObservableProperty] private string firstRunConfirm = string.Empty;
    [ObservableProperty] private string? firstRunMessage;

    /// <summary>الرسالة دي خطأ (أحمر) ولا تأكيد نجاح (أخضر).</summary>
    [ObservableProperty] private bool firstRunMessageIsError;

    /// <summary>
    /// «تذكرني على الجهاز ده»: بيتحفظ **اسم المستخدم** بس، مش كلمة السر.
    /// الاسم مش سر، وكتابته كل مرة على جهاز المصنع وجع من غير فايدة.
    /// </summary>
    [ObservableProperty] private bool rememberMe;

    /// <summary>إصدار البرنامج من الأسمبلي — مش رقم مكتوب في XAML.</summary>
    public string VersionLabel => AllamErp.Wpf.Services.AppVersion.Label;

    /// <summary>مفتاح الإعداد اللي بيتحفظ فيه اسم المستخدم.</summary>
    internal const string RememberedUserKey = "login.remembered.user";

    /// <summary>بند ٢٠: تحذير إن الحساب مفتوح على جهاز تاني.</summary>
    [ObservableProperty] private string? sessionWarning;
    [ObservableProperty] private bool canEndOtherSession;

    public event EventHandler<SessionUser>? LoggedIn;

    public LoginViewModel(AuthService auth, SettingsService settings, FirstRunSetupService? firstRun = null,
        UserSessionService? sessions = null, SecurityAuditService? audit = null)
    {
        _auth = auth;
        _settings = settings;
        _firstRun = firstRun;
        _sessions = sessions;
        _audit = audit;
    }

    /// <summary>بيتنادى عند فتح شاشة الدخول: بيعرف إذا كانت دي أول مرة والبرنامج لسه مش متظبط.</summary>
    public async Task InitializeAsync()
    {
        try
        {
            IsFirstRun = _firstRun is not null && await _firstRun.IsPendingAsync();
        }
        catch (Exception ex)
        {
            ErrorMessage = $"تعذر قراءة حالة أول تشغيل: {AllamErp.Application.Services.FriendlyErrors.Message(ex)}";
        }

        await LoadRememberedUserAsync();
    }

    /// <summary>بيرجّع اسم المستخدم المحفوظ (لو المستخدم طلب يتفكّر) — الاسم بس، مفيش كلمة سر.</summary>
    private async Task LoadRememberedUserAsync()
    {
        try
        {
            var remembered = await _settings.GetAsync(RememberedUserKey);
            if (string.IsNullOrWhiteSpace(remembered)) return;

            UserName = remembered!;
            RememberMe = true;
        }
        catch (Exception ex)
        {
            // فشل قراءة الاسم مش سبب يمنع الدخول — بس مايتخفيش.
            AllamErp.Application.Services.Swallow.Note(ex, "login:read-remembered-user");
        }
    }

    /// <summary>بيحفظ الاسم لو المربع متعلّم، وبيمسحه لو اتشال — عشان الاختيار يبقى بمعنى.</summary>
    private async Task SaveRememberedUserAsync()
    {
        try
        {
            await _settings.SetAsync(RememberedUserKey, RememberMe ? UserName?.Trim() ?? string.Empty : string.Empty);
        }
        catch (Exception ex)
        {
            AllamErp.Application.Services.Swallow.Note(ex, "login:save-remembered-user");
        }
    }

    [RelayCommand]
    private async Task CompleteFirstRunAsync()
    {
        if (_firstRun is null || IsBusy) return;
        IsBusy = true;
        FirstRunMessage = null;
        FirstRunMessageIsError = false;

        try
        {
            var result = await _firstRun.CompleteAsync("admin", FirstRunPassword, FirstRunConfirm);
            if (result.IsFailure)
            {
                FirstRunMessage = result.Error.Message;
                FirstRunMessageIsError = true;
                return;
            }

            IsFirstRun = false;
            UserName = "admin";
            ErrorMessage = null;
            FirstRunMessage = "اتظبطت كلمة سر المدير. ادخل بيها دلوقتي.";
            FirstRunMessageIsError = false;
        }
        catch (Exception ex)
        {
            FirstRunMessage = $"تعذر إتمام أول تشغيل: {AllamErp.Application.Services.FriendlyErrors.Message(ex)}";
            FirstRunMessageIsError = true;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task LoginAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        ErrorMessage = null;
        SessionWarning = null;
        CanEndOtherSession = false;

        try
        {
            var result = await _auth.LoginAsync(UserName?.Trim() ?? string.Empty, Password ?? string.Empty);
            if (result.IsFailure)
            {
                ErrorMessage = result.Error.Message;
                return;
            }

            await SaveRememberedUserAsync();

            if (_sessions is not null)
            {
                var session = await _sessions.StartAsync(result.Value.UserId, result.Value.UserName);
                if (session.IsFailure)
                {
                    ErrorMessage = session.Error.Message;
                    return;
                }

                // التوكن بيتسجل هنا عشان الخروج/إغلاق البرنامج يقفل الجلسة بدل ما تفضل مفتوحة.
                AllamErp.Application.Security.ActiveSession.Set(session.Value.Token, result.Value.UserId);

                if (session.Value.HasOtherSession)
                {
                    SessionWarning = $"الحساب مفتوح كمان على جهاز {session.Value.OtherMachine}. " +
                                     "لو مش إنت، اقفل الجلسة التانية من هنا.";
                    CanEndOtherSession = true;
                }
            }

            if (_audit is not null) await _audit.LogSignInAsync(result.Value.UserName);


            // بند ٦٤: تقرير ما بعد الاستعادة بيتعرض مرة واحدة قبل ما الشغل يكمل.
            var report = await _settings.GetAsync(AllamErp.Infrastructure.Backup.RestoreService.PostRestoreReportKey);
            if (!string.IsNullOrWhiteSpace(report))
            {
                System.Windows.MessageBox.Show(report, "فحص بعد الاستعادة", System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Information);
                await _settings.SetAsync(AllamErp.Infrastructure.Backup.RestoreService.PostRestoreReportKey, string.Empty);
            }

            LoggedIn?.Invoke(this, result.Value);
        }
        catch (Exception ex)
        {
            ErrorMessage = $"تعذر الاتصال بقاعدة البيانات: {AllamErp.Application.Services.FriendlyErrors.Message(ex)}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task EndOtherSessionsAsync()
    {
        if (_sessions is null || IsBusy) return;

        IsBusy = true;
        try
        {
            var current = await _sessions.ActiveAsync();
            var userId = current.FirstOrDefault()?.UserId;
            if (userId is not { } id) return;

            var result = await _sessions.EndOthersAsync(id);
            SessionWarning = result.IsSuccess ? "اتقفلت الجلسات التانية." : result.Error.Message;
            CanEndOtherSession = !result.IsSuccess;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
