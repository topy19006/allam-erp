using System.Security.Cryptography;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Security;

public sealed record ActiveSessionRow(int Id, int UserId, string UserName, string MachineName, DateTime StartedAt,
    DateTime LastSeenAt);

public sealed record LoginSessionResult(string Token, bool HasOtherSession, string? OtherMachine);

/// <summary>
/// الجلسات المفتوحة (بند ٢٠): تسجيل الدخول بيربط الحساب بجهاز، والخروج بيقفل الجلسة.
/// الخيار «جلسة واحدة لكل مستخدم» بيمنع نفس الحساب على جهازين، أو بيعرض تحذير مع إمكانية قفل التانية.
/// نفس الجلسات بتُستخدم في منع الاستعادة والبرنامج مفتوح على أجهزة تانية (بند ٢١).
/// </summary>
public sealed class UserSessionService
{
    public const string SingleSessionKey = "Security.SingleSessionOnly";
    public static readonly TimeSpan HeartbeatTimeout = TimeSpan.FromMinutes(10);

    private readonly IAppDbContext _db;
    private readonly SettingsService _settings;
    private readonly IClock _clock;
    private readonly ICurrentUser _currentUser;

    public UserSessionService(IAppDbContext db, SettingsService settings, IClock clock, ICurrentUser currentUser)
    {
        _db = db;
        _settings = settings;
        _clock = clock;
        _currentUser = currentUser;
    }

    public async Task<Result<LoginSessionResult>> StartAsync(int userId, string userName,
        CancellationToken cancellationToken = default)
    {
        var now = _clock.UtcNow;
        await CloseStaleAsync(now, cancellationToken);

        var others = await _db.UserSessions
            .Where(s => s.UserId == userId && s.EndedAt == null)
            .ToListAsync(cancellationToken);

        var singleOnly = await _settings.GetBoolAsync(SingleSessionKey, false, cancellationToken);
        var otherMachine = others
            .Where(s => !string.Equals(s.MachineName, Environment.MachineName, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(s => s.LastSeenAt)
            .FirstOrDefault();

        if (singleOnly && otherMachine is not null)
        {
            return Result.Failure<LoginSessionResult>(new Error("session.other",
                $"الحساب ده مفتوح على جهاز تاني ({otherMachine.MachineName}) من {otherMachine.StartedAt.ToLocalTime():HH:mm}. " +
                "اقفل الجلسة التانية الأول أو خلي مدير النظام يسمح بأكتر من جلسة"));
        }

        // جلسة قديمة على نفس الجهاز بتتقفل بدل ما تتراكم.
        foreach (var same in others.Where(s =>
                     string.Equals(s.MachineName, Environment.MachineName, StringComparison.OrdinalIgnoreCase)))
        {
            same.EndedAt = now;
            same.EndedReason = "دخول جديد على نفس الجهاز";
        }

        var session = new UserSession
        {
            UserId = userId,
            UserName = userName,
            MachineName = Environment.MachineName,
            Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)),
            StartedAt = now,
            LastSeenAt = now
        };

        _db.UserSessions.Add(session);
        await _db.SaveChangesAsync(cancellationToken);

        return Result.Success(new LoginSessionResult(session.Token, otherMachine is not null,
            otherMachine?.MachineName));
    }

    public async Task EndAsync(string token, string reason = "خروج", CancellationToken cancellationToken = default)
    {
        var session = await _db.UserSessions.FirstOrDefaultAsync(s => s.Token == token, cancellationToken);
        if (session is null || session.EndedAt is not null) return;

        session.EndedAt = _clock.UtcNow;
        session.EndedReason = reason;
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task TouchAsync(string token, CancellationToken cancellationToken = default)
    {
        var session = await _db.UserSessions.FirstOrDefaultAsync(s => s.Token == token, cancellationToken);
        if (session is null || session.EndedAt is not null) return;

        session.LastSeenAt = _clock.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task<List<ActiveSessionRow>> ActiveAsync(CancellationToken cancellationToken = default)
    {
        var since = _clock.UtcNow - HeartbeatTimeout;
        return await _db.UserSessions.AsNoTracking()
            .Where(s => s.EndedAt == null && s.LastSeenAt >= since)
            .OrderByDescending(s => s.LastSeenAt)
            .Select(s => new ActiveSessionRow(s.Id, s.UserId, s.UserName, s.MachineName, s.StartedAt, s.LastSeenAt))
            .ToListAsync(cancellationToken);
    }

    /// <summary>«أنهي الجلسة التانية»: بيقفل كل جلسات المستخدم ما عدا اللي على الجهاز ده.</summary>
    /// <summary>
    /// المدير بيقفل جلسة مستخدم من شاشة «الجلسات المفتوحة»: محتاج صلاحية تعديل الإعدادات،
    /// والقفل بيتكتب في سجل التدقيق باسم اللي عمله.
    /// </summary>
    public async Task<Result> AdminEndAsync(int sessionId, string? reason = null,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Settings, PermissionAction.Edit))
            return Result.Failure(new Error("session.permission",
                "قفل جلسة مستخدم تاني محتاج صلاحية تعديل على الإعدادات"));

        var session = await _db.UserSessions.FirstOrDefaultAsync(s => s.Id == sessionId, cancellationToken);
        if (session is null) return Result.Failure(new Error("session.missing", "الجلسة دي مش موجودة"));
        if (session.EndedAt is not null) return Result.Success();

        session.EndedAt = _clock.UtcNow;
        session.EndedReason = string.IsNullOrWhiteSpace(reason) ? "قفل من مدير النظام" : reason.Trim();
        await _db.SaveChangesAsync(cancellationToken);

        await new AuditWriter(_db, _currentUser, _clock).WriteAsync("session.admin.end",
            nameof(UserSession), session.Id.ToString(),
            newValueJson: $"user={session.UserName};machine={session.MachineName};reason={session.EndedReason}",
            cancellationToken: cancellationToken);

        return Result.Success();
    }

    public async Task<Result> EndOthersAsync(int userId, CancellationToken cancellationToken = default)
    {
        var now = _clock.UtcNow;
        var others = await _db.UserSessions
            .Where(s => s.UserId == userId && s.EndedAt == null
                        && s.MachineName != Environment.MachineName)
            .ToListAsync(cancellationToken);

        foreach (var session in others)
        {
            session.EndedAt = now;
            session.EndedReason = "قفل الجلسة التانية من المستخدم";
        }

        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<int> CloseStaleAsync(DateTime now, CancellationToken cancellationToken = default)
    {
        var since = now - HeartbeatTimeout;
        var stale = await _db.UserSessions
            .Where(s => s.EndedAt == null && s.LastSeenAt < since)
            .ToListAsync(cancellationToken);

        foreach (var session in stale)
        {
            session.EndedAt = now;
            session.EndedReason = "جلسة مهجورة";
        }

        if (stale.Count > 0) await _db.SaveChangesAsync(cancellationToken);
        return stale.Count;
    }

    /// <summary>بند ٢١: قبل الاستعادة لازم نتأكد إن مفيش حد تاني شغال على البيانات.</summary>
    public async Task<List<ActiveSessionRow>> OtherActiveSessionsAsync(CancellationToken cancellationToken = default) =>
        (await ActiveAsync(cancellationToken))
        .Where(s => s.UserId != _currentUser.UserId
                    || !string.Equals(s.MachineName, Environment.MachineName, StringComparison.OrdinalIgnoreCase))
        .ToList();
}
