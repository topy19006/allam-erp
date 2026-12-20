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

    public AuthService(IAppDbContext db, IPasswordHasher hasher, IClock clock)
    {
        _db = db;
        _hasher = hasher;
        _clock = clock;
    }

    public async Task<Result<SessionUser>> LoginAsync(string userName, string password, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrWhiteSpace(password))
            return Result.Failure<SessionUser>(new Error("auth.empty", "أدخل اسم المستخدم وكلمة المرور"));

        var user = await _db.Users.Include(u => u.Role)
            .FirstOrDefaultAsync(u => u.UserName == userName, cancellationToken);

        if (user is null || !user.IsActive)
            return Result.Failure<SessionUser>(new Error("auth.invalid", "اسم المستخدم أو كلمة المرور غير صحيحة"));

        var now = _clock.UtcNow;
        if (user.LockedUntil.HasValue && user.LockedUntil.Value > now)
            return Result.Failure<SessionUser>(new Error("auth.locked",
                $"الحساب مقفل مؤقتًا حتى {user.LockedUntil.Value.ToLocalTime():HH:mm}"));

        if (!_hasher.Verify(password, user.PasswordHash))
        {
            user.FailedAttempts++;
            if (user.FailedAttempts >= MaxFailedAttempts)
            {
                user.LockedUntil = now.Add(LockoutDuration);
                user.FailedAttempts = 0;
            }

            await _db.SaveChangesAsync(cancellationToken);
            return Result.Failure<SessionUser>(new Error("auth.invalid", "اسم المستخدم أو كلمة المرور غير صحيحة"));
        }

        user.FailedAttempts = 0;
        user.LockedUntil = null;
        user.LastLoginAt = now;
        await _db.SaveChangesAsync(cancellationToken);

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

    public async Task<Result> ChangePasswordAsync(int userId, string currentPassword, string newPassword,
        CancellationToken cancellationToken = default)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null) return Result.Failure(new Error("auth.missing", "المستخدم غير موجود"));
        if (!_hasher.Verify(currentPassword, user.PasswordHash))
            return Result.Failure(new Error("auth.invalid", "كلمة المرور الحالية غير صحيحة"));

        var strength = ValidatePassword(newPassword);
        if (strength.IsFailure) return strength;

        user.PasswordHash = _hasher.Hash(newPassword);
        user.MustChangePassword = false;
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
