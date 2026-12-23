using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Security;

/// <summary>
/// حالة قفل الشاشة (بند ٨): بتفضل في مكان واحد بيتقرأ من الشل وكل الشاشات.
/// القفل مش تسجيل خروج — الشغل اللي على الشاشة بيفضل مكانه.
/// </summary>
public sealed class ScreenLockState
{
    public const int WarningSeconds = 30;

    public bool IsLocked { get; private set; }
    public DateTime? LockedAt { get; private set; }
    public DateTime? WarningStartedAt { get; private set; }

    /// <summary>بيبدأ العد التنازلي ٣٠ ثانية قبل القفل، عشان المستخدم يلحق يكمّل اللي في إيده.</summary>
    public void StartWarning(DateTime now) => WarningStartedAt = now;

    public void CancelWarning() => WarningStartedAt = null;

    public void Lock(DateTime now)
    {
        IsLocked = true;
        LockedAt = now;
        WarningStartedAt = null;
    }

    public void Unlock()
    {
        IsLocked = false;
        LockedAt = null;
        WarningStartedAt = null;
    }

    public bool ShouldLock(DateTime now) =>
        WarningStartedAt is { } started && (now - started).TotalSeconds >= WarningSeconds;
}

/// <summary>
/// قفل الجلسة وفكّها: القفل بيسيب الشغل زي ما هو، والفك محتاج كلمة سر المستخدم نفسه.
/// </summary>
public sealed class SessionLockService
{
    private readonly IAppDbContext _db;
    private readonly IPasswordHasher _hasher;
    private readonly ICurrentUser _currentUser;
    private readonly ScreenLockState _state;
    private readonly IClock _clock;

    public SessionLockService(IAppDbContext db, IPasswordHasher hasher, ICurrentUser currentUser,
        ScreenLockState state, IClock clock)
    {
        _db = db;
        _hasher = hasher;
        _currentUser = currentUser;
        _state = state;
        _clock = clock;
    }

    public bool IsLocked => _state.IsLocked;
    public int WarningSeconds => ScreenLockState.WarningSeconds;
    public DateTime? LockedAt => _state.LockedAt;

    /// <summary>تحذير ٣٠ ثانية: الواجهة بتعرض العد التنازلي، ولو مفيش إدخال بيتقفل.</summary>
    public void StartWarning() => _state.StartWarning(_clock.UtcNow);

    public void CancelWarning() => _state.CancelWarning();

    public void LockNow() => _state.Lock(_clock.UtcNow);

    public async Task<Result> UnlockAsync(string password, CancellationToken cancellationToken = default)
    {
        if (!_state.IsLocked) return Result.Success();

        var userId = _currentUser.UserId;
        if (userId is null)
            return Result.Failure(new Error("lock.session", "مفيش جلسة مفتوحة. سجّل الدخول من جديد"));

        if (string.IsNullOrWhiteSpace(password))
            return Result.Failure(new Error("lock.empty", "أدخل كلمة المرور لفك القفل"));

        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
            return Result.Failure(new Error("lock.user", "المستخدم مش موجود"));

        if (!_hasher.Verify(password, user.PasswordHash))
            return Result.Failure(new Error("lock.invalid", "كلمة المرور غير صحيحة"));

        _state.Unlock();
        return Result.Success();
    }

    /// <summary>الشل بينده دي مع أي إدخال من المستخدم: بتلغي التحذير وبتحدّث وقت آخر نشاط.</summary>
    public void Touch()
    {
        if (_state.IsLocked) return;
        _state.CancelWarning();
    }
}
