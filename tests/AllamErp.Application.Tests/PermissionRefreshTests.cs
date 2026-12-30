using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// تغيير الصلاحيات أثناء الجلسة: المدير بيشيل صلاحية من مستخدم شغال، والحاجز قبل الحفظ
/// بيراجع الصلاحيات من القاعدة (كاش ١٠ ثواني + إلغاء فوري بعد أي تعديل).
/// </summary>
public sealed class PermissionRefreshTests
{
    private sealed class FixedClock : IClock
    {
        public DateTime UtcNow { get; set; } = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
        public DateOnly Today => DateOnly.FromDateTime(UtcNow);
    }

    private static (ServiceProvider Provider, CurrentUser User, string Database) Build()
    {
        var database = "perm-refresh-" + Guid.NewGuid().ToString("N");
        var services = new ServiceCollection();
        services.AddSingleton<IClock, FixedClock>();
        services.AddSingleton<ICurrentUser, CurrentUser>();
        services.AddScoped<IPermissionEnforcer, PermissionEnforcer>();
        services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(database));
        services.AddScoped<IAppDbContext>(provider => provider.GetRequiredService<AppDbContext>());

        var provider = services.BuildServiceProvider();
        return (provider, (CurrentUser)provider.GetRequiredService<ICurrentUser>(), database);
    }

    [Fact]
    public async Task Revoked_permission_applies_to_a_running_session_after_invalidation()
    {
        var (provider, user, _) = Build();
        using var _provider = provider;

        // دور فيه صلاحية تعديل الحسابات، والمستخدم داخل بجلسة فيها الصلاحية.
        await using (var seed = provider.CreateScope().ServiceProvider.GetRequiredService<AppDbContext>())
        {
            seed.Roles.Add(new Role { Id = 1, Name = "acc", NameAr = "محاسب" });
            seed.Users.Add(new User { Id = 1, UserName = "acc", FullName = "محاسب", RoleId = 1, PasswordHash = "H:x", IsActive = true });
            seed.RolePermissions.Add(new RolePermission { RoleId = 1, ModuleKey = Modules.Accounting, CanView = true, CanCreate = true, CanEdit = true });
            // تعديل صلاحيات الدور بيكتب RolePermission، وده محتاج «تعديل الإعدادات» — فلازم يكون في الدور
            // صف إعدادات فعلي في القاعدة، لأن أول حفظ بيراجع الصلاحيات من القاعدة ويستبدل اللي في الجلسة.
            seed.RolePermissions.Add(new RolePermission { RoleId = 1, ModuleKey = Modules.Settings, CanView = true, CanCreate = true, CanEdit = true });
            await seed.SaveChangesAsync();
        }

        user.SignIn(new SessionUser
        {
            UserId = 1, UserName = "acc", FullName = "محاسب", RoleName = "محاسب",
            Permissions = new Dictionary<string, ModulePermission>
            {
                [Modules.Accounting] = new(true, true, true, true),
                // تعديل صلاحيات دور بيكتب RolePermission = محتاج تعديل الإعدادات (زي المدير).
                [Modules.Settings] = new(true, true, true, true)
            }
        });

        // أول حفظ: مسموح (وكمان بيحمّل الصلاحيات من القاعدة).
        SaveAccount(provider);
        user.HasPermission(Modules.Accounting, PermissionAction.Edit).Should().BeTrue();

        // المدير شال صلاحية التعديل من الدور.
        await using (var edit = provider.CreateScope().ServiceProvider.GetRequiredService<AppDbContext>())
        {
            var permission = await edit.RolePermissions.FirstAsync(p => p.RoleId == 1 && p.ModuleKey == Modules.Accounting);
            permission.CanCreate = false;
            permission.CanEdit = false;
            await edit.SaveChangesAsync();
        }

        PermissionEnforcer.Invalidate();

        var act = () => SaveAccount(provider);
        act.Should().Throw<PermissionDeniedException>("الصلاحية اتشالت والجلسة لسه شغالة");
        user.HasPermission(Modules.Accounting, PermissionAction.Create).Should().BeFalse();
    }

    /// <summary>
    /// التنقل بين الشاشات بيجبر الصلاحيات تتقرأ من القاعدة فورًا — مش بيستنى الـ١٠ ثواني.
    /// </summary>
    [Fact]
    public async Task Navigation_refresh_applies_the_change_without_waiting_for_the_cache()
    {
        var (provider, user, _) = Build();
        using var _provider = provider;

        await using (var seed = provider.CreateScope().ServiceProvider.GetRequiredService<AppDbContext>())
        {
            seed.Roles.Add(new Role { Id = 1, Name = "acc", NameAr = "محاسب" });
            seed.Users.Add(new User { Id = 1, UserName = "acc", FullName = "محاسب", RoleId = 1, PasswordHash = "H:x", IsActive = true });
            seed.RolePermissions.Add(new RolePermission { RoleId = 1, ModuleKey = Modules.Accounting, CanView = true, CanCreate = true, CanEdit = true });
            // تعديل صلاحيات الدور بيكتب RolePermission = محتاج تعديل الإعدادات، ولازم يكون في الدور
            // صف إعدادات فعلي في القاعدة، لأن التحديث بيستبدل صلاحيات الجلسة باللي في القاعدة.
            seed.RolePermissions.Add(new RolePermission { RoleId = 1, ModuleKey = Modules.Settings, CanView = true, CanCreate = true, CanEdit = true });
            await seed.SaveChangesAsync();
        }

        user.SignIn(new SessionUser
        {
            UserId = 1, UserName = "acc", FullName = "محاسب", RoleName = "محاسب",
            Permissions = new Dictionary<string, ModulePermission>
            {
                [Modules.Accounting] = new(true, true, true, true),
                [Modules.Settings] = new(true, true, true, true)
            }
        });

        // زي ما بيحصل في التنقل: الحاجز بيقرأ من القاعدة ويستبدل صلاحيات الجلسة.
        Enforcer(provider).Refresh();
        user.HasPermission(Modules.Accounting, PermissionAction.Edit).Should().BeTrue();

        // المدير شال التعديل، والمستخدم لسه في نفس الجلسة.
        await using (var edit = provider.CreateScope().ServiceProvider.GetRequiredService<AppDbContext>())
        {
            var permission = await edit.RolePermissions.FirstAsync(p => p.RoleId == 1 && p.ModuleKey == Modules.Accounting);
            permission.CanEdit = false;
            await edit.SaveChangesAsync();
        }

        Enforcer(provider).Refresh();

        user.HasPermission(Modules.Accounting, PermissionAction.Edit)
            .Should().BeFalse("التنقل بيحدّث الصلاحيات فورًا من غير انتظار الكاش");
    }

    private static IPermissionEnforcer Enforcer(ServiceProvider provider) =>
        (IPermissionEnforcer)provider.CreateScope().ServiceProvider.GetRequiredService<IPermissionEnforcer>();

    private static void SaveAccount(ServiceProvider provider)
    {
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Accounts.Add(new Account { Code = "1101", Name = "بنك", AccountType = "asset" });
        db.SaveChanges();
    }
}
