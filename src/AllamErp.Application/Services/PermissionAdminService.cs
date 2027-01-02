using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record RoleRow(int Id, string Name, string NameAr, bool CanViewCost, int UserCount);

public sealed record PermissionCell(string ModuleKey, string ModuleTitle, bool CanView, bool CanCreate, bool CanEdit,
    bool CanDelete, bool CanExport = false);

public sealed record AuditRow(long Id, DateTime At, string UserName, string Action, string EntityName, string? EntityId,
    string? OldValue, string? NewValue, string? Reason);

/// <summary>
/// الأدوار والصلاحيات: مصفوفة كل قسم مقابل عرض/إضافة/تعديل/حذف لكل دور،
/// ومفتاح «يشوف التكلفة» لكل دور.
/// </summary>
public sealed class PermissionAdminService
{
    private readonly IAppDbContext _db;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser? _currentUser;

    public PermissionAdminService(IAppDbContext db, IAuditWriter audit, ICurrentUser? currentUser = null)
    {
        _db = db;
        _audit = audit;
        _currentUser = currentUser;
    }

    /// <summary>تعديل مصفوفة الصلاحيات محتاج صلاحية على الإعدادات.</summary>
    private Result Guard(PermissionAction action) =>
        _currentUser is { HasSignedOut: true }
            ? Result.Failure(new Error("session.ended", "الجلسة اتقفلت — سجّل الدخول من جديد"))
            : _currentUser is null || _currentUser.UserId is null
        || _currentUser.HasPermission(Modules.Settings, action)
            ? Result.Success()
            : Result.Failure(PermissionGuard.Denied(Modules.Settings, action));

    public static string ModuleTitle(string moduleKey) => moduleKey switch
    {
        Modules.Dashboard => "الرئيسية",
        Modules.Parties => "العملاء والموردون",
        Modules.Items => "الأصناف",
        Modules.Stock => "المخزون",
        Modules.Purchases => "المشتريات",
        Modules.Production => "الإنتاج",
        Modules.ProductionLog => "سجل الإنتاج",
        Modules.Printing => "السلك سكرين",
        Modules.Sales => "المبيعات",
        Modules.Employees => "الموظفون",
        Modules.Payroll => "الرواتب",
        Modules.Accounting => "الحسابات",
        Modules.Reports => "التقارير",
        Modules.Settings => "الإعدادات",
        _ => moduleKey
    };

    public async Task<List<RoleRow>> RolesAsync(CancellationToken cancellationToken = default)
    {
        var roles = await _db.Roles.AsNoTracking().OrderBy(r => r.Id).ToListAsync(cancellationToken);
        var counts = await _db.Users.AsNoTracking().GroupBy(u => u.RoleId)
            .Select(g => new { RoleId = g.Key, Count = g.Count() }).ToListAsync(cancellationToken);

        return roles.Select(r => new RoleRow(r.Id, r.Name, r.NameAr,
            r.CanViewCost, counts.FirstOrDefault(c => c.RoleId == r.Id)?.Count ?? 0)).ToList();
    }

    public async Task<List<PermissionCell>> MatrixAsync(int roleId, CancellationToken cancellationToken = default)
    {
        var permissions = await _db.RolePermissions.AsNoTracking()
            .Where(p => p.RoleId == roleId).ToListAsync(cancellationToken);

        return Modules.All.Select(module =>
        {
            var permission = permissions.FirstOrDefault(p => p.ModuleKey == module);
            return new PermissionCell(module, ModuleTitle(module),
                permission?.CanView ?? false, permission?.CanCreate ?? false,
                permission?.CanEdit ?? false, permission?.CanDelete ?? false,
                permission?.CanExport ?? false);
        }).ToList();
    }

    public async Task<Result> SaveMatrixAsync(int roleId, IReadOnlyList<PermissionCell> cells,
        CancellationToken cancellationToken = default)
    {
        var guard = Guard(PermissionAction.Edit);
        if (guard.IsFailure) return guard;

        if (!await _db.Roles.AnyAsync(r => r.Id == roleId, cancellationToken))
            return Result.Failure(new Error("permission.role", "الدور غير موجود"));

        // مايفضلش النظام بلا مدير: شيل «تعديل الإعدادات» من آخر دور مدير ممنوع.
        var settingsCell = cells.FirstOrDefault(c => c.ModuleKey == Modules.Settings);
        if (settingsCell is not null && !(settingsCell.CanView && settingsCell.CanEdit)
            && await IsLastAdminRoleAsync(roleId, cancellationToken))
            return Result.Failure(new Error("permission.lastAdmin",
                "الدور ده هو آخر دور فيه صلاحية تعديل الإعدادات. عيّن دور مدير تاني الأول."));

        var existing = await _db.RolePermissions.Where(p => p.RoleId == roleId).ToListAsync(cancellationToken);

        // «قبل» بيتصوّر قبل أي تعديل — سجل الصلاحيات لازم يقول الصلاحيات كانت إيه وبقت إيه.
        var before = string.Join(",", existing
            .OrderBy(p => p.ModuleKey, StringComparer.Ordinal)
            .Select(p => $"{p.ModuleKey}:{p.CanView}/{p.CanCreate}/{p.CanEdit}/{p.CanDelete}/{p.CanExport}"));

        foreach (var cell in cells)
        {
            var permission = existing.FirstOrDefault(p => p.ModuleKey == cell.ModuleKey);
            if (permission is null)
            {
                permission = new RolePermission { RoleId = roleId, ModuleKey = cell.ModuleKey };
                _db.RolePermissions.Add(permission);
            }

            // من غير عرض مفيش إضافة ولا تعديل ولا حذف ولا تصدير.
            permission.CanView = cell.CanView;
            permission.CanCreate = cell.CanView && cell.CanCreate;
            permission.CanEdit = cell.CanView && cell.CanEdit;
            permission.CanDelete = cell.CanView && cell.CanDelete;
            permission.CanExport = cell.CanView && cell.CanExport;
        }

        await _db.SaveChangesAsync(cancellationToken);

        // الكاش بيتلغي فورًا: المستخدمين الشغالين بياخدوا الصلاحيات الجديدة من أول حفظ.
        PermissionEnforcer.Invalidate();

        await _audit.WriteAsync("permission.save", nameof(RolePermission), roleId.ToString(),
            oldValueJson: before,
            newValueJson: string.Join(",", cells.Select(c =>
                $"{c.ModuleKey}:{c.CanView}/{c.CanCreate}/{c.CanEdit}/{c.CanDelete}/{c.CanExport}")),
            cancellationToken: cancellationToken);
        return Result.Success();
    }

    /// <summary>مفتاح «يشوف التكلفة»: بيخفي أعمدة التكلفة والربح عن الكاشير والفني.</summary>
    public async Task<Result> SetCanViewCostAsync(int roleId, bool canViewCost,
        CancellationToken cancellationToken = default)
    {
        var guard = Guard(PermissionAction.Edit);
        if (guard.IsFailure) return guard;
        var role = await _db.Roles.FirstOrDefaultAsync(r => r.Id == roleId, cancellationToken);
        if (role is null) return Result.Failure(new Error("permission.role", "الدور غير موجود"));

        var before = role.CanViewCost;
        role.CanViewCost = canViewCost;
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("permission.cost", nameof(Role), roleId.ToString(),
            oldValueJson: before.ToString(), newValueJson: canViewCost.ToString(), cancellationToken: cancellationToken);
        return Result.Success();
    }

    public async Task<Result<Role>> CreateRoleAsync(string name, string nameAr, bool canViewCost,
        CancellationToken cancellationToken = default)
    {
        var guard = Guard(PermissionAction.Create);
        if (guard.IsFailure) return Result.Failure<Role>(guard.Error);
        if (string.IsNullOrWhiteSpace(name))
            return Result.Failure<Role>(new Error("role.name", "اسم الدور مطلوب"));
        if (await _db.Roles.AnyAsync(r => r.Name == name, cancellationToken))
            return Result.Failure<Role>(new Error("role.duplicate", "اسم الدور مستخدم بالفعل"));

        var role = new Role { Name = name.Trim(), NameAr = nameAr?.Trim() ?? name.Trim(), CanViewCost = canViewCost };
        _db.Roles.Add(role);
        await _db.SaveChangesAsync(cancellationToken);

        foreach (var module in Modules.All)
        {
            _db.RolePermissions.Add(new RolePermission { RoleId = role.Id, ModuleKey = module, CanView = true });
        }

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("role.create", nameof(Role), role.Id.ToString(), newValueJson: role.Name,
            cancellationToken: cancellationToken);
        return Result.Success(role);
    }

    /// <summary>الدور ده هو الوحيد اللي فيه «تعديل الإعدادات» وفيه مستخدم نشط؟</summary>
    private async Task<bool> IsLastAdminRoleAsync(int roleId, CancellationToken cancellationToken)
    {
        var adminRoleIds = await _db.RolePermissions
            .Where(p => p.ModuleKey == Modules.Settings && p.CanEdit && p.RoleId != roleId)
            .Select(p => p.RoleId)
            .Distinct()
            .ToListAsync(cancellationToken);

        if (adminRoleIds.Count == 0) return true;

        return !await _db.Users.AnyAsync(u => u.IsActive && adminRoleIds.Contains(u.RoleId), cancellationToken);
    }

}

/// <summary>سجل التدقيق بشاشة: فلترة بالمستخدم والعملية والتاريخ مع القديم والجديد.</summary>
public sealed class AuditQueryService
{
    private readonly IAppDbContext _db;

    public AuditQueryService(IAppDbContext db) => _db = db;

    public async Task<List<AuditRow>> QueryAsync(string? userName, string? action, DateOnly? fromDate,
        DateOnly? toDate, int take = 300, string? search = null, CancellationToken cancellationToken = default)
    {
        var query = _db.AuditLogs.AsNoTracking().AsQueryable();

        if (fromDate is { } from)
        {
            var start = LocalDayRange.StartUtc(from);
            query = query.Where(a => a.At >= start);
        }

        if (toDate is { } to)
        {
            var end = LocalDayRange.EndUtcInclusive(to);
            query = query.Where(a => a.At <= end);
        }

        if (!string.IsNullOrWhiteSpace(action)) query = query.Where(a => a.Action.Contains(action));

        // بحث حر في نص السجل: العملية أو اسم الطرف أو رقمه أو السبب أو القيم القديمة والجديدة.
        // بيتنفّذ في القاعدة قبل سقف الـtake، فمستند قديم بيتلاقى بالبحث حتى لو برّه آخر ٣٠٠ سطر.
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(a => a.Action.Contains(term)
                || a.EntityName.Contains(term)
                || (a.EntityId != null && a.EntityId.Contains(term))
                || (a.Reason != null && a.Reason.Contains(term))
                || (a.OldValueJson != null && a.OldValueJson.Contains(term))
                || (a.NewValueJson != null && a.NewValueJson.Contains(term)));
        }

        var logs = await query.OrderByDescending(a => a.At).Take(take).ToListAsync(cancellationToken);
        var userIds = logs.Where(l => l.UserId != null).Select(l => l.UserId!.Value).Distinct().ToList();
        var users = await _db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.UserName }).ToListAsync(cancellationToken);

        var rows = logs.Select(log => new AuditRow(log.Id, log.At,
            users.FirstOrDefault(u => u.Id == log.UserId)?.UserName ?? "النظام", log.Action, log.EntityName,
            log.EntityId, log.OldValueJson, log.NewValueJson, log.Reason)).ToList();

        if (!string.IsNullOrWhiteSpace(userName))
        {
            rows = rows.Where(r => r.UserName.Contains(userName, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        return rows;
    }

    public async Task<List<string>> ActionsAsync(CancellationToken cancellationToken = default)
    {
        return await _db.AuditLogs.AsNoTracking().Select(a => a.Action).Distinct().OrderBy(a => a)
            .Take(100).ToListAsync(cancellationToken);
    }
}
