using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// بند ٣: التصدير صلاحية مستقلة. الجلسة لازم تنقل CanExport من الدور للمستخدم،
/// وإلا كل الأدوار (حتى مدير النظام) تبقى ممنوعة من التصدير والطباعة.
/// </summary>
public class ExportPermissionSessionTests
{
    private static async Task<(AppDbContext Db, string UserName)> SeededAsync(string name, bool canExport)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(name)
            .Options);

        var hasher = new Pbkdf2PasswordHasher();
        var role = new Role { Name = canExport ? "Admin" : "Sales", NameAr = canExport ? "مدير" : "مبيعات", CanViewCost = canExport };
        db.Roles.Add(role);
        await db.SaveChangesAsync();

        db.Users.Add(new User
        {
            UserName = canExport ? "admin" : "sales",
            FullName = canExport ? "مدير" : "مبيعات",
            RoleId = role.Id,
            PasswordHash = hasher.Hash("Admin@1234"),
            MustChangePassword = false,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        db.RolePermissions.Add(new RolePermission
        {
            RoleId = role.Id, ModuleKey = Modules.Sales,
            CanView = true, CanCreate = true, CanEdit = true, CanDelete = false, CanExport = canExport
        });
        await db.SaveChangesAsync();
        return (db, canExport ? "admin" : "sales");
    }

    [Fact]
    public async Task Admin_role_with_export_permission_can_export()
    {
        var (db, userName) = await SeededAsync(nameof(Admin_role_with_export_permission_can_export), canExport: true);
        await using var _ = db;
        var service = new AuthService(db, new Pbkdf2PasswordHasher(), new SystemClock());

        var result = await service.LoginAsync(userName, "Admin@1234");

        result.IsSuccess.Should().BeTrue();
        result.Value.Permissions[Modules.Sales].CanExport.Should().BeTrue();

        var currentUser = new CurrentUser();
        currentUser.SignIn(result.Value);
        currentUser.HasPermission(Modules.Sales, PermissionAction.Export).Should().BeTrue();
    }

    [Fact]
    public async Task Sales_role_without_export_permission_stays_blocked()
    {
        var (db, userName) = await SeededAsync(nameof(Sales_role_without_export_permission_stays_blocked), canExport: false);
        await using var _ = db;
        var service = new AuthService(db, new Pbkdf2PasswordHasher(), new SystemClock());

        var result = await service.LoginAsync(userName, "Admin@1234");

        result.IsSuccess.Should().BeTrue();
        result.Value.Permissions[Modules.Sales].CanExport.Should().BeFalse();

        var currentUser = new CurrentUser();
        currentUser.SignIn(result.Value);
        currentUser.HasPermission(Modules.Sales, PermissionAction.Export).Should().BeFalse();
        currentUser.HasPermission(Modules.Sales, PermissionAction.View).Should().BeTrue();
    }
}
