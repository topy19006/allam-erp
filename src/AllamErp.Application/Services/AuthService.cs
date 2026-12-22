using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed class AuthService
{
    public const int MaxFailedAttempts = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    private readonly IAppDbContext _db;
    private readonly IPasswordHasher _hasher;
    private readonly IClock _clock;
    private readonly SettingsService? _settings;

    /// <summary>الإعدادات اختيارية عشان الاختبارات القديمة تقدر تبني الخدمة من غيرها.</summary>
    public AuthService(IAppDbContext db, IPasswordHasher hasher, IClock clock, SettingsService? settings = null)
    {
        _db = db;
        _hasher = hasher;
        _clock = clock;
        _settings = settings;
    }

    public async Task<Result<SessionUser>> LoginAsync(string userName, string password, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrWhiteSpace(password))
            return Result.Failure<SessionUser>(new Error("auth.empty", "أدخل اسم المستخدم وكلمة المرور"));

        var user = await _db.Users.Include(u => u.Role)
            .FirstOrDefaultAsync(u => u.UserName == userName, cancellationToken);

        if (user is null || !user.IsActive)
        {
            await LogAttemptAsync(userName, false, "password", user is null ? "مستخدم غير موجود" : "حساب معطّل",
                cancellationToken);
            return Result.Failure<SessionUser>(new Error("auth.invalid", "اسم المستخدم أو كلمة المرور غير صحيحة"));
        }

        var policy = await PolicyAsync(cancellationToken);
        var now = _clock.UtcNow;
        if (user.LockedUntil.HasValue && user.LockedUntil.Value > now)
        {
            await LogAttemptAsync(userName, false, "password", "حساب مقفل", cancellationToken);
            return Result.Failure<SessionUser>(new Error("auth.locked",
                $"الحساب مقفل مؤقتًا حتى {user.LockedUntil.Value.ToLocalTime():HH:mm}"));
        }

        if (!_hasher.Verify(password, user.PasswordHash))
        {
            user.FailedAttempts++;
            var lockMinutes = Math.Max(1, policy.LockoutMinutes);
            if (user.FailedAttempts >= MaxFailedAttempts)
            {
                user.LockedUntil = now.AddMinutes(lockMinutes);
                user.FailedAttempts = 0;
            }

            await _db.SaveChangesAsync(cancellationToken);
            await LogAttemptAsync(userName, false, "password", "كلمة سر غلط", cancellationToken);
            return Result.Failure<SessionUser>(new Error("auth.invalid", "اسم المستخدم أو كلمة المرور غير صحيحة"));
        }

        user.FailedAttempts = 0;
        user.LockedUntil = null;
        user.LastLoginAt = now;

        // ١٢.٧: انتهاء صلاحية كلمة السر بيجبر التغيير عند الدخول.
        if (policy.ExpiryDays > 0 && user.LastPasswordChangeAt is { } changedAt
                                 && changedAt.AddDays(policy.ExpiryDays) < now)
        {
            user.MustChangePassword = true;
        }

        await _db.SaveChangesAsync(cancellationToken);
        await LogAttemptAsync(userName, true, "password", null, cancellationToken);

        var permissions = await _db.RolePermissions
            .Where(p => p.RoleId == user.RoleId)
            .ToListAsync(cancellationToken);

        var session = new SessionUser
        {
            UserId = user.Id,
            UserName = user.UserName,
            FullName = user.FullName,
            RoleName = user.Role?.NameAr ?? user.Role?.Name ?? string.Empty,
            CanViewCost = user.Role?.CanViewCost ?? false,
            MustChangePassword = user.MustChangePassword,
            Permissions = permissions.ToDictionary(
                p => p.ModuleKey,
                p => new ModulePermission(p.CanView, p.CanCreate, p.CanEdit, p.CanDelete))
        };

        return Result.Success(session);
    }

    private async Task<PasswordPolicy> PolicyAsync(CancellationToken cancellationToken) =>
        _settings is null
            ? new PasswordPolicy(8, false, 0, 3, (int)LockoutDuration.TotalMinutes)
            : await UserAdminService.ReadPolicyAsync(_settings, cancellationToken);

    private async Task LogAttemptAsync(string userName, bool success, string method, string? reason,
        CancellationToken cancellationToken)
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

    public async Task<Result> ChangePasswordAsync(int userId, string currentPassword, string newPassword,
        CancellationToken cancellationToken = default)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null) return Result.Failure(new Error("auth.missing", "المستخدم غير موجود"));
        if (!_hasher.Verify(currentPassword, user.PasswordHash))
            return Result.Failure(new Error("auth.invalid", "كلمة المرور الحالية غير صحيحة"));

        var policy = await PolicyAsync(cancellationToken);
        var strength = ValidatePassword(newPassword);
        if (strength.IsFailure) return strength;

        var policyCheck = UserAdminService.Validate(newPassword, policy);
        if (policyCheck.IsFailure) return policyCheck;

        if (policy.HistoryCount > 0)
        {
            var recent = await _db.PasswordHistories.AsNoTracking()
                .Where(h => h.UserId == userId)
                .OrderByDescending(h => h.ChangedAt)
                .Take(policy.HistoryCount)
                .Select(h => h.PasswordHash)
                .ToListAsync(cancellationToken);

            if (recent.Any(hash => _hasher.Verify(newPassword, hash)))
                return Result.Failure(new Error("password.reused",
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
        return Result.Success();
    }

    public static Result ValidatePassword(string password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < 8)
            return Result.Failure(new Error("password.short", "كلمة المرور يجب أن تكون 8 أحرف على الأقل"));
        if (!password.Any(char.IsLetter) || !password.Any(char.IsDigit))
            return Result.Failure(new Error("password.weak", "كلمة المرور يجب أن تحتوي حروفًا وأرقامًا"));
        return Result.Success();
    }
}
