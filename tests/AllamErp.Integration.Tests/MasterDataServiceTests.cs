using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace AllamErp.Integration.Tests;

/// <summary>
/// شاشات المورد والمخزن ومرحلة الإنتاج على قاعدة SQLite حقيقية:
/// الإضافة والتعديل والتحقق والحذف الآمن.
/// </summary>
public sealed class MasterDataServiceTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"masterdata-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public MasterDataServiceTests(ITestOutputHelper output)
    {
        _out = output;
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();

        var user = _scope.ServiceProvider.GetRequiredService<ICurrentUser>();
        user.SignIn(new SessionUser
        {
            UserId = 1,
            UserName = "admin",
            RoleName = "مدير النظام",
            CanViewCost = true,
            Permissions = typeof(Modules).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.FieldType == typeof(string))
                .Select(f => (string)f.GetValue(null)!)
                .ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
        });
    }

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { if (File.Exists(_path)) File.Delete(_path); } catch (IOException) { }
    }

    private async Task<AppDbContext> DbAsync()
    {
        var db = _scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        await _scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();
        return db;
    }

    private static SupplierDraft Supplier(string code, string name, int terms = 30) =>
        new(code, name, "01000000000", "طنطا", "خامات", terms, "٣٠ يوم", null, null);

    // ── المورد ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task Supplier_is_created_and_duplicate_code_is_rejected()
    {
        await DbAsync();
        var suppliers = _scope.ServiceProvider.GetRequiredService<SupplierService>();

        var created = await suppliers.CreateAsync(Supplier("SUP-NEW", "مورد جديد"));
        _out.WriteLine($"create -> {created.IsFailure} / {created.Error?.Message}");
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);
        created.Value.Name.Should().Be("مورد جديد");
        created.Value.PaymentTermsDays.Should().Be(30);

        var duplicate = await suppliers.CreateAsync(Supplier("sup-new", "مورد تاني"));
        _out.WriteLine($"duplicate -> {duplicate.IsFailure} / {duplicate.Error?.Message}");
        duplicate.IsFailure.Should().BeTrue();

        var noName = await suppliers.CreateAsync(Supplier("SUP-NEW2", "  "));
        noName.IsFailure.Should().BeTrue();
        var negativeTerms = await suppliers.CreateAsync(Supplier("SUP-NEW3", "مورد", -5));
        negativeTerms.IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task Supplier_with_a_balance_cannot_be_deleted()
    {
        var db = await DbAsync();
        var suppliers = _scope.ServiceProvider.GetRequiredService<SupplierService>();
        var created = await suppliers.CreateAsync(Supplier("SUP-BAL", "مورد عليه رصيد"));

        var stored = await db.Suppliers.FirstAsync(s => s.Id == created.Value.Id);
        stored.Balance = 1500m;
        await db.SaveChangesAsync();

        var blocked = await suppliers.DeleteAsync(created.Value.Id);
        _out.WriteLine($"delete with balance -> {blocked.IsFailure} / {blocked.Error?.Message}");
        blocked.IsFailure.Should().BeTrue();

        stored.Balance = 0m;
        await db.SaveChangesAsync();
        var deleted = await suppliers.DeleteAsync(created.Value.Id);
        _out.WriteLine($"delete with zero balance -> {deleted.IsFailure} / {deleted.Error?.Message}");
        deleted.IsSuccess.Should().BeTrue();
        (await db.Suppliers.AsNoTracking().IgnoreQueryFilters().FirstAsync(s => s.Id == created.Value.Id))
            .IsDeleted.Should().BeTrue();
    }

    // ── المخزن ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task Warehouse_is_created_and_duplicate_name_or_code_is_rejected()
    {
        await DbAsync();
        var warehouses = _scope.ServiceProvider.GetRequiredService<WarehouseService>();

        var created = await warehouses.CreateAsync(new WarehouseDraft("W-NEW", "مخزن المنتج التام", WarehouseKinds.Finished, null, null));
        _out.WriteLine($"create -> {created.IsFailure} / {created.Error?.Message}");
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);

        var sameName = await warehouses.CreateAsync(new WarehouseDraft("W-OTHER", "مخزن المنتج التام", WarehouseKinds.Finished, null, null));
        _out.WriteLine($"duplicate name -> {sameName.IsFailure} / {sameName.Error?.Message}");
        sameName.IsFailure.Should().BeTrue();

        var sameCode = await warehouses.CreateAsync(new WarehouseDraft("w-new", "مخزن تاني", WarehouseKinds.Finished, null, null));
        sameCode.IsFailure.Should().BeTrue();

        var badKind = await warehouses.CreateAsync(new WarehouseDraft("W-BAD", "مخزن غلط", "نوع-مش-موجود", null, null));
        badKind.IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task Warehouse_with_stock_cannot_be_deleted()
    {
        var db = await DbAsync();
        var warehouses = _scope.ServiceProvider.GetRequiredService<WarehouseService>();
        var created = await warehouses.CreateAsync(new WarehouseDraft("W-STK", "مخزن عليه رصيد", WarehouseKinds.Finished, null, null));

        var item = new Item { Sku = "MD-1", Name = "صنف", BaseUnit = "قطعة" };
        db.Items.Add(item);
        await db.SaveChangesAsync();
        db.StockBalances.Add(new StockBalance { ItemId = item.Id, WarehouseId = created.Value.Id, Qty = 5m, UpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        var blocked = await warehouses.DeleteAsync(created.Value.Id);
        _out.WriteLine($"delete with stock -> {blocked.IsFailure} / {blocked.Error?.Message}");
        blocked.IsFailure.Should().BeTrue();

        var balance = await db.StockBalances.FirstAsync(b => b.WarehouseId == created.Value.Id);
        balance.Qty = 0m;
        await db.SaveChangesAsync();

        var withMovement = await warehouses.DeleteAsync(created.Value.Id);
        _out.WriteLine($"delete with zero stock (no movements yet) -> {withMovement.IsFailure} / {withMovement.Error?.Message}");
        withMovement.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task Warehouse_with_child_departments_cannot_be_deleted()
    {
        var db = await DbAsync();
        var warehouses = _scope.ServiceProvider.GetRequiredService<WarehouseService>();
        var parent = await warehouses.CreateAsync(new WarehouseDraft("W-PAR", "مخزن أب", WarehouseKinds.Central, null, null));
        var child = await warehouses.CreateAsync(new WarehouseDraft("W-CHD", "مخزن قسم", WarehouseKinds.Dtf, parent.Value.Id, null));
        child.IsSuccess.Should().BeTrue(child.IsFailure ? child.Error.Message : string.Empty);

        var blocked = await warehouses.DeleteAsync(parent.Value.Id);
        _out.WriteLine($"delete parent with children -> {blocked.IsFailure} / {blocked.Error?.Message}");
        blocked.IsFailure.Should().BeTrue();
        (await db.Warehouses.AsNoTracking().CountAsync(w => w.ParentWarehouseId == parent.Value.Id && !w.IsDeleted))
            .Should().Be(1);
    }

    // ── مرحلة الإنتاج ──────────────────────────────────────────────────────

    [Fact]
    public async Task Stage_is_created_updated_and_deactivated()
    {
        var db = await DbAsync();
        var stages = _scope.ServiceProvider.GetRequiredService<ProductionStageService>();

        var created = await stages.CreateAsync(new StageDraft("تطريز", 5, true));
        _out.WriteLine($"create -> {created.IsFailure} / {created.Error?.Message}");
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);

        var duplicate = await stages.CreateAsync(new StageDraft("تطريز", 6, true));
        duplicate.IsFailure.Should().BeTrue();

        var negative = await stages.CreateAsync(new StageDraft("كبس", -1, true));
        negative.IsFailure.Should().BeTrue();

        var updated = await stages.UpdateAsync(created.Value.Id, new StageDraft("تطريز يدوي", 2, true));
        _out.WriteLine($"update -> {updated.IsFailure} / {updated.Error?.Message}");
        updated.IsSuccess.Should().BeTrue();
        updated.Value.SortOrder.Should().Be(2);

        (await stages.DeactivateAsync(created.Value.Id)).IsSuccess.Should().BeTrue();
        (await db.ProductionStages.AsNoTracking().FirstAsync(s => s.Id == created.Value.Id)).IsActive.Should().BeFalse();
    }
}
