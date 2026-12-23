using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Security;

public sealed record RoleCardRow(int Id, string Name, string NameAr, string? Description, bool CanViewCost,
    int UserCount, int ModulesWithView, int ModulesWithFull, IReadOnlyList<string> ModulesWithDelete,
    IReadOnlyList<string> ModulesWithExport);

/// <summary>
/// مراجعة الأدوار (بند ١١): وصف لكل دور، وزر «انسخ دور»، وتقرير مراجعة صلاحيات كل دور (بند ١٨).
/// الدور المنسوخ بياخد نفس المصفوفة بالظبط، وبعدها بيتعدّل لوحده.
/// </summary>
public sealed class RoleAdminService
{
    private readonly IAppDbContext _db;
    private readonly IAuditWriter _audit;
    private readonly SecurityAuditService _securityAudit;

    public RoleAdminService(IAppDbContext db, IAuditWriter audit, SecurityAuditService securityAudit)
    {
        _db = db;
        _audit = audit;
        _securityAudit = securityAudit;
    }

    public async Task<List<RoleCardRow>> RolesAsync(CancellationToken cancellationToken = default)
    {
        var roles = await _db.Roles.AsNoTracking().OrderBy(r => r.Id).ToListAsync(cancellationToken);
        var permissions = await _db.RolePermissions.AsNoTracking().ToListAsync(cancellationToken);
        var users = await _db.Users.AsNoTracking().Select(u => u.RoleId).ToListAsync(cancellationToken);

        return roles.Select(role =>
        {
            var cells = permissions.Where(p => p.RoleId == role.Id).ToList();
            return new RoleCardRow(role.Id, role.Name, role.NameAr, role.Description, role.CanViewCost,
                users.Count(id => id == role.Id),
                cells.Count(c => c.CanView),
                cells.Count(c => c is { CanView: true, CanCreate: true, CanEdit: true, CanDelete: true }),
                cells.Where(c => c.CanDelete).Select(c => PermissionGuard.ModuleTitle(c.ModuleKey)).ToList(),
                cells.Where(c => c.CanExport).Select(c => PermissionGuard.ModuleTitle(c.ModuleKey)).ToList());
        }).ToList();
    }

    public async Task<Result> SetDescriptionAsync(int roleId, string? description,
        CancellationToken cancellationToken = default)
    {
        var role = await _db.Roles.FirstOrDefaultAsync(r => r.Id == roleId, cancellationToken);
        if (role is null) return Result.Failure(new Error("role.missing", "الدور غير موجود"));

        var before = role.Description;
        role.Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("role.describe", nameof(Role), roleId.ToString(),
            oldValueJson: before, newValueJson: role.Description, cancellationToken: cancellationToken);
        return Result.Success();
    }

    public async Task<Result<Role>> CopyRoleAsync(int sourceRoleId, string name, string? nameAr,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name))
            return Result.Failure<Role>(new Error("role.name", "اسم الدور الجديد مطلوب"));

        var source = await _db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == sourceRoleId, cancellationToken);
        if (source is null) return Result.Failure<Role>(new Error("role.missing", "الدور الأصلي غير موجود"));

        if (await _db.Roles.AnyAsync(r => r.Name == name.Trim(), cancellationToken))
            return Result.Failure<Role>(new Error("role.duplicate", "اسم الدور مستخدم بالفعل"));

        var copy = new Role
        {
            Name = name.Trim(),
            NameAr = string.IsNullOrWhiteSpace(nameAr) ? name.Trim() : nameAr.Trim(),
            CanViewCost = source.CanViewCost,
            Description = string.IsNullOrWhiteSpace(source.Description)
                ? $"منسوخ من {source.NameAr}"
                : $"{source.Description} (منسوخ من {source.NameAr})"
        };

        _db.Roles.Add(copy);
        await _db.SaveChangesAsync(cancellationToken);

        var cells = await _db.RolePermissions.AsNoTracking()
            .Where(p => p.RoleId == sourceRoleId).ToListAsync(cancellationToken);

        foreach (var cell in cells)
        {
            _db.RolePermissions.Add(new RolePermission
            {
                RoleId = copy.Id,
                ModuleKey = cell.ModuleKey,
                CanView = cell.CanView,
                CanCreate = cell.CanCreate,
                CanEdit = cell.CanEdit,
                CanDelete = cell.CanDelete,
                CanExport = cell.CanExport
            });
        }

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("role.copy", nameof(Role), copy.Id.ToString(),
            newValueJson: $"from={sourceRoleId};{copy.Name}", cancellationToken: cancellationToken);
        return Result.Success(copy);
    }

    public Task<PermissionReviewReport> ReviewAsync(int inactiveDays = 90,
        CancellationToken cancellationToken = default) =>
        _securityAudit.PermissionReviewAsync(inactiveDays, cancellationToken);

    /// <summary>كل دور وكل وحدة وكل إجراء — لتصدير تقرير المراجعة لملف واحد.</summary>
    public async Task<List<string>> ExportReviewLinesAsync(CancellationToken cancellationToken = default)
    {
        var report = await ReviewAsync(90, cancellationToken);
        var lines = new List<string>
        {
            $"تقرير مراجعة الصلاحيات — {report.GeneratedAt:yyyy-MM-dd HH:mm}",
            $"عدد المستخدمين: {report.TotalUsers}",
            string.Empty,
            "الأدوار:"
        };

        foreach (var role in report.Roles)
        {
            lines.Add($"{role.RoleName} ({role.UserCount} مستخدم) — {(role.Description ?? "بدون وصف")}");
            lines.Add($"   صلاحية حذف: {(role.ModulesWithDelete.Count == 0 ? "لا" : string.Join("، ", role.ModulesWithDelete))}");
            lines.Add($"   صلاحية تصدير: {(role.ModulesWithExport.Count == 0 ? "لا" : string.Join("، ", role.ModulesWithExport))}");
            lines.Add($"   كل الصلاحيات: {(role.HasEverything ? "نعم" : "لا")} | يشوف التكلفة: {(role.CanViewCost ? "نعم" : "لا")}");
        }

        lines.Add(string.Empty);
        lines.Add($"مستخدمون مش دخلوا من {report.InactiveThresholdDays} يوم:");
        if (report.InactiveUsers.Count == 0) lines.Add("   لا يوجد");
        foreach (var user in report.InactiveUsers)
        {
            lines.Add(user.LastLoginAt is null
                ? $"   {user.FullName} ({user.UserName}) — لم يدخل نهائيًا"
                : $"   {user.FullName} ({user.UserName}) — آخر دخول {user.LastLoginAt:yyyy-MM-dd}");
        }

        return lines;
    }
}
