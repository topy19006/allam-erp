using System;
using System.Threading.Tasks;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// الحذف النهائي (بند ٦٦): استثناء للسجل اللي اتسجل بالغلط، بشرط تأكيد الاسم وسبب مكتوب،
/// ولازم يتسجل في سجل التدقيق بالاسم والسبب. والحذف المرفوض مايسيبش صف كأنه حصل.
/// </summary>
public sealed class HardDeleteAuditTests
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

    private static HardDeleteService Service(AppDbContext db) =>
        new(db, new Manager(), Writer(db));

    private static async Task<int> SeedSupplierAsync(AppDbContext db, string name = "مورد اتسجل بالغلط")
    {
        var supplier = new Supplier { Code = "S-66", Name = name, Balance = 0m };
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync();
        return supplier.Id;
    }

    [Fact]
    public async Task Hard_deleting_a_supplier_is_audited_with_the_typed_label_and_reason()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        var supplierId = await SeedSupplierAsync(db);
        var service = Service(db);

        var preview = await service.PreviewAsync("Supplier", supplierId);
        preview.IsSuccess.Should().BeTrue(preview.IsFailure ? preview.Error.Message : string.Empty);
        preview.Value.Allowed.Should().BeTrue(preview.Value.Reason);

        var deleted = await service.DeleteAsync("Supplier", supplierId, preview.Value.Label,
            "اتسجل مرتين بالغلط");
        deleted.IsSuccess.Should().BeTrue(deleted.IsFailure ? deleted.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "data.hardDelete");
        row.EntityName.Should().Be("Supplier");
        row.EntityId.Should().Be(supplierId.ToString());
        row.UserId.Should().Be(3, "الحذف النهائي لازم يتسجل باسم اللي عمله");
        row.OldValueJson.Should().Be(preview.Value.Label);
        row.Reason.Should().Be("اتسجل مرتين بالغلط");

        (await db.Suppliers.IgnoreQueryFilters().CountAsync(s => s.Id == supplierId)).Should().Be(0,
            "الحذف النهائي بيشيل الصف من القاعدة");
    }

    [Fact]
    public async Task Hard_deleting_with_a_wrong_typed_label_is_refused_and_leaves_no_audit_row()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        var supplierId = await SeedSupplierAsync(db);
        var service = Service(db);

        var deleted = await service.DeleteAsync("Supplier", supplierId, "اسم تاني خالص", "اتسجل بالغلط");
        deleted.IsFailure.Should().BeTrue();
        deleted.Error.Code.Should().Be("harddelete.confirm");
        (await db.AuditLogs.CountAsync(a => a.Action == "data.hardDelete")).Should().Be(0);
        (await db.Suppliers.IgnoreQueryFilters().CountAsync(s => s.Id == supplierId)).Should().Be(1);
    }

    [Fact]
    public async Task Hard_deleting_without_a_real_reason_is_refused()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        var supplierId = await SeedSupplierAsync(db);
        var service = Service(db);

        var deleted = await service.DeleteAsync("Supplier", supplierId, "مورد اتسجل بالغلط", "غلط");
        deleted.IsFailure.Should().BeTrue();
        deleted.Error.Code.Should().Be("harddelete.reason");
        (await db.AuditLogs.CountAsync(a => a.Action == "data.hardDelete")).Should().Be(0);
    }
}
