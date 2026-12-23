using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Security;

public sealed record MachineFailureRow(string MachineName, int Failures, int Attempts, DateTime LastFailureAt,
    string? LastUserName);

public sealed record RoleRiskRow(int RoleId, string RoleName, string? Description, int UserCount,
    IReadOnlyList<string> ModulesWithDelete, IReadOnlyList<string> ModulesWithExport, bool HasEverything,
    bool CanViewCost);

public sealed record InactiveUserRow(int UserId, string UserName, string FullName, string RoleName,
    DateTime? LastLoginAt, int DaysSinceLogin);

public sealed record PermissionReviewReport(DateTime GeneratedAt, int TotalUsers,
    IReadOnlyList<RoleRiskRow> Roles, IReadOnlyList<InactiveUserRow> InactiveUsers)
{
    public int UsersWithDelete => Roles.Where(r => r.ModulesWithDelete.Count > 0).Sum(r => r.UserCount);
    public int InactiveThresholdDays => 90;
}

public sealed record NotificationRow(long Id, string Title, string Body, string Kind, DateTime At, bool IsRead);

/// <summary>
/// سجل النشاط (بند ١٣) + تنبيهات الأجهزة المشبوهة (بند ٥) + تقرير مراجعة الصلاحيات (بند ١٨)
/// + إشعارات المستخدمين الداخلية (بند ١٩ و٢١).
/// السجل هنا مش بس تغييرات بيانات: فتح شاشة، تصدير، طباعة، دخول وخروج.
/// </summary>
public sealed class SecurityAuditService
{
    public const string ScreenOpen = "screen.open";
    public const string ExportAction = "export";
    public const string PrintAction = "print";
    public const string SignIn = "auth.login";
    public const string SignOut = "auth.logout";
    public const string DeniedAction = "permission.denied";

    private readonly IAppDbContext _db;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public SecurityAuditService(IAppDbContext db, ICurrentUser currentUser, IClock clock)
    {
        _db = db;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task LogAsync(string action, string entityName, string? entityId, string? reason = null,
        string? oldValueJson = null, string? newValueJson = null, CancellationToken cancellationToken = default)
    {
        _db.AuditLogs.Add(new AuditLog
        {
            UserId = _currentUser.UserId,
            Action = action,
            EntityName = entityName,
            EntityId = entityId,
            Reason = reason,
            OldValueJson = oldValueJson,
            NewValueJson = newValueJson,
            At = _clock.UtcNow,
            MachineName = Environment.MachineName
        });

        await _db.SaveChangesAsync(cancellationToken);
    }

    public Task LogScreenAsync(string screenKey, string? title = null, CancellationToken cancellationToken = default) =>
        LogAsync(ScreenOpen, "Screen", screenKey, title, cancellationToken: cancellationToken);

    public Task LogExportAsync(string moduleKey, string target, CancellationToken cancellationToken = default) =>
        LogAsync(ExportAction, moduleKey, target, cancellationToken: cancellationToken);

    public Task LogPrintAsync(string document, string? reference = null,
        CancellationToken cancellationToken = default) =>
        LogAsync(PrintAction, "Print", reference, document, cancellationToken: cancellationToken);

    public Task LogSignInAsync(string userName, CancellationToken cancellationToken = default) =>
        LogAsync(SignIn, "User", userName, cancellationToken: cancellationToken);

    public Task LogSignOutAsync(string userName, string? reason = null,
        CancellationToken cancellationToken = default) =>
        LogAsync(SignOut, "User", userName, reason, cancellationToken: cancellationToken);

    /// <summary>بند ٥: الأجهزة اللي بتفشل كتير في الدخول — بتظهر للمدير في شاشة المستخدمين.</summary>
    public async Task<List<MachineFailureRow>> SuspiciousMachinesAsync(int threshold = 5, int hours = 1,
        CancellationToken cancellationToken = default)
    {
        var since = _clock.UtcNow.AddHours(-Math.Max(1, hours));

        var rows = await _db.LoginAttempts.AsNoTracking()
            .Where(a => a.At >= since && a.MachineName != null)
            .GroupBy(a => a.MachineName!)
            .Select(g => new
            {
                MachineName = g.Key,
                Failures = g.Count(a => !a.Success),
                Attempts = g.Count(),
                LastFailureAt = g.Where(a => !a.Success).Max(a => a.At),
                LastUserName = g.OrderByDescending(a => a.At).Select(a => a.UserName).FirstOrDefault()
            })
            .ToListAsync(cancellationToken);

        return rows
            .Where(r => r.Failures >= threshold)
            .OrderByDescending(r => r.Failures)
            .Select(r => new MachineFailureRow(r.MachineName, r.Failures, r.Attempts, r.LastFailureAt,
                r.LastUserName))
            .ToList();
    }

    /// <summary>بند ١٨: مين عنده صلاحية حذف، مين عنده كل الصلاحيات، ومين مش دخل من ٩٠ يوم.</summary>
    public async Task<PermissionReviewReport> PermissionReviewAsync(int inactiveDays = 90,
        CancellationToken cancellationToken = default)
    {
        var now = _clock.UtcNow;
        var roles = await _db.Roles.AsNoTracking().OrderBy(r => r.Id).ToListAsync(cancellationToken);
        var permissions = await _db.RolePermissions.AsNoTracking().ToListAsync(cancellationToken);
        var users = await _db.Users.AsNoTracking().ToListAsync(cancellationToken);

        var roleRows = roles.Select(role =>
        {
            var cells = permissions.Where(p => p.RoleId == role.Id).ToList();
            var deletes = cells.Where(c => c.CanDelete).Select(c => PermissionGuard.ModuleTitle(c.ModuleKey)).ToList();
            var exports = cells.Where(c => c.CanExport).Select(c => PermissionGuard.ModuleTitle(c.ModuleKey)).ToList();
            var hasEverything = Modules.All.All(module =>
            {
                var cell = cells.FirstOrDefault(c => c.ModuleKey == module);
                return cell is { CanView: true, CanCreate: true, CanEdit: true, CanDelete: true };
            });

            return new RoleRiskRow(role.Id, string.IsNullOrWhiteSpace(role.NameAr) ? role.Name : role.NameAr,
                role.Description, users.Count(u => u.RoleId == role.Id), deletes, exports, hasEverything,
                role.CanViewCost);
        }).ToList();

        var roleNames = roles.ToDictionary(r => r.Id, r =>
            string.IsNullOrWhiteSpace(r.NameAr) ? r.Name : r.NameAr);

        var inactive = users
            .Where(u => u.IsActive)
            .Select(u => new InactiveUserRow(u.Id, u.UserName, u.FullName,
                roleNames.TryGetValue(u.RoleId, out var name) ? name : "—", u.LastLoginAt,
                u.LastLoginAt is null ? 9999 : (int)(now - u.LastLoginAt.Value).TotalDays))
            .Where(u => u.DaysSinceLogin >= inactiveDays)
            .OrderByDescending(u => u.DaysSinceLogin)
            .ToList();

        return new PermissionReviewReport(now, users.Count, roleRows, inactive);
    }

    /// <summary>إشعار داخلي لمستخدم: بيتعرض له أول ما يدخل بدل ما حد ينسى يبلغه.</summary>
    public async Task NotifyAsync(int? userId, string title, string body, string kind = "info",
        CancellationToken cancellationToken = default)
    {
        _db.UserNotifications.Add(new UserNotification
        {
            UserId = userId,
            Title = title,
            Body = body,
            Kind = kind,
            At = _clock.UtcNow,
            CreatedByUserId = _currentUser.UserId
        });

        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task NotifyEveryoneAsync(string title, string body, string kind = "warning",
        CancellationToken cancellationToken = default)
    {
        var ids = await _db.Users.AsNoTracking().Where(u => u.IsActive).Select(u => u.Id)
            .ToListAsync(cancellationToken);
        foreach (var id in ids) await NotifyAsync(id, title, body, kind, cancellationToken);
    }

    public async Task<List<NotificationRow>> PendingNotificationsAsync(int take = 20,
        CancellationToken cancellationToken = default)
    {
        if (_currentUser.UserId is not { } userId) return new List<NotificationRow>();

        return await _db.UserNotifications.AsNoTracking()
            .Where(n => n.UserId == userId && n.ReadAt == null)
            .OrderByDescending(n => n.At)
            .Take(take)
            .Select(n => new NotificationRow(n.Id, n.Title, n.Body, n.Kind, n.At, n.ReadAt != null))
            .ToListAsync(cancellationToken);
    }

    public async Task MarkReadAsync(long id, CancellationToken cancellationToken = default)
    {
        var row = await _db.UserNotifications.FirstOrDefaultAsync(n => n.Id == id, cancellationToken);
        if (row is null) return;
        row.ReadAt = _clock.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);
    }
}
