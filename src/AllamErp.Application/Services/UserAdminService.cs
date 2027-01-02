using System.Security.Cryptography;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record UserRow(int Id, string UserName, string FullName, int RoleId, string RoleName, bool IsActive,
    bool MustChangePassword, int FailedAttempts, DateTime? LockedUntil, DateTime? LastLoginAt, bool HasPin,
    int? EmployeeId, string? EmployeeName, string? PrinterA4, string? PrinterReceipt);

public sealed record LoginAttemptRow(string UserName, DateTime At, bool Success, string Method, string? Reason,
    string? MachineName);

public sealed record PasswordPolicy(int MinLength, bool RequireSymbol, int ExpiryDays, int HistoryCount,
    int LockoutMinutes, int MinClasses = PasswordRules.DefaultMinClasses);

/// <summary>
/// إدارة المستخدمين: إضافة وتعطيل وتصفير كلمة سر وإجبار التغيير، وربط الحساب بالموظف،
/// ودخول الورشة بالـPIN بصلاحيات محدودة، وتقرير محاولات الدخول والقفل.
/// </summary>
public sealed class UserAdminService
{
    /// <summary>الوحدات المتاحة لدخول الورشة بالـPIN: يومية العامل بس.</summary>
    private static readonly string[] WorkshopModules =
    {
        Modules.Dashboard, Modules.Production, Modules.ProductionLog
    };

    private readonly IAppDbContext _db;
    private readonly IPasswordHasher _hasher;
    private readonly SettingsService _settings;
    private readonly ApprovalService _approvals;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;
    private readonly SensitiveActionService? _sensitive;
    private readonly SecurityAuditService? _security;

    public UserAdminService(IAppDbContext db, IPasswordHasher hasher, SettingsService settings,
        ApprovalService approvals, IAuditWriter audit, ICurrentUser currentUser, IClock clock,
        SensitiveActionService? sensitive = null, SecurityAuditService? security = null)
    {
        _sensitive = sensitive;
        _security = security;
        _db = db;
        _hasher = hasher;
        _settings = settings;
        _approvals = approvals;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<List<UserRow>> ListAsync(CancellationToken cancellationToken = default)
    {
        var users = await (
            from user in _db.Users.AsNoTracking()
            join role in _db.Roles.AsNoTracking() on user.RoleId equals role.Id into roles
            from role in roles.DefaultIfEmpty()
            orderby user.Id
            select new
            {
                user.Id, user.UserName, user.FullName, user.RoleId,
                RoleName = role == null ? "—" : (role.NameAr == "" ? role.Name : role.NameAr),
                user.IsActive, user.MustChangePassword, user.FailedAttempts, user.LockedUntil, user.LastLoginAt,
                user.PinHash, user.EmployeeId, user.PrinterA4, user.PrinterReceipt
            }).ToListAsync(cancellationToken);

        var employees = await _db.Employees.AsNoTracking()
            .Select(e => new { e.Id, e.FullName }).ToListAsync(cancellationToken);

        return users.Select(u => new UserRow(u.Id, u.UserName, u.FullName, u.RoleId, u.RoleName, u.IsActive,
            u.MustChangePassword, u.FailedAttempts, u.LockedUntil, u.LastLoginAt,
            !string.IsNullOrWhiteSpace(u.PinHash), u.EmployeeId,
            employees.FirstOrDefault(e => e.Id == u.EmployeeId)?.FullName, u.PrinterA4, u.PrinterReceipt)).ToList();
    }

    /// <summary>إدارة المستخدمين محتاجة صلاحية على الإعدادات — مش أي حد يقدر يضيف أو يعطّل حساب.</summary>
    private Result Guard(PermissionAction action) =>
        _currentUser.HasSignedOut
            ? Result.Failure(new Error("session.ended", "الجلسة اتقفلت — سجّل الدخول من جديد"))
            : _currentUser.UserId is null
            ? Result.Success()
            : _currentUser.HasPermission(Modules.Settings, action)
                ? Result.Success()
                : Result.Failure(PermissionGuard.Denied(Modules.Settings, action));

    public async Task<Result<User>> CreateAsync(string userName, string fullName, int roleId, string password,
        bool mustChangePassword, int? employeeId, CancellationToken cancellationToken = default)
    {
        var guard = Guard(PermissionAction.Create);
        if (guard.IsFailure) return Result.Failure<User>(guard.Error);
        if (string.IsNullOrWhiteSpace(userName))
            return Result.Failure<User>(new Error("user.name", "اسم المستخدم مطلوب"));
        if (await _db.Users.AnyAsync(u => u.UserName == userName, cancellationToken))
            return Result.Failure<User>(new Error("user.duplicate", "اسم المستخدم مستخدم بالفعل"));
        if (!await _db.Roles.AnyAsync(r => r.Id == roleId, cancellationToken))
            return Result.Failure<User>(new Error("user.role", "الدور غير موجود"));

        var policy = await PasswordPolicyAsync(cancellationToken);
        var check = Validate(password, policy, userName);
        if (check.IsFailure) return Result.Failure<User>(check.Error);

        var user = new User
        {
            UserName = userName.Trim(),
            FullName = fullName?.Trim() ?? string.Empty,
            RoleId = roleId,
            PasswordHash = _hasher.Hash(password),
            MustChangePassword = mustChangePassword,
            IsActive = true,
            CreatedAt = _clock.UtcNow,
            EmployeeId = employeeId,
            LastPasswordChangeAt = _clock.UtcNow
        };

        _db.Users.Add(user);
        await _db.SaveChangesAsync(cancellationToken);
        _db.PasswordHistories.Add(new PasswordHistory
        {
            UserId = user.Id, PasswordHash = user.PasswordHash, ChangedAt = _clock.UtcNow
        });
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("user.create", nameof(User), user.Id.ToString(),
            newValueJson: $"{user.UserName};role={roleId};employee={employeeId}", cancellationToken: cancellationToken);
        return Result.Success(user);
    }

    public async Task<Result> SetActiveAsync(int userId, bool isActive, CancellationToken cancellationToken = default)
    {
        var guard = Guard(PermissionAction.Edit);
        if (guard.IsFailure) return guard;
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null) return Result.Failure(new Error("user.missing", "المستخدم غير موجود"));
        if (!isActive && user.Id == _currentUser.UserId)
            return Result.Failure(new Error("user.self", "مينفعش تعطّل حسابك إنت"));

        // مايفضلش النظام بلا مدير: آخر حساب نشط عنده صلاحية تعديل الإعدادات مايتعطّلش.
        if (!isActive && user.IsActive && await IsLastActiveAdminAsync(user.Id, cancellationToken))
            return Result.Failure(new Error("user.lastAdmin",
                "ده آخر حساب مدير نشط. عيّن مدير تاني الأول قبل ما تعطّله."));

        var before = user.IsActive;
        user.IsActive = isActive;
        if (!isActive)
        {
            user.FailedAttempts = 0;
            user.LockedUntil = null;
        }

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync(isActive ? "user.enable" : "user.disable", nameof(User), user.Id.ToString(),
            oldValueJson: before.ToString(), newValueJson: isActive.ToString(), cancellationToken: cancellationToken);
        return Result.Success();
    }

    /// <summary>
    /// تصفير كلمة السر (بند ١٩): كلمة مؤقتة جديدة وإجبار التغيير عند أول دخول،
    /// بعد تأكيد كلمة سر اللي بيعمل العملية، وبإشعار للمستخدم صاحب الحساب.
    /// </summary>
    public async Task<Result<string>> ResetPasswordAsync(int userId, string operatorPassword,
        CancellationToken cancellationToken = default)
    {
        // تصفير كلمة سر حد تاني صلاحية إعدادات — من غير الفحص ده أي مستخدم كان يقدر
        // ياخد حساب المدير بكلمة سر مؤقتة يعرفها هو.
        var guard = Guard(PermissionAction.Edit);
        if (guard.IsFailure) return Result.Failure<string>(guard.Error);

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null) return Result.Failure<string>(new Error("user.missing", "المستخدم غير موجود"));

        if (_sensitive is not null)
        {
            var confirm = await _sensitive.ConfirmAsync(operatorPassword, SensitiveActionService.UserPasswordReset,
                $"تصفير كلمة سر {user.UserName}", cancellationToken);
            if (confirm.IsFailure) return Result.Failure<string>(confirm.Error);
            var ticket = _sensitive.Require(SensitiveActionService.UserPasswordReset);
            if (ticket.IsFailure) return Result.Failure<string>(ticket.Error);
        }

        var temporary = GenerateTemporaryPassword();
        user.PasswordHash = _hasher.Hash(temporary);
        user.MustChangePassword = true;
        user.FailedAttempts = 0;
        user.LockedUntil = null;
        user.LastPasswordChangeAt = _clock.UtcNow;

        _db.PasswordHistories.Add(new PasswordHistory
        {
            UserId = user.Id, PasswordHash = user.PasswordHash, ChangedAt = _clock.UtcNow
        });

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("user.resetPassword", nameof(User), user.Id.ToString(),
            reason: $"صفر كلمة سر {user.UserName} — بواسطة {_currentUser.UserName ?? "النظام"}",
            cancellationToken: cancellationToken);

        if (_security is not null)
        {
            await _security.NotifyAsync(user.Id, "تم تصفير كلمة المرور",
                $"كلمة المرور بتاعتك اتغيرت بواسطة {_currentUser.FullName ?? _currentUser.UserName ?? "الإدارة"}. " +
                "استخدم الكلمة المؤقتة اللي اتسلمت لك وغيّرها أول ما تدخل.", "warning", cancellationToken);
        }

        return Result.Success(temporary);
    }

    public async Task<Result> ChangePasswordAsync(int userId, string currentPassword, string newPassword,
        CancellationToken cancellationToken = default)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null) return Result.Failure(new Error("user.missing", "المستخدم غير موجود"));
        if (!_hasher.Verify(currentPassword, user.PasswordHash))
            return Result.Failure(new Error("user.current", "كلمة المرور الحالية غير صحيحة"));

        var policy = await PasswordPolicyAsync(cancellationToken);
        var check = Validate(newPassword, policy);
        if (check.IsFailure) return check;

        if (policy.HistoryCount > 0)
        {
            var recent = await _db.PasswordHistories.AsNoTracking()
                .Where(h => h.UserId == userId)
                .OrderByDescending(h => h.ChangedAt)
                .Take(policy.HistoryCount)
                .Select(h => h.PasswordHash)
                .ToListAsync(cancellationToken);

            if (recent.Any(hash => _hasher.Verify(newPassword, hash)))
                return Result.Failure(new Error("user.reused",
                    $"مينفعش تعيد آخر {policy.HistoryCount} كلمات سر استخدمتها"));
        }

        user.PasswordHash = _hasher.Hash(newPassword);
        user.MustChangePassword = false;
        user.LastPasswordChangeAt = _clock.UtcNow;
        _db.PasswordHistories.Add(new PasswordHistory
        {
            UserId = userId, PasswordHash = user.PasswordHash, ChangedAt = _clock.UtcNow
        });

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("user.changePassword", nameof(User), userId.ToString(),
            cancellationToken: cancellationToken);
        return Result.Success();
    }

    public async Task<Result> SetPinAsync(int userId, string pin, CancellationToken cancellationToken = default)
    {
        var guard = Guard(PermissionAction.Edit);
        if (guard.IsFailure) return guard;
        if (string.IsNullOrWhiteSpace(pin) || pin.Length is < 4 or > 8 || !pin.All(char.IsDigit))
            return Result.Failure(new Error("user.pin", "الـPIN من 4 إلى 8 أرقام"));

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null) return Result.Failure(new Error("user.missing", "المستخدم غير موجود"));

        user.PinHash = _hasher.Hash(pin);
        user.PinSetAt = _clock.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("user.pin", nameof(User), userId.ToString(), cancellationToken: cancellationToken);
        return Result.Success();
    }

    public async Task<Result> ClearPinAsync(int userId, CancellationToken cancellationToken = default)
    {
        var guard = Guard(PermissionAction.Edit);
        if (guard.IsFailure) return guard;
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null) return Result.Failure(new Error("user.missing", "المستخدم غير موجود"));
        user.PinHash = null;
        user.PinSetAt = null;
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("user.pin.clear", nameof(User), userId.ToString(), cancellationToken: cancellationToken);
        return Result.Success();
    }

    /// <summary>دخول سريع للورشة بالـPIN بصلاحيات يومية محدودة (بدون تكلفة ولا أرباح).</summary>
    public async Task<Result<SessionUser>> PinLoginAsync(string userName, string pin,
        CancellationToken cancellationToken = default)
    {
        var enabled = await _settings.GetBoolAsync(AdminSettingKeys.WorkshopPinEnabled, true, cancellationToken);
        if (!enabled)
            return Result.Failure<SessionUser>(new Error("pin.disabled", "دخول الورشة بالـPIN مقفول من الإعدادات"));

        var user = await _db.Users.Include(u => u.Role)
            .FirstOrDefaultAsync(u => u.UserName == userName, cancellationToken);

        if (user is null || !user.IsActive || string.IsNullOrWhiteSpace(user.PinHash)
            || !_hasher.Verify(pin, user.PinHash))
        {
            // الـPIN ٤ أرقام: من غير عدّاد وقفل، أي حد واقف على الجهاز يجرّب لحد ما يخش.
            // نفس سقف الدخول بكلمة السر: ٥ محاولات وبعدها قفل مؤقت.
            if (user is not null && user.IsActive)
            {
                user.FailedAttempts++;
                if (user.FailedAttempts >= AuthService.MaxFailedAttempts)
                {
                    var lockMinutes = Math.Max(1, (int)await _settings.GetDecimalAsync(
                        AdminSettingKeys.LockoutMinutes, 15m, cancellationToken));
                    user.LockedUntil = _clock.UtcNow.AddMinutes(lockMinutes);
                    user.FailedAttempts = 0;
                }

                await _db.SaveChangesAsync(cancellationToken);
            }

            await LogAttemptAsync(userName, false, "pin", "PIN غلط أو حساب غير مفعّل", cancellationToken);
            return Result.Failure<SessionUser>(new Error("pin.invalid", "الـPIN غير صحيح"));
        }

        if (user.LockedUntil.HasValue && user.LockedUntil.Value > _clock.UtcNow)
            return Result.Failure<SessionUser>(new Error("pin.locked", "الحساب مقفل مؤقتًا"));

        user.FailedAttempts = 0;
        user.LockedUntil = null;
        await LogAttemptAsync(userName, true, "pin", null, cancellationToken);

        var permissions = WorkshopModules.ToDictionary(module => module,
            _ => new ModulePermission(CanView: true, CanCreate: true, CanEdit: false, CanDelete: false));

        return Result.Success(new SessionUser
        {
            UserId = user.Id,
            UserName = user.UserName,
            FullName = user.FullName,
            RoleName = "ورشة (PIN)",
            CanViewCost = false,
            MustChangePassword = false,
            Permissions = permissions
        });
    }

    public async Task LogAttemptAsync(string userName, bool success, string method, string? reason,
        CancellationToken cancellationToken = default)
    {
        _db.LoginAttempts.Add(new LoginAttempt
        {
            UserName = userName,
            At = _clock.UtcNow,
            Success = success,
            Method = method,
            Reason = reason,
            MachineName = Environment.MachineName
        });
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task<List<LoginAttemptRow>> AttemptsAsync(DateOnly fromDate, DateOnly toDate, bool onlyFailed,
        CancellationToken cancellationToken = default)
    {
        var from = LocalDayRange.StartUtc(fromDate);
        var to = LocalDayRange.EndUtcInclusive(toDate);

        var query = _db.LoginAttempts.AsNoTracking().Where(a => a.At >= from && a.At <= to);
        if (onlyFailed) query = query.Where(a => !a.Success);

        return await query.OrderByDescending(a => a.At).Take(300)
            .Select(a => new LoginAttemptRow(a.UserName, a.At, a.Success, a.Method, a.Reason, a.MachineName))
            .ToListAsync(cancellationToken);
    }

    public async Task<Result> UnlockAsync(int userId, CancellationToken cancellationToken = default)
    {
        var guard = Guard(PermissionAction.Edit);
        if (guard.IsFailure) return guard;
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null) return Result.Failure(new Error("user.missing", "المستخدم غير موجود"));

        user.FailedAttempts = 0;
        user.LockedUntil = null;
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("user.unlock", nameof(User), userId.ToString(), cancellationToken: cancellationToken);
        return Result.Success();
    }

    public async Task<Result> LinkEmployeeAsync(int userId, int? employeeId, CancellationToken cancellationToken = default)
    {
        var guard = Guard(PermissionAction.Edit);
        if (guard.IsFailure) return guard;
        if (employeeId is { } id && !await _db.Employees.AnyAsync(e => e.Id == id, cancellationToken))
            return Result.Failure(new Error("user.employee", "الموظف غير موجود"));

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null) return Result.Failure(new Error("user.missing", "المستخدم غير موجود"));

        var before = user.EmployeeId;
        user.EmployeeId = employeeId;
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("user.linkEmployee", nameof(User), userId.ToString(),
            oldValueJson: before?.ToString(), newValueJson: employeeId?.ToString(), cancellationToken: cancellationToken);
        return Result.Success();
    }

    public async Task<Result> SavePrintersAsync(int userId, string? printerA4, string? printerReceipt,
        CancellationToken cancellationToken = default)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null) return Result.Failure(new Error("user.missing", "المستخدم غير موجود"));

        user.PrinterA4 = printerA4;
        user.PrinterReceipt = printerReceipt;
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("user.printers", nameof(User), userId.ToString(),
            newValueJson: $"{printerA4};{printerReceipt}", cancellationToken: cancellationToken);
        return Result.Success();
    }

    public async Task<PasswordPolicy> PasswordPolicyAsync(CancellationToken cancellationToken = default) =>
        await ReadPolicyAsync(_settings, cancellationToken);

    /// <summary>قراءة سياسة كلمة السر من الإعدادات — بتستخدمها شاشة الدخول كمان.</summary>
    public static async Task<PasswordPolicy> ReadPolicyAsync(SettingsService settings,
        CancellationToken cancellationToken = default)
    {
        return new PasswordPolicy(
            (int)await settings.GetDecimalAsync(AdminSettingKeys.PasswordMinLength, 8m, cancellationToken),
            await settings.GetBoolAsync(AdminSettingKeys.PasswordRequireSymbol, false, cancellationToken),
            (int)await settings.GetDecimalAsync(AdminSettingKeys.PasswordExpiryDays, 0m, cancellationToken),
            (int)await settings.GetDecimalAsync(AdminSettingKeys.PasswordHistoryCount, 3m, cancellationToken),
            (int)await settings.GetDecimalAsync(AdminSettingKeys.LockoutMinutes, 15m, cancellationToken),
            (int)await settings.GetDecimalAsync(AdminSettingKeys.PasswordMinClasses,
                PasswordRules.DefaultMinClasses, cancellationToken));
    }

    public async Task<Result> SavePasswordPolicyAsync(PasswordPolicy policy, CancellationToken cancellationToken = default)
    {
        var guard = Guard(PermissionAction.Edit);
        if (guard.IsFailure) return guard;
        if (policy.MinLength is < 6 or > 32)
            return Result.Failure(new Error("policy.length", "أقل طول لكلمة السر من 6 إلى 32"));
        if (policy.HistoryCount is < 0 or > 10)
            return Result.Failure(new Error("policy.history", "عدد كلمات السر المحفوظة من 0 إلى 10"));
        if (policy.LockoutMinutes is < 1 or > 1440)
            return Result.Failure(new Error("policy.lockout", "مدة القفل من 1 إلى 1440 دقيقة"));
        if (policy.MinClasses is < 2 or > 4)
            return Result.Failure(new Error("policy.classes", "أنواع الحروف المطلوبة من 2 إلى 4"));

        var before = await PasswordPolicyAsync(cancellationToken);
        await _settings.SetAsync(AdminSettingKeys.PasswordMinLength, policy.MinLength.ToString(), cancellationToken);
        await _settings.SetAsync(AdminSettingKeys.PasswordRequireSymbol, policy.RequireSymbol.ToString(), cancellationToken);
        await _settings.SetAsync(AdminSettingKeys.PasswordExpiryDays, policy.ExpiryDays.ToString(), cancellationToken);
        await _settings.SetAsync(AdminSettingKeys.PasswordHistoryCount, policy.HistoryCount.ToString(), cancellationToken);
        await _settings.SetAsync(AdminSettingKeys.LockoutMinutes, policy.LockoutMinutes.ToString(), cancellationToken);
        await _settings.SetAsync(AdminSettingKeys.PasswordMinClasses, policy.MinClasses.ToString(), cancellationToken);

        await _audit.WriteAsync("settings.passwordPolicy", nameof(AppSetting), "Security",
            oldValueJson: $"{before.MinLength};{before.RequireSymbol};{before.ExpiryDays};{before.HistoryCount}",
            newValueJson: $"{policy.MinLength};{policy.RequireSymbol};{policy.ExpiryDays};{policy.HistoryCount}",
            cancellationToken: cancellationToken);
        return Result.Success();
    }

    public static Result Validate(string password, PasswordPolicy policy, string? userName = null) =>
        PasswordRules.Validate(password, policy, userName);

    private static string GenerateTemporaryPassword()
    {
        const string letters = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz";
        const string digits = "23456789";
        const string symbols = "@#$%";
        var bytes = RandomNumberGenerator.GetBytes(16);
        var buffer = new char[12];
        for (var i = 0; i < 8; i++) buffer[i] = letters[bytes[i] % letters.Length];
        buffer[8] = digits[bytes[8] % digits.Length];
        buffer[9] = digits[bytes[9] % digits.Length];
        buffer[10] = symbols[bytes[10] % symbols.Length];
        buffer[11] = letters[bytes[11] % letters.Length];
        return new string(buffer);
    }

    /// <summary>آخر حساب نشط عنده صلاحية تعديل الإعدادات (يعني مدير)؟</summary>
    private async Task<bool> IsLastActiveAdminAsync(int userId, CancellationToken cancellationToken)
    {
        var adminRoleIds = await _db.RolePermissions
            .Where(p => p.ModuleKey == Modules.Settings && p.CanEdit)
            .Select(p => p.RoleId)
            .Distinct()
            .ToListAsync(cancellationToken);

        if (adminRoleIds.Count == 0) return false;

        var otherAdmins = await _db.Users
            .CountAsync(u => u.Id != userId && u.IsActive && adminRoleIds.Contains(u.RoleId), cancellationToken);

        return otherAdmins == 0;
    }
}
