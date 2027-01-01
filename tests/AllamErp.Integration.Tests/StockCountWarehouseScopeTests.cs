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

namespace AllamErp.Integration.Tests;

/// <summary>
/// شيت الجرد بيخص المخزن المختار: صنف مش موجود في المخزن ده مايظهرش في الشيت،
/// وعدد الأصناف اللي الشاشة بتعدّه = عدد صفوف الشيت.
/// قبل الإصلاح كان الشيت بيجيب كل الأصناف النشطة (١٧) بينما المخزن فيه ٣،
/// والقايمة كانت فيها أصناف مخازن تانية — فروق جرد وهمية.
/// </summary>
public sealed class StockCountWarehouseScopeTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-count-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public StockCountWarehouseScopeTests()
    {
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
        try
        {
            if (File.Exists(_path)) File.Delete(_path);
        }
        catch (IOException)
        {
            // pooled handle may outlive the context briefly
        }
    }

    [Fact]
    public async Task Count_sheet_lists_only_the_items_that_live_in_the_selected_warehouse()
    {
        var sp = _scope.ServiceProvider;
        var db = sp.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        await sp.GetRequiredService<DbSeeder>().SeedAsync();
        var inventory = sp.GetRequiredService<InventoryService>();

        var warehouses = await db.Warehouses.OrderBy(w => w.Id).Take(2).ToListAsync();
        warehouses.Should().HaveCount(2);

        var inA = new Item { Sku = "CNT-A", Name = "خامة مخزن أ", AvgCost = 10m, BaseUnit = "كجم", SalePrice = 15m };
        var inB = new Item { Sku = "CNT-B", Name = "خامة مخزن ب", AvgCost = 20m, BaseUnit = "كجم", SalePrice = 30m };
        db.Items.AddRange(inA, inB);
        await db.SaveChangesAsync();

        db.StockBalances.AddRange(
            new StockBalance { ItemId = inA.Id, WarehouseId = warehouses[0].Id, Qty = 5m, AvgCost = 10m, UpdatedAt = DateTime.UtcNow },
            new StockBalance { ItemId = inB.Id, WarehouseId = warehouses[1].Id, Qty = 7m, AvgCost = 20m, UpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        var sheetA = await inventory.BuildCountSheetAsync(warehouses[0].Id, blind: false);
        sheetA.Select(r => r.Sku).Should().BeEquivalentTo(new[] { "CNT-A" });
        sheetA.Should().NotContain(r => r.Sku == "CNT-B");

        var sheetB = await inventory.BuildCountSheetAsync(warehouses[1].Id, blind: false);
        sheetB.Select(r => r.Sku).Should().BeEquivalentTo(new[] { "CNT-B" });

        // عدد أصناف المخزن في الشيت = عدد صفوف الأرصدة المميزة في المخزن ده.
        var distinctInA = await db.StockBalances.AsNoTracking()
            .Where(b => b.WarehouseId == warehouses[0].Id).Select(b => b.ItemId).Distinct().CountAsync();
        sheetA.Count.Should().Be(distinctInA);
    }
}
