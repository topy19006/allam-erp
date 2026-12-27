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
/// سجل اتسجل الساعة ١٢_٣٠ ص أو ١_٥٩ ص بالتوقيت المحلي لازم يظهر في تقرير «النهاردة»
/// وما يظهرش في تقرير «امبارح» — ده اللي بيحصل لمحمد لأنه بيشتغل بعد نص الليل.
/// </summary>
public sealed class ReviewUtcDayBoundaryTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-utc-day-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public ReviewUtcDayBoundaryTests(ITestOutputHelper output)
    {
        _output = output;
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();

        var user = _scope.ServiceProvider.GetRequiredService<ICurrentUser>();
        user.SignIn(new SessionUser
        {
            UserId = 1, UserName = "admin", RoleName = "مدير النظام", CanViewCost = true,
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

    private T Service<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();
    private AppDbContext Db => Service<AppDbContext>();
    private DateOnly Today => Service<IClock>().Today;

    /// <summary>لحظة محلية (يوم + ساعة) محوّلة لـUTC — نفس اللي بيتسجل في CreatedAt.</summary>
    private static DateTime LocalToUtc(DateOnly day, int hour, int minute) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(day.ToDateTime(new TimeOnly(hour, minute)), DateTimeKind.Unspecified),
            TimeZoneInfo.Local);

    [Fact]
    public async Task T1_تسوية_اتسجلت_١٢_٣٠_ص_بتظهر_في_النهاردة_ومش_في_امبارح()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();

        var item = new Item
        {
            Sku = "ITM-UTC-1", Name = "خام تجربة", BaseUnit = "متر", SalePrice = 10m, AvgCost = 5m,
            MinQty = 1m, IsActive = true, CreatedAt = DateTime.UtcNow
        };
        Db.Items.Add(item);
        await Db.SaveChangesAsync();

        var warehouseId = await Db.Warehouses.Select(w => w.Id).FirstAsync();
        var stamps = new[]
        {
            LocalToUtc(Today, 0, 30),   // ١٢_٣٠ ص
            LocalToUtc(Today, 1, 59),   // ١_٥٩ ص
            LocalToUtc(Today, 2, 1)     // ٢_٠١ ص
        };

        var number = 1;
        foreach (var stamp in stamps)
        {
            Db.StockAdjustments.Add(new StockAdjustment
            {
                AdjustmentNumber = $"ADJ-UTC-{number++}", ItemId = item.Id, WarehouseId = warehouseId,
                Qty = 1m, Value = 5m, ReasonCode = "count", CreatedAt = stamp
            });
        }
        await Db.SaveChangesAsync();

        var inventory = Service<InventoryService>();
        var todayRows = await inventory.ListAdjustmentsAsync(Today, Today);
        var yesterdayRows = await inventory.ListAdjustmentsAsync(Today.AddDays(-1), Today.AddDays(-1));

        _output.WriteLine($"T1 النهاردة: {todayRows.Count} · امبارح: {yesterdayRows.Count} · التوقيت المحلي {TimeZoneInfo.Local.Id}");
        foreach (var stamp in stamps) _output.WriteLine($"   محلي ١٢+ → UTC {stamp:yyyy-MM-dd HH:mm}");

        todayRows.Should().HaveCount(3, "التسويات اللي بعد نص الليل لازم تظهر في تقرير النهاردة");
        yesterdayRows.Should().BeEmpty("ممنوع تظهر في تقرير امبارح");
    }

    [Fact]
    public async Task T2_تسوية_١١_٣٠_م_امبارح_بتظهر_في_امبارح_ومش_في_النهاردة()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();

        var item = new Item
        {
            Sku = "ITM-UTC-2", Name = "خام تجربة ٢", BaseUnit = "متر", SalePrice = 10m, AvgCost = 5m,
            MinQty = 1m, IsActive = true, CreatedAt = DateTime.UtcNow
        };
        Db.Items.Add(item);
        await Db.SaveChangesAsync();
        var warehouseId = await Db.Warehouses.Select(w => w.Id).FirstAsync();

        Db.StockAdjustments.Add(new StockAdjustment
        {
            AdjustmentNumber = "ADJ-UTC-9", ItemId = item.Id, WarehouseId = warehouseId,
            Qty = 1m, Value = 5m, ReasonCode = "count", CreatedAt = LocalToUtc(Today.AddDays(-1), 23, 30)
        });
        await Db.SaveChangesAsync();

        var inventory = Service<InventoryService>();
        var todayRows = await inventory.ListAdjustmentsAsync(Today, Today);
        var yesterdayRows = await inventory.ListAdjustmentsAsync(Today.AddDays(-1), Today.AddDays(-1));

        todayRows.Should().BeEmpty();
        yesterdayRows.Should().HaveCount(1, "١١_٣٠ م امبارح = امبارح، مش النهاردة");
    }
}
