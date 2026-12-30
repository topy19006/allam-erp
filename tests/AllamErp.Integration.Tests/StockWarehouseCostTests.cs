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
/// تقييم المخزون بمتوسط المخزن: مخزن استلم بسعر ومخزن تاني بسعر مختلف بيطلعوا بقيمتين مختلفتين،
/// ومطابقة المخزون مع الدفاتر بتطلع نفس رقم تقييم المخزون. والصفوف القديمة (متوسط المخزن فاضي)
/// بتتقيّم بمتوسط الصنف — نفس قيمة ما قبل التغيير.
/// </summary>
public sealed class StockWarehouseCostTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-wcost-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public StockWarehouseCostTests()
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
    public async Task Each_warehouse_is_valued_at_its_own_average_and_reconciliation_matches()
    {
        var sp = _scope.ServiceProvider;
        var db = sp.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        await sp.GetRequiredService<DbSeeder>().SeedAsync();
        var inventory = sp.GetRequiredService<InventoryService>();
        var reconciliation = sp.GetRequiredService<AccountingReconciliationService>();
        var clock = sp.GetRequiredService<IClock>();

        var warehouses = await db.Warehouses.OrderBy(w => w.Id).Take(3).ToListAsync();
        var item = new Item { Sku = "WC-1", Name = "حبر تكلفتين", AvgCost = 10m, BaseUnit = "كجم" };
        db.Items.Add(item);
        await db.SaveChangesAsync();

        db.StockBalances.AddRange(
            // مخزن استلم بـ١٠
            new StockBalance { ItemId = item.Id, WarehouseId = warehouses[0].Id, Qty = 10m, AvgCost = 10m, UpdatedAt = DateTime.UtcNow },
            // ومخزن تاني استلم بـ٣٠
            new StockBalance { ItemId = item.Id, WarehouseId = warehouses[1].Id, Qty = 10m, AvgCost = 30m, UpdatedAt = DateTime.UtcNow },
            // وصف قديم قبل ما العمود يتضاف: متوسطه فاضي ⇒ متوسط الصنف (١٠)
            new StockBalance { ItemId = item.Id, WarehouseId = warehouses[2].Id, Qty = 5m, AvgCost = null, UpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        var stockValue = await inventory.StockValueAsync();
        stockValue.Should().Be(10m * 10m + 10m * 30m + 5m * 10m);

        var recon = await reconciliation.InventoryAsync(clock.Today);
        recon.StockValue.Should().Be(stockValue);

        var row = recon.Rows.Single(r => r.ItemId == item.Id);
        row.Qty.Should().Be(25m);
        row.Value.Should().Be(450m);
        row.AvgCost.Should().Be(18m); // 450 ÷ 25
    }
}
