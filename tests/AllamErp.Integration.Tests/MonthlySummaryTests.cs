using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// أهم اختبار للملخصات الشهرية: مجموع الملخص لازم يساوي مجموع التفصيلي بالظبط لكل شهر.
/// لو الرقمين اختلفوا يبقى التقرير اللي بيقرا من الملخص بيكدب على اللي بيقرا من التفصيلي.
/// </summary>
public sealed class MonthlySummaryTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-summary-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public MonthlySummaryTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();
    }

    private AppDbContext Db() => _scope.ServiceProvider.GetRequiredService<AppDbContext>();

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { if (File.Exists(_path)) File.Delete(_path); } catch (IOException) { }
    }

    [Fact]
    public async Task Summary_totals_match_detail_totals_per_month()
    {
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        var clock = _scope.ServiceProvider.GetRequiredService<IClock>();

        // العميل والصنف والمخزن اللي الصفوف تحت بتشاور عليهم.
        db.Customers.Add(new Customer { Code = "C001", Name = "عميل تجميع", Phone = "01000000000", OpeningBalance = 0m, CreditLimit = 50000m, CreatedAt = clock.UtcNow });
        db.Items.Add(new Item { Sku = "ITM-SUM", Name = "صنف تجميع", BaseUnit = "قطعة", SalePrice = 20m, AvgCost = 5m, IsActive = true, CreatedAt = clock.UtcNow });
        db.Warehouses.Add(new Warehouse { Code = "W-SUM", NameAr = "مخزن تجميع" });
        await db.SaveChangesAsync();

        db.ProductionOrders.AddRange(
            new ProductionOrder
            {
                OrderNumber = "PO-1", CustomerId = 1, OrderDate = new DateOnly(2026, 1, 10),
                DueDate = new DateOnly(2026, 2, 1), Status = "in_production", Department = "sewing",
                ProductName = "تيشيرت", Qty = 100, SalePrice = 20m, EstimatedCost = 500m, ActualCost = 600m,
                CreatedAt = clock.UtcNow
            },
            new ProductionOrder
            {
                OrderNumber = "PO-2", CustomerId = 1, OrderDate = new DateOnly(2026, 2, 5),
                DueDate = new DateOnly(2026, 3, 1), Status = "in_production", Department = "printing",
                ProductName = "هودي", Qty = 50, SalePrice = 30m, EstimatedCost = 300m, ActualCost = 400m,
                CreatedAt = clock.UtcNow
            });
        await db.SaveChangesAsync();

        var orders = await db.ProductionOrders.OrderBy(o => o.Id).ToListAsync();
        db.ProductionLogs.AddRange(
            new ProductionLog { ProductionOrderId = orders[0].Id, WorkDate = new DateOnly(2026, 1, 15), QtyGood = 90, QtyDefect = 10, Wage = 120m, CreatedAt = clock.UtcNow },
            new ProductionLog { ProductionOrderId = orders[1].Id, WorkDate = new DateOnly(2026, 2, 15), QtyGood = 45, QtyDefect = 5, Wage = 60m, CreatedAt = clock.UtcNow });
        db.WasteLogs.AddRange(
            new WasteLog { ProductionOrderId = orders[0].Id, WorkDate = new DateOnly(2026, 1, 20), Qty = 4, CostValue = 40m, Reason = "عيب طباعة" },
            new WasteLog { ProductionOrderId = orders[1].Id, WorkDate = new DateOnly(2026, 2, 20), Qty = 2, CostValue = 25m, Reason = "عيب قماش" });
        db.StockMovements.AddRange(
            new StockMovement { ItemId = 1, WarehouseId = 1, MovementType = "in", Qty = 100m, UnitCost = 5m, TotalCost = 500m, CreatedAt = new DateTime(2026, 1, 5, 9, 0, 0), Reason = "توريد" },
            new StockMovement { ItemId = 1, WarehouseId = 1, MovementType = "out", Qty = 30m, UnitCost = 5m, TotalCost = 150m, CreatedAt = new DateTime(2026, 1, 20, 9, 0, 0), Reason = "صرف إنتاج" });
        await db.SaveChangesAsync();

        var rebuilt = await new MonthlySummaryService(db, clock).RebuildAsync();

        rebuilt.DepartmentRows.Should().Be(2);
        rebuilt.ItemFlowRows.Should().Be(1);

        // التفصيلي: نفس اللي الملخص لازم يطلعه لكل شهر/قسم
        var detail = await db.ProductionOrders
            .Where(o => !o.IsDeleted && o.Status != "cancelled")
            .Select(o => new { o.OrderDate, o.Department, o.Qty })
            .ToListAsync();
        var logsDetail = await db.ProductionLogs
            .Join(db.ProductionOrders, l => l.ProductionOrderId, o => o.Id, (l, o) => new { l.WorkDate, o.Department, l.QtyGood })
            .ToListAsync();
        var wasteDetail = await db.WasteLogs
            .Join(db.ProductionOrders, w => w.ProductionOrderId, o => o.Id, (w, o) => new { w.WorkDate, o.Department, w.Qty })
            .ToListAsync();

        foreach (var row in await db.MonthlyDepartmentSummaries.ToListAsync())
        {
            var month = row.Month;
            var qty = detail.Where(o => o.Department == row.Department && o.OrderDate.ToString("yyyy-MM") == month).Sum(o => o.Qty);
            var good = logsDetail.Where(l => l.Department == row.Department && l.WorkDate.ToString("yyyy-MM") == month).Sum(l => l.QtyGood);
            var wasteQty = wasteDetail.Where(w => w.Department == row.Department && w.WorkDate.ToString("yyyy-MM") == month).Sum(w => w.Qty);

            row.Qty.Should().Be(qty, $"كمية {row.Department} في {month}");
            row.GoodQty.Should().Be(good, $"سليم {row.Department} في {month}");
            row.WasteQty.Should().Be(wasteQty, $"هالك {row.Department} في {month}");
        }

        var flow = await db.MonthlyItemFlowSummaries.SingleAsync();
        flow.PurchasedQty.Should().Be(100m);
        flow.ConsumedQty.Should().Be(30m);
        flow.PurchasedValue.Should().Be(500m);
        flow.ConsumedValue.Should().Be(150m);
    }
}
