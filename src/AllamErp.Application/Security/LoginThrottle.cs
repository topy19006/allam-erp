using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Security;

/// <summary>قرار الحد من محاولات الدخول: ممنوع، أو مسموح بتأخير، أو مسموح على طول.</summary>
public sealed record ThrottleDecision(bool Blocked, TimeSpan Delay, string? Message, int RecentFailures)
{
    public static readonly ThrottleDecision Allow = new(false, TimeSpan.Zero, null, 0);
}

/// <summary>
/// حماية من التخمين (بند ١٧ + ٥):
/// تأخير متزايد بعد كل فشل، قفل الجهاز بعد ٢٠ محاولة فاشلة، وسقف لمحاولات الجهاز في الساعة.
/// كل الأرقام بتتقرأ من سجل المحاولات نفسه، فمفيش حالة في الذاكرة تضيع مع إعادة التشغيل.
/// </summary>
public sealed class LoginThrottle
{
    public const int MachineLockThreshold = 20;
    public const int MachineHourlyCap = 40;
    public static readonly TimeSpan MachineLockDuration = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan Window = TimeSpan.FromHours(1);

    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    public LoginThrottle(IAppDbContext db, IClock clock, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _db = db;
        _clock = clock;
        _delay = delay ?? ((duration, token) => Task.Delay(duration, token));
    }

    /// <summary>التأخير بعد الفشل رقم n: ٢، ٤، ٨، ١٦، ثم ٣٠ ثانية كحد أقصى.</summary>
    public static TimeSpan DelayFor(int failedAttempts)
    {
        if (failedAttempts <= 0) return TimeSpan.Zero;
        var seconds = Math.Min(30d, Math.Pow(2, Math.Min(failedAttempts, 5)));
        return TimeSpan.FromSeconds(seconds);
    }

    public async Task<ThrottleDecision> EvaluateAsync(string userName, string machineName,
        CancellationToken cancellationToken = default)
    {
        var now = _clock.UtcNow;
        var since = now - Window;

        var machineAttempts = await _db.LoginAttempts.AsNoTracking()
            .CountAsync(a => a.MachineName == machineName && a.At >= since, cancellationToken);
        if (machineAttempts >= MachineHourlyCap)
        {
            return new ThrottleDecision(true, TimeSpan.Zero,
                "محاولات دخول كتير من الجهاز ده في وقت قصير. استنى شوية وجرّب تاني", machineAttempts);
        }

        var machineFailures = await _db.LoginAttempts.AsNoTracking()
            .Where(a => a.MachineName == machineName && !a.Success && a.At >= since)
            .OrderByDescending(a => a.At)
            .Select(a => a.At)
            .ToListAsync(cancellationToken);

        if (machineFailures.Count >= MachineLockThreshold)
        {
            var lockedUntil = machineFailures[0] + MachineLockDuration;
            if (lockedUntil > now)
            {
                return new ThrottleDecision(true, TimeSpan.Zero,
                    $"الجهاز ده مقفول مؤقتًا لحد {lockedUntil.ToLocalTime():HH:mm} بسبب محاولات فاشلة متكررة",
                    machineFailures.Count);
            }
        }

        var lastSuccess = await _db.LoginAttempts.AsNoTracking()
            .Where(a => a.UserName == userName && a.Success)
            .OrderByDescending(a => a.At)
            .Select(a => (DateTime?)a.At)
            .FirstOrDefaultAsync(cancellationToken);

        var consecutive = await _db.LoginAttempts.AsNoTracking()
            .CountAsync(a => a.UserName == userName && !a.Success && (lastSuccess == null || a.At > lastSuccess),
                cancellationToken);

        return new ThrottleDecision(false, DelayFor(consecutive), null, consecutive);
    }

    /// <summary>التأخير المتزايد: بيتنفذ قبل ما كلمة السر تتفحص، فالرد بيبطأ مع كل محاولة فاشلة.</summary>
    public Task WaitAsync(ThrottleDecision decision, CancellationToken cancellationToken = default) =>
        decision.Delay > TimeSpan.Zero ? _delay(decision.Delay, cancellationToken) : Task.CompletedTask;
}
