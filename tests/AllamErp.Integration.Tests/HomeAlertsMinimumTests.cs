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
/// تنبيه المخزون بيطلع عند الحد الأدنى مش عند الصفر: الصنف اللي الحد بتاعه ٥ وباقي منه ٣ لسه
/// محتاج يتطلب، ولو استنينا لصفر يبقى استنينا متأخر. والصفر ليه تنبيهه الخاص لأنه بيوقف الشغل.
/// الاختبار بيشغّل استعلام التنبيهات الحقيقي على SQLite، فبيلقط أي مقارنة مش بتترجم.
/// </summary>
public sealed class HomeAlertsMinimumTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-min-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public HomeAlertsMinimumTests()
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
            FullName = "محمد علام",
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
            // a pooled handle can outlive the context briefly
        }
    }

    private HomeInsightsService Home(AppDbContext db) =>
        new(db, _scope.ServiceProvider.GetRequiredService<IClock>(),
            _scope.ServiceProvider.GetRequiredService<ICurrentUser>());

    [Fact]
    public async Task صنف_بين_الصفر_والحد_بيطلع_تنبيه_تحت_الحد_والصفر_تنبيه_خلاص()
    {
        var db = _scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();

        var warehouse = new Warehouse { Code = "W1", NameAr = "المخزن الرئيسي", Kind = "raw" };
        db.Warehouses.Add(warehouse);

        var below = new Item { Sku = "SKU-BELOW", Name = "شيلانة جير 62 شبكة", MinQty = 5m };
        var empty = new Item { Sku = "SKU-EMPTY", Name = "قطن", MinQty = 5m };
        var noMinimum = new Item { Sku = "SKU-NOMIN", Name = "صنف بلا حد أدنى", MinQty = 0m };
        db.Items.AddRange(below, empty, noMinimum);
        await db.SaveChangesAsync();

        db.StockBalances.AddRange(
            new StockBalance { ItemId = below.Id, WarehouseId = warehouse.Id, Qty = 3m, UpdatedAt = DateTime.UtcNow },
            new StockBalance { ItemId = empty.Id, WarehouseId = warehouse.Id, Qty = 0m, UpdatedAt = DateTime.UtcNow },
            new StockBalance { ItemId = noMinimum.Id, WarehouseId = warehouse.Id, Qty = 0m, UpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        var alerts = await Home(db).LoadAlertsAsync();

        var belowAlert = alerts.SingleOrDefault(a => a.Key == $"below-min:{below.Id}");
        belowAlert.Should().NotBeNull("الكمية ٣ والحد الأدنى ٥ = محتاج يتطلب دلوقتي");
        belowAlert!.Kind.Should().Be("صنف تحت الحد الأدنى");
        belowAlert.Title.Should().Be(below.Name, "العنوان بيقول أنهي صنف");
        belowAlert.Detail.Should().Contain("3").And.Contain("5");

        var emptyAlert = alerts.SingleOrDefault(a => a.Key == $"out-of-stock:{empty.Id}");
        emptyAlert.Should().NotBeNull("الصفر ليه تنبيهه الخاص");
        emptyAlert!.Kind.Should().Be("صنف خلص");
        emptyAlert.Title.Should().Be(empty.Name);

        alerts.Should().NotContain(a => a.Key.EndsWith($":{noMinimum.Id}"),
            "الصنف اللي مفيش له حد أدنى مابيتنبّهش");
    }

    [Fact]
    public async Task كارت_تحت_الحد_بيعد_الصنف_مرة_واحدة_بإجمالي_المخازن()
    {
        var db = _scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();

        var first = new Warehouse { Code = "W1", NameAr = "المخزن الأول", Kind = "raw" };
        var second = new Warehouse { Code = "W2", NameAr = "المخزن التاني", Kind = "raw" };
        db.Warehouses.AddRange(first, second);

        var spread = new Item { Sku = "SKU-SPREAD", Name = "صنف موزّع", MinQty = 5m };
        var shortItem = new Item { Sku = "SKU-SHORT", Name = "صنف ناقص", MinQty = 5m };
        db.Items.AddRange(spread, shortItem);
        await db.SaveChangesAsync();

        db.StockBalances.AddRange(
            new StockBalance { ItemId = spread.Id, WarehouseId = first.Id, Qty = 3m, UpdatedAt = DateTime.UtcNow },
            new StockBalance { ItemId = spread.Id, WarehouseId = second.Id, Qty = 3m, UpdatedAt = DateTime.UtcNow },
            new StockBalance { ItemId = shortItem.Id, WarehouseId = first.Id, Qty = 2m, UpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        var clock = _scope.ServiceProvider.GetRequiredService<IClock>();
        var kpis = await Home(db).LoadKpisAsync(clock.Today, new DateOnly(clock.Today.Year, clock.Today.Month, 1), CancellationToken.None);

        kpis.ItemsBelowMinimum.Should().Be(1,
            "الصنف الموزّع إجماليه ٦ والحد ٥ فمش محتاج يتطلب، والعدّ بالمخزن كان هيعدّه مرتين");
    }
}
