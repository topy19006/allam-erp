using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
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
        LastLogin = row.LastLoginAt?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "لم يدخل بعد";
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
        When = row.At.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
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

/// <summary>
/// المستخدمون: إضافة وتعطيل وتصفير كلمة سر، الـPIN ودخول الورشة، الربط بالموظف،
/// ومحاولات الدخول والقفل وآخر دخول.
/// </summary>
public sealed partial class UsersViewModel : ObservableObject
{
    private readonly UserAdminService _users;
    private readonly PermissionAdminService _roles;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    [ObservableProperty] private bool isLoading = true;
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

    public UsersViewModel(UserAdminService users, PermissionAdminService roles, ICurrentUser currentUser, IClock clock)
    {
        _users = users;
        _roles = roles;
        _currentUser = currentUser;
        _clock = clock;
    }

    public ObservableCollection<UserItem> Users { get; } = new();
    public ObservableCollection<OptionItem> Roles { get; } = new();
    public ObservableCollection<AttemptItem> Attempts { get; } = new();

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            Roles.Clear();
            foreach (var role in await _roles.RolesAsync()) Roles.Add(new OptionItem(role.Id, role.NameAr));
            NewRole ??= Roles.FirstOrDefault();

            Users.Clear();
            foreach (var user in await _users.ListAsync()) Users.Add(new UserItem(user));
            Selected ??= Users.FirstOrDefault();

            Attempts.Clear();
            foreach (var attempt in await _users.AttemptsAsync(_clock.Today.AddDays(-7), _clock.Today, OnlyFailed))
            {
                Attempts.Add(new AttemptItem(attempt));
            }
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
        var result = await _users.ResetPasswordAsync(item.Id);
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

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    partial void OnOnlyFailedChanged(bool value) => _ = LoadAsync();
}
