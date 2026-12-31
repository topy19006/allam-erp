using System;
using System.Threading.Tasks;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// عمليات المستخدم الحساسة: تعطيل الحساب، تصفير كلمة السر، الـPIN ومسحه، وفك القفل.
/// كل واحدة لازم تسيب صف في سجل التدقيق باسم اللي عملها.
/// </summary>
public sealed class UserOpsAuditTests
{
    private sealed class FixedClock : IClock
    {
        public DateTime UtcNow { get; set; } = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
        public DateOnly Today => DateOnly.FromDateTime(UtcNow);
    }

    private sealed class Manager : ICurrentUser
    {
        public int? UserId => 3;
        public string? UserName => "manager";
        public string? FullName => "مدير";
        public string? RoleName => "مدير النظام";
        public bool CanViewCost => true;
        public void SignIn(SessionUser user) { }
        public void SignOut() { }
        public bool HasPermission(string moduleKey, PermissionAction action) => true;
    }

    private static async Task<(AppDbContext Db, SqliteConnection Connection)> NewDbAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options,
            new PermissionEnforcer(new Manager()));
        await db.Database.EnsureCreatedAsync();
        return (db, connection);
    }

    private static AuditWriter Writer(AppDbContext db) => new(db, new Manager(), new FixedClock());

    private static UserAdminService Admin(AppDbContext db, FixedClock clock) =>
        new(db, new Pbkdf2PasswordHasher(), new SettingsService(db),
            new ApprovalService(db, new Manager(), Writer(db), clock), Writer(db), new Manager(), clock);

    /// <summary>دور + مستخدم نشط مستهدف. الدور من غير صلاحية تعديل إعدادات، فمش «آخر مدير».</summary>
    private static async Task<int> SeedUserAsync(AppDbContext db, string userName = "cashier1",
        bool isActive = true)
    {
        var role = new Role { Name = "cashier", NameAr = "كاشير" };
        db.Roles.Add(role);
        await db.SaveChangesAsync();

        var user = new User
        {
            UserName = userName,
            FullName = "مستخدم اختبار",
            PasswordHash = new Pbkdf2PasswordHasher().Hash("OldPass!2026"),
            RoleId = role.Id,
            IsActive = isActive,
            FailedAttempts = 4,
            LockedUntil = new DateTime(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc)
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }

    [Fact]
    public async Task Disabling_a_user_is_audited_with_the_old_and_new_state()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        var clock = new FixedClock();
        var userId = await SeedUserAsync(db);

        var result = await Admin(db, clock).SetActiveAsync(userId, false);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "user.disable");
        row.EntityName.Should().Be(nameof(User));
        row.EntityId.Should().Be(userId.ToString());
        row.UserId.Should().Be(3, "تعطيل حساب لازم يتسجل باسم اللي عمله");
        row.OldValueJson.Should().Be("True");
        row.NewValueJson.Should().Be("False");
        (await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId)).IsActive.Should().BeFalse();
    }

    [Fact]
    public async Task Resetting_a_password_is_audited_and_forces_a_change_on_next_login()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        var clock = new FixedClock();
        var userId = await SeedUserAsync(db);

        var result = await Admin(db, clock).ResetPasswordAsync(userId, "operator-pass");
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "user.resetPassword");
        row.EntityName.Should().Be(nameof(User));
        row.EntityId.Should().Be(userId.ToString());
        row.UserId.Should().Be(3, "تصفير كلمة سر لازم يتسجل باسم اللي عمله");
        row.Reason.Should().Contain("صفر كلمة سر");

        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId);
        user.MustChangePassword.Should().BeTrue("الكلمة المؤقتة لازم تتغير أول دخول");
        user.FailedAttempts.Should().Be(0);
        user.LockedUntil.Should().BeNull();
    }

    [Fact]
    public async Task Setting_a_pin_is_audited()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        var clock = new FixedClock();
        var userId = await SeedUserAsync(db);

        var result = await Admin(db, clock).SetPinAsync(userId, "4821");
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "user.pin");
        row.EntityName.Should().Be(nameof(User));
        row.EntityId.Should().Be(userId.ToString());
        row.UserId.Should().Be(3, "ضبط PIN لازم يتسجل باسم اللي عمله");
        (await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId)).PinHash.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task Clearing_a_pin_is_audited()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        var clock = new FixedClock();
        var userId = await SeedUserAsync(db);
        var service = Admin(db, clock);
        (await service.SetPinAsync(userId, "4821")).IsSuccess.Should().BeTrue();

        var result = await service.ClearPinAsync(userId);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "user.pin.clear");
        row.EntityName.Should().Be(nameof(User));
        row.EntityId.Should().Be(userId.ToString());
        row.UserId.Should().Be(3, "مسح PIN لازم يتسجل باسم اللي عمله");
        (await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId)).PinHash.Should().BeNull();
    }

    [Fact]
    public async Task Unlocking_a_user_is_audited()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        var clock = new FixedClock();
        var userId = await SeedUserAsync(db);

        var result = await Admin(db, clock).UnlockAsync(userId);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "user.unlock");
        row.EntityName.Should().Be(nameof(User));
        row.EntityId.Should().Be(userId.ToString());
        row.UserId.Should().Be(3, "فك قفل حساب لازم يتسجل باسم اللي عمله");

        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId);
        user.FailedAttempts.Should().Be(0);
        user.LockedUntil.Should().BeNull();
    }
}
