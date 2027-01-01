using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// حارس قاعدة «الفلوس في SQL» (docs/money-in-sql.md).
/// الفلوس على SQLite متخزنة أعداد صحيحة بمقياس ١٠^٤: جمع عمود واحد آمن، وحاصل ضرب عمودين
/// بيرجع مكبّر ١٠٬٠٠٠ مرة إلا لو اتقسم على ١m. التست ده بيقيس الأرقام نفسها، مش بيثق في التعليقات.
/// </summary>
public sealed class MoneyInSqlTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-money-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public MoneyInSqlTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();
    }

    private AppDbContext Db => _scope.ServiceProvider.GetRequiredService<AppDbContext>();

    /// <summary>البيانات اللي كل الأرقام المتوقعة محسوبة عليها.</summary>
    private async Task SeedAsync()
    {
        var db = Db;
        await db.Database.EnsureCreatedAsync();
        var warehouse = new Warehouse { Code = "W1", NameAr = "مخزن" };
        db.Warehouses.Add(warehouse);
        await db.SaveChangesAsync();

        var a = new Item { Sku = "A", Name = "أ", AvgCost = 1.0001m, BaseUnit = "قطعة" };
        var b = new Item { Sku = "B", Name = "ب", AvgCost = 0.0001m, BaseUnit = "قطعة" };
        var c = new Item { Sku = "C", Name = "ج", AvgCost = 12.3456m, BaseUnit = "قطعة" };
        db.Items.AddRange(a, b, c);
        await db.SaveChangesAsync();

        db.StockBalances.AddRange(
            new StockBalance { ItemId = a.Id, WarehouseId = warehouse.Id, Qty = 3.3333m, AvgCost = null },
            new StockBalance { ItemId = b.Id, WarehouseId = warehouse.Id, Qty = 7m, AvgCost = null },
            new StockBalance { ItemId = c.Id, WarehouseId = warehouse.Id, Qty = 2.5m, AvgCost = 10.0000m });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Sum_of_a_single_money_column_is_exact()
    {
        await SeedAsync();
        var db = Db;

        // 3.3333×1.0001 + 7×0.0001 + 2.5×10 = 28.33433333 — بس العمود الواحد هنا هو Qty.
        var qty = await db.StockBalances.SumAsync(x => x.Qty);
        qty.Should().Be(12.8333m);
    }

    [Fact]
    public async Task Sum_of_a_product_is_ten_thousand_times_too_big_without_the_division()
    {
        await SeedAsync();
        var db = Db;

        var q = from balance in db.StockBalances
                join item in db.Items on balance.ItemId equals item.Id
                select new { balance.Qty, ItemCost = item.AvgCost, WarehouseCost = balance.AvgCost };

        var exact = 3.3333m * 1.0001m + 7m * 0.0001m + 2.5m * 10.0000m;
        exact.Should().Be(28.33433333m);

        var naive = await q.SumAsync(r => (decimal?)(r.Qty * (r.WarehouseCost ?? r.ItemCost)));
        naive.Should().Be(283343.3333m, "حاصل ضرب عمودين في SQL بيرجع مكبّر ١٠٬٠٠٠ مرة");
        (naive / exact).Should().Be(10000m);
    }

    [Fact]
    public async Task Sum_of_a_product_with_the_documented_division_matches_the_in_memory_sum_at_piastre_level()
    {
        await SeedAsync();
        var db = Db;

        var q = from balance in db.StockBalances
                join item in db.Items on balance.ItemId equals item.Id
                select new { balance.Qty, ItemCost = item.AvgCost, WarehouseCost = balance.AvgCost };

        var exact = 3.3333m * 1.0001m + 7m * 0.0001m + 2.5m * 10.0000m;
        var withDivision = await q.SumAsync(r => (decimal?)(r.Qty * (r.WarehouseCost ?? r.ItemCost) / 1m));

        // الشكل الموثّق بيقسم لكل صف، فبينقص آخر ٤ خانات — لكن على مستوى القرش هو نفس الرقم.
        AllamErp.Domain.Common.RoundingPolicy.Money(withDivision ?? 0m)
            .Should().Be(AllamErp.Domain.Common.RoundingPolicy.Money(exact));
        withDivision.Should().BeLessThan(exact, "القسمة لكل صف بتقص آخر ٤ خانات");
        (exact - (withDivision ?? 0m)).Should().BeLessThan(0.0001m);
    }

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        try { if (File.Exists(_path)) File.Delete(_path); } catch { }
    }
}
