using System;
using System.Threading;
using System.Threading.Tasks;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// أمان الحساب: مفيش تسريب وجود حساب من رسالة الدخول، ومايفضلش النظام بلا مدير.
/// </summary>
public sealed class AccountSecurityTests
{
    private sealed class FakeHasher : IPasswordHasher
    {
        public string Hash(string password) => "H:" + password;
        public bool Verify(string password, string hash) => hash == "H:" + password;
    }

    private sealed class FixedClock : IClock
    {
        public DateTime UtcNow { get; set; } = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
        public DateOnly Today => DateOnly.FromDateTime(UtcNow);
    }

    private sealed class NoAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string entityName, string? entityId, string? oldValueJson = null,
            string? newValueJson = null, string? reason = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public void Stage(string action, string entityName, string? entityId, string? oldValueJson = null,
            string? newValueJson = null, string? reason = null) { }
    }

    private sealed class Operator : ICurrentUser
    {
        public int? UserId => 1;
        public string? UserName => "admin";
        public string? FullName => "مدير";
        public string? RoleName => "مدير النظام";
        public bool CanViewCost => true;
        public void SignIn(SessionUser user) { }
        public void SignOut() { }
        public bool HasPermission(string moduleKey, PermissionAction action) => true;
    }

    private static AppDbContext Context(string name) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(name).Options);

    [Fact]
    public async Task Locked_account_returns_the_same_message_as_a_wrong_password()
    {
        await using var db = Context(nameof(Locked_account_returns_the_same_message_as_a_wrong_password));
        var clock = new FixedClock();
        var hasher = new FakeHasher();

        db.Roles.Add(new Role { Id = 1, Name = "sales", NameAr = "مبيعات" });
        db.Users.Add(new User
        {
            Id = 1, UserName = "sales", FullName = "مندوب", RoleId = 1,
            PasswordHash = hasher.Hash("Correct#1"), IsActive = true,
            LockedUntil = clock.UtcNow.AddMinutes(10)
        });
        db.Users.Add(new User
        {
            Id = 2, UserName = "other", FullName = "تاني", RoleId = 1,
            PasswordHash = hasher.Hash("Correct#1"), IsActive = true
        });
        await db.SaveChangesAsync();

        var service = new AuthService(db, hasher, clock);

        var locked = await service.LoginAsync("sales", "Correct#1");
        var wrongPassword = await service.LoginAsync("other", "wrong-pass");

        locked.IsFailure.Should().BeTrue();
        wrongPassword.IsFailure.Should().BeTrue();
        locked.Error.Code.Should().Be(wrongPassword.Error.Code,
            "رسالة مختلفة معناها إن أي حد يعرف إن الاسم موجود");
        locked.Error.Message.Should().Be(wrongPassword.Error.Message);

        // والتفصيل الحقيقي لازم يفضل في سجل المحاولات للمراجعة.
        var attempt = await db.LoginAttempts
            .Where(a => a.UserName == "sales")
            .OrderByDescending(a => a.Id)
            .FirstAsync();
        attempt.Reason.Should().Contain("مقفل");
    }

    [Fact]
    public async Task Removing_admin_rights_from_the_last_admin_role_is_refused()
    {
        await using var db = Context(nameof(Removing_admin_rights_from_the_last_admin_role_is_refused));
        var clock = new FixedClock();

        db.Roles.Add(new Role { Id = 1, Name = "admin", NameAr = "مدير النظام" });
        db.Roles.Add(new Role { Id = 2, Name = "sales", NameAr = "مبيعات" });
        db.RolePermissions.Add(new RolePermission { RoleId = 1, ModuleKey = Modules.Settings, CanView = true, CanEdit = true });
        db.RolePermissions.Add(new RolePermission { RoleId = 2, ModuleKey = Modules.Sales, CanView = true, CanCreate = true });
        db.Users.Add(new User { Id = 1, UserName = "admin", FullName = "مدير", RoleId = 1, PasswordHash = "H:x", IsActive = true });
        await db.SaveChangesAsync();

        var service = new PermissionAdminService(db, new NoAudit(), new Operator());

        var result = await service.SaveMatrixAsync(1, new[]
        {
            new PermissionCell(Modules.Settings, "الإعدادات", CanView: false, CanCreate: false, CanEdit: false,
                CanDelete: false)
        });

        result.IsFailure.Should().BeTrue("آخر دور مدير مايتشالش منه تعديل الإعدادات");
        result.Error.Code.Should().Be("permission.lastAdmin");

        var permission = await db.RolePermissions.FirstAsync(p => p.RoleId == 1 && p.ModuleKey == Modules.Settings);
        permission.CanEdit.Should().BeTrue("الصلاحية ما اتغيرتش في القاعدة");
    }
}
