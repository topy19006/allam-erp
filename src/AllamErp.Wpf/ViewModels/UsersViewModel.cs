using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed class UserItem
{
    public UserItem(UserRow row)
    {
        Id = row.Id;
        UserName = row.UserName;
        FullName = row.FullName;
        RoleName = row.RoleName;
        Status = row.IsActive ? "نشط" : "موقوف";
        LastLogin = row.LastLoginAt?.ToString(AppDate.DisplayFormatWithTime, CultureInfo.InvariantCulture) ?? "لم يدخل بعد";
        Pin = row.HasPin ? "مفعّل" : "—";
        Employee = row.EmployeeName ?? "—";
        Locked = row.LockedUntil is { } until && until > DateTime.UtcNow
            ? until.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture)
            : "—";
    }

    public int Id { get; }
    public string UserName { get; }
    public string FullName { get; }
    public string RoleName { get; }
    public string Status { get; }
    public string LastLogin { get; }
    public string Pin { get; }
    public string Employee { get; }
    public string Locked { get; }
}

public sealed class AttemptItem
{
    public AttemptItem(LoginAttemptRow row)
    {
        UserName = row.UserName;
        When = row.At.ToLocalTime().ToString(AppDate.DisplayFormatWithTime, CultureInfo.InvariantCulture);
        Result = row.Success ? "نجح" : "فشل";
        Method = row.Method == "pin" ? "PIN" : "كلمة سر";
        Reason = row.Reason ?? "—";
    }

    public string UserName { get; }
    public string When { get; }
    public string Result { get; }
    public string Method { get; }
    public string Reason { get; }
}

public sealed class RoleCardItem
{
    public RoleCardItem(RoleCardRow row)
    {
        Id = row.Id;
        NameAr = row.NameAr;
        Description = row.Description ?? "بدون وصف";
        Users = row.UserCount.ToString(CultureInfo.InvariantCulture);
        DeleteModules = row.ModulesWithDelete.Count == 0 ? "—" : string.Join("، ", row.ModulesWithDelete);
        ExportModules = row.ModulesWithExport.Count == 0 ? "—" : string.Join("، ", row.ModulesWithExport);
        Full = row.ModulesWithFull.ToString(CultureInfo.InvariantCulture);
        Cost = row.CanViewCost ? "يشوف التكلفة" : "بدون تكلفة";
    }

    public int Id { get; }
    public string NameAr { get; }
    public string Description { get; }
    public string Users { get; }
    public string DeleteModules { get; }
    public string ExportModules { get; }
    public string Full { get; }
    public string Cost { get; }
}

/// <summary>
/// المستخدمون: إضافة وتعطيل وتصفير كلمة سر، الـPIN ودخول الورشة، الربط بالموظف،
/// ومحاولات الدخول والقفل وآخر دخول، ومراجعة الأدوار والصلاحيات (بند ١١ و١٨).
/// </summary>
public sealed partial class UsersViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly UserAdminService _users;
    private readonly PermissionAdminService _roles;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;
    private readonly RoleAdminService? _roleAdmin;
    private readonly SecurityAuditService? _security;
    private readonly AllamErp.Application.Security.UserSessionService? _sessions;

    [ObservableProperty] private bool isLoading;

    /// <summary>
    /// أول تحميل ناجح خلص؟ قبل كده مفيش أرقام على الشاشة، فالهيكل الرمادي هو اللي بيتعرض؛ وبعديه
    /// أي تحميل تاني «تحديث» فوق أرقام موجودة — لازم تبان قديمة لحد ما الجديدة توصل.
    /// </summary>
    private bool _hasLoadedOnce;

    /// <summary>لسه مفيش بيانات على الشاشة: الهيكل الرمادي بيغطيها (أول تحميل بس).</summary>
    public bool ShowSkeleton => _showLoadingVisual && !_hasLoadedOnce;

    /// <summary>تحديث فوق بيانات موجودة: علامة بس — مش بيغطي الشاشة ومش بيمنع الاستخدام.</summary>
    public bool ShowRefreshing => _showLoadingVisual && _hasLoadedOnce;

    // ---------------- علامة التحميل متأخرة ١٨٠ مللي: مفيش وميض على الشاشات السريعة ----------------

    /// <summary>
    /// مدة التأخير البصري قبل ما الهيكل أو العلامة يظهروا: الشاشة اللي بتحمّل في أقل من كده
    /// مش بتشوف ومضة خالص — والبطيئة بس هي اللي بتشوف العلامة.
    /// </summary>
    private const int VisualDelayMs = 180;

    private bool _showLoadingVisual;
    private int _visualToken;

    partial void OnIsLoadingChanged(bool value)
    {
        if (value)
        {
            var token = ++_visualToken;
            _ = ShowLoadingVisualAfterDelayAsync(token);
            return;
        }

        _visualToken++;
        SetLoadingVisual(false);
    }

    private async System.Threading.Tasks.Task ShowLoadingVisualAfterDelayAsync(int token)
    {
        await System.Threading.Tasks.Task.Delay(VisualDelayMs);
        if (token == _visualToken && IsLoading) SetLoadingVisual(true);
    }

    private void SetLoadingVisual(bool value)
    {
        if (_showLoadingVisual == value) return;
        _showLoadingVisual = value;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }

    /// <summary>التحميل نجح وطلع بيانات — من هنا ورايح أي تحميل تاني «تحديث».</summary>
    private void MarkLoaded()
    {
        if (_hasLoadedOnce) return;
        _hasLoadedOnce = true;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private string newUserName = string.Empty;
    [ObservableProperty] private string newFullName = string.Empty;
    [ObservableProperty] private string newPassword = string.Empty;
    [ObservableProperty] private OptionItem? newRole;
    [ObservableProperty] private UserItem? selected;
    [ObservableProperty] private string pinText = string.Empty;
    [ObservableProperty] private string workshopUser = string.Empty;
    [ObservableProperty] private string workshopPin = string.Empty;
    [ObservableProperty] private string temporaryPassword = string.Empty;
    [ObservableProperty] private bool onlyFailed = true;

    /// <summary>بند ١٩: كلمة سر اللي بيعمل تصفير كلمة سر مستخدم تاني.</summary>
    [ObservableProperty] private string confirmPasswordText = string.Empty;

    /// <summary>بند ١١ و١٨: الأدوار ووصفها وتقرير المراجعة.</summary>
    [ObservableProperty] private RoleCardItem? selectedRoleCard;
    [ObservableProperty] private string roleDescription = string.Empty;
    [ObservableProperty] private string copyRoleName = string.Empty;
    [ObservableProperty] private string reviewReportText = string.Empty;

    public UsersViewModel(UserAdminService users, PermissionAdminService roles, ICurrentUser currentUser, IClock clock,
        RoleAdminService? roleAdmin = null, SecurityAuditService? security = null,
        AllamErp.Application.Security.UserSessionService? sessions = null)
    {
        _sessions = sessions;
        _users = users;
        _roles = roles;
        _currentUser = currentUser;
        _clock = clock;
        _roleAdmin = roleAdmin;
        _security = security;
    }

    public ObservableCollection<RoleCardItem> RoleCards { get; } = new();
    public ObservableCollection<string> SuspiciousDevices { get; } = new();

    public ObservableCollection<UserItem> Users { get; } = new();
    public ObservableCollection<OptionItem> Roles { get; } = new();
    public ObservableCollection<AttemptItem> Attempts { get; } = new();

    /// <summary>الجلسات المفتوحة دلوقتي على الأجهزة — المدير بيقفل منها أي جلسة مش عليها صاحبها.</summary>
    public ObservableCollection<SessionRowItem> Sessions { get; } = new();

    private readonly List<UserItem> _allUsers = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyUserFilter();

    /// <summary>بحث في المستخدمين باسم الدخول أو الاسم — من غير إعادة تحميل الشاشة.</summary>
    private void ApplyUserFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Users.Clear();
        foreach (var row in _allUsers)
        {
            if (term.Length == 0
                || row.UserName.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.FullName.Contains(term, StringComparison.OrdinalIgnoreCase))
                Users.Add(row);
        }
    }

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            Roles.Clear();
            foreach (var role in await _roles.RolesAsync()) Roles.Add(new OptionItem(role.Id, role.NameAr));
            NewRole ??= Roles.FirstOrDefault();

            _allUsers.Clear();
            foreach (var user in await _users.ListAsync()) _allUsers.Add(new UserItem(user));
            ApplyUserFilter();
            Selected ??= Users.FirstOrDefault();

            Attempts.Clear();
            foreach (var attempt in await _users.AttemptsAsync(_clock.Today.AddDays(-7), _clock.Today, OnlyFailed))
            {
                Attempts.Add(new AttemptItem(attempt));
            }

            Sessions.Clear();
            if (_sessions is not null)
            {
                foreach (var session in await _sessions.ActiveAsync()) Sessions.Add(new SessionRowItem(session));
            }

            // بند ٥: أجهزة بتفشل في الدخول كتير — تنبيه للمدير.
            SuspiciousDevices.Clear();
            if (_security is not null)
            {
                foreach (var device in await _security.SuspiciousMachinesAsync())
                {
                    SuspiciousDevices.Add($"{device.MachineName}: {device.Failures} محاولة فاشلة " +
                                          $"(آخرها {device.LastFailureAt.ToLocalTime():MM-dd HH:mm})");
                }
            }

            // بند ١١: الأدوار ووصفها وعدد المستخدمين وصلاحيات الحذف.
            if (_roleAdmin is not null)
            {
                RoleCards.Clear();
                foreach (var role in await _roleAdmin.RolesAsync()) RoleCards.Add(new RoleCardItem(role));
                SelectedRoleCard ??= RoleCards.FirstOrDefault();
                RoleDescription = SelectedRoleCard?.Description ?? string.Empty;
            }
            MarkLoaded();
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task CreateAsync()
    {
        if (NewRole is null)
        {
            StatusMessage = "اختار الدور";
            return;
        }

        var result = await _users.CreateAsync(NewUserName, NewFullName, NewRole.Id, NewPassword,
            mustChangePassword: true, employeeId: null);

        StatusMessage = result.IsSuccess ? $"اتضاف المستخدم {NewUserName} (لازم يغيّر كلمة السر أول دخول)" : result.Error.Message;
        if (result.IsSuccess)
        {
            NewUserName = string.Empty;
            NewFullName = string.Empty;
            NewPassword = string.Empty;
            await LoadAsync();
        }
    }

    [RelayCommand]
    private async Task ToggleActiveAsync(UserItem? item)
    {
        if (item is null) return;
        var isActive = item.Status == "نشط";
        var result = await _users.SetActiveAsync(item.Id, !isActive);
        StatusMessage = result.IsSuccess ? $"{(isActive ? "اتوقف" : "اتفعّل")} {item.UserName}" : result.Error.Message;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task ResetPasswordAsync(UserItem? item)
    {
        if (item is null) return;

        // بند ١٩: تصفير كلمة سر حد تاني محتاج كلمة سر اللي بيعمل العملية.
        if (string.IsNullOrWhiteSpace(ConfirmPasswordText))
        {
            StatusMessage = "اكتب كلمة المرور بتاعتك في خانة «كلمة سرك للتأكيد» قبل ما تصفّر كلمة سر حد تاني";
            return;
        }

        var result = await _users.ResetPasswordAsync(item.Id, ConfirmPasswordText);
        ConfirmPasswordText = string.Empty;
        if (result.IsSuccess)
        {
            TemporaryPassword = result.Value;
            StatusMessage = $"كلمة سر مؤقتة لـ {item.UserName}: {result.Value} — لازم يغيّرها أول دخول";
        }
        else
        {
            StatusMessage = result.Error.Message;
        }
    }

    [RelayCommand]
    private async Task SetPinAsync()
    {
        if (Selected is null)
        {
            StatusMessage = "اختار مستخدم";
            return;
        }

        var result = await _users.SetPinAsync(Selected.Id, PinText);
        StatusMessage = result.IsSuccess ? $"اتظبط PIN لـ {Selected.UserName}" : result.Error.Message;
        PinText = string.Empty;
        await LoadAsync();
    }

    partial void OnSelectedRoleCardChanged(RoleCardItem? value) =>
        RoleDescription = value?.Description ?? string.Empty;

    /// <summary>بند ١١: وصف الدور — لمين الدور ده وإيه المسموح له.</summary>
    [RelayCommand]
    private async Task SaveRoleDescriptionAsync()
    {
        if (_roleAdmin is null || SelectedRoleCard is null) return;
        var result = await _roleAdmin.SetDescriptionAsync(SelectedRoleCard.Id, RoleDescription);
        StatusMessage = result.IsSuccess ? "اتحفظ وصف الدور" : result.Error.Message;
        await LoadAsync();
    }

    /// <summary>بند ١١: نسخ دور موجود بنفس صلاحياته.</summary>
    [RelayCommand]
    private async Task CopyRoleAsync()
    {
        if (_roleAdmin is null || SelectedRoleCard is null) return;
        var result = await _roleAdmin.CopyRoleAsync(SelectedRoleCard.Id, CopyRoleName, CopyRoleName);
        StatusMessage = result.IsSuccess
            ? $"اتعمل دور جديد «{result.Value.NameAr}» بنفس صلاحيات {SelectedRoleCard.NameAr}"
            : result.Error.Message;
        if (result.IsSuccess) CopyRoleName = string.Empty;
        await LoadAsync();
    }

    /// <summary>بند ١٨: تقرير مراجعة الصلاحيات — مين عنده حذف، مين عنده كل حاجة، ومين مش دخل من ٩٠ يوم.</summary>
    [RelayCommand]
    private async Task LoadReviewAsync()
    {
        if (_roleAdmin is null) return;
        ReviewReportText = string.Join(Environment.NewLine, await _roleAdmin.ExportReviewLinesAsync());
        StatusMessage = "تقرير مراجعة الصلاحيات اتجهز";
    }

    [RelayCommand]
    private async Task UnlockAsync(UserItem? item)
    {
        if (item is null) return;
        var result = await _users.UnlockAsync(item.Id);
        StatusMessage = result.IsSuccess ? $"اتفتح قفل {item.UserName}" : result.Error.Message;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task WorkshopLoginAsync()
    {
        var result = await _users.PinLoginAsync(WorkshopUser, WorkshopPin);
        if (result.IsFailure)
        {
            StatusMessage = result.Error.Message;
            return;
        }

        _currentUser.SignIn(result.Value);
        StatusMessage = $"دخول ورشة لـ {result.Value.FullName} — صلاحيات يومية بس وبدون تكلفة أو أرباح";
        WorkshopPin = string.Empty;
    }

    /// <summary>قفل جلسة مستخدم من جدول الجلسات المفتوحة — الفحص والتدقيق في الخدمة.</summary>
    [RelayCommand]
    private async Task CloseSessionAsync(SessionRowItem? row)
    {
        if (row is null || _sessions is null) return;

        var result = await _sessions.AdminEndAsync(row.Id);
        StatusMessage = result.IsSuccess
            ? $"اتقفلت جلسة {row.UserName} على {row.Where}"
            : result.Error.Message;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    partial void OnOnlyFailedChanged(bool value) => _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadAsync);
}
