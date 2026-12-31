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
/// حذف السجلات الرئيسية (مورد / مخزن): حذف منطقي بشرط، ولازم يتسجل باسم اللي عمله.
/// والحذف المرفوض مايسيبش صف تدقيق كأنه حصل.
/// </summary>
public sealed class MasterRecordDeleteAuditTests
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

    [Fact]
    public async Task Deleting_a_supplier_without_a_balance_is_audited()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        var clock = new FixedClock();

        var supplier = new Supplier { Code = "S-7", Name = "مورد اختبار", Balance = 0m };
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync();

        var service = new SupplierService(db, Writer(db), new Manager(), clock);
        var result = await service.DeleteAsync(supplier.Id);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "supplier.delete");
        row.EntityName.Should().Be(nameof(Supplier));
        row.EntityId.Should().Be(supplier.Id.ToString());
        row.UserId.Should().Be(3, "حذف مورد لازم يتسجل باسم اللي عمله");

        var reloaded = await db.Suppliers.AsNoTracking().IgnoreQueryFilters()
            .SingleAsync(s => s.Id == supplier.Id);
        reloaded.IsDeleted.Should().BeTrue("الحذف منطقي — الصف بيفضل في القاعدة");
    }

    [Fact]
    public async Task Deleting_a_supplier_with_a_balance_is_refused_and_leaves_no_audit_row()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        var clock = new FixedClock();

        var supplier = new Supplier { Code = "S-8", Name = "مورد عليه رصيد", Balance = 500m };
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync();

        var service = new SupplierService(db, Writer(db), new Manager(), clock);
        var result = await service.DeleteAsync(supplier.Id);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("supplier.balance");
        (await db.AuditLogs.CountAsync(a => a.Action == "supplier.delete")).Should().Be(0,
            "الحذف اللي اترفض مايسيبش أثر كأنه حصل");
        (await db.Suppliers.AsNoTracking().IgnoreQueryFilters().SingleAsync(s => s.Id == supplier.Id))
            .IsDeleted.Should().BeFalse();
    }

    [Fact]
    public async Task Deleting_an_empty_warehouse_is_audited()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var warehouse = new Warehouse { Code = "WH-3", NameAr = "مخزن فاضي", Kind = "raw" };
        db.Warehouses.Add(warehouse);
        await db.SaveChangesAsync();

        var service = new WarehouseService(db, Writer(db), new Manager());
        var result = await service.DeleteAsync(warehouse.Id);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "warehouse.delete");
        row.EntityName.Should().Be(nameof(Warehouse));
        row.EntityId.Should().Be(warehouse.Id.ToString());
        row.UserId.Should().Be(3, "حذف مخزن لازم يتسجل باسم اللي عمله");
        (await db.Warehouses.AsNoTracking().IgnoreQueryFilters().SingleAsync(w => w.Id == warehouse.Id))
            .IsDeleted.Should().BeTrue();
    }
}
