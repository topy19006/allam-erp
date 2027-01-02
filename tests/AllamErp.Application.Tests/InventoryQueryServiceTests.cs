using AllamErp.Shared;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// شاشة المخزون وتقاريرها: الترقيم والفلترة في القاعدة، والراكد والسريع على صنف
/// ليه رصيد في أكتر من مخزن — ده اللي كان بيرمي duplicate key قبل الإصلاح.
/// </summary>
public sealed class InventoryQueryServiceTests : IDisposable
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"allam-inv-{Guid.NewGuid():N}.db");
    private readonly AppDbContext _db;
    private readonly InventoryQueryService _service;
    private readonly SystemClock _clock = new();

    public InventoryQueryServiceTests()
    {
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={_databasePath}")
            .Options);
        _db.Database.EnsureCreated();
        _service = new InventoryQueryService(_db, _clock);
    }

    public void Dispose()
    {
        // ملف SQLite بيتقفل لما الـpool يتمسح — من غير كده الحذف بيفشل على ويندوز
        // بـ«The process cannot access the file because it is being used by another process».
        _db.Database.CloseConnection();
        _db.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            if (File.Exists(_databasePath)) File.Delete(_databasePath);
        }
        catch (IOException)
        {
            // ملف مؤقت في مجلد النظام — لو اتقفل متأخر شوية مش مشكلة الاختبار.
        }
    }

    private (Warehouse Central, Warehouse Sewing) SeedWarehouses()
    {
        var central = new Warehouse { Code = "WH-C", NameAr = "المخزن المركزي", Kind = "raw" };
        var sewing = new Warehouse { Code = "WH-SEW", NameAr = "مخزن الخياطة", Kind = "raw" };
        _db.Warehouses.AddRange(central, sewing);
        _db.SaveChanges();
        return (central, sewing);
    }

    private Item SeedItem(string sku, string name, decimal minQty, decimal avgCost = 10m)
    {
        var item = new Item
        {
            Sku = sku, Name = name, BaseUnit = "قطعة", SalePrice = 20m, AvgCost = avgCost,
            MinQty = minQty, IsActive = true, IsDeleted = false, CreatedAt = new DateTime(2026, 1, 1)
        };
        _db.Items.Add(item);
        _db.SaveChanges();
        return item;
    }

    private void SeedBalance(Item item, Warehouse warehouse, decimal qty, decimal? avgCost = null)
    {
        _db.StockBalances.Add(new StockBalance
        {
            ItemId = item.Id, WarehouseId = warehouse.Id, Qty = qty, AvgCost = avgCost,
            UpdatedAt = new DateTime(2026, 6, 1)
        });
        _db.SaveChanges();
    }

    private void SeedMovement(Item item, Warehouse warehouse, decimal qty, DateTime at, decimal unitCost = 10m)
    {
        _db.StockMovements.Add(new StockMovement
        {
            ItemId = item.Id, WarehouseId = warehouse.Id, MovementType = qty < 0 ? "out" : "in",
            Qty = qty, UnitCost = unitCost, TotalCost = qty * unitCost, CreatedAt = at
        });
        _db.SaveChanges();
    }

    [Fact]
    public async Task DeadAndFast_DoesNotThrow_WhenItemHasBalanceInTwoWarehouses()
    {
        // الصنف الواحد بيظهر سطر لكل مخزن في شاشة المخزون — التقرير لازم يتحمّل ده.
        var (central, sewing) = SeedWarehouses();
        var item = SeedItem("ITM-1", "قماش قطن", minQty: 10m, avgCost: 50m);
        SeedBalance(item, central, 100m);
        SeedBalance(item, sewing, 40m);
        SeedMovement(item, central, 100m, DateTime.UtcNow.AddDays(-200));

        var (dead, fast) = await _service.DeadAndFastAsync(90);

        dead.Should().NotBeEmpty();
        dead.Should().OnlyContain(row => row.Sku == "ITM-1");
        fast.Should().BeEmpty();
    }

    [Fact]
    public async Task DeadAndFast_FastMovers_AreItemsWithOutboundMovementInWindow()
    {
        var (central, _) = SeedWarehouses();
        var slow = SeedItem("ITM-SLOW", "صنف راكد", minQty: 5m);
        var fast = SeedItem("ITM-FAST", "صنف بيتحرك", minQty: 5m);
        SeedBalance(slow, central, 30m);
        SeedBalance(fast, central, 30m);
        SeedMovement(slow, central, 30m, DateTime.UtcNow.AddDays(-200));
        SeedMovement(fast, central, -25m, DateTime.UtcNow.AddDays(-10));

        var (dead, movers) = await _service.DeadAndFastAsync(90);

        dead.Should().Contain(row => row.Sku == "ITM-SLOW");
        dead.Should().NotContain(row => row.Sku == "ITM-FAST");
        movers.Should().Contain(row => row.Sku == "ITM-FAST");
    }

    [Fact]
    public async Task Aging_And_DeadStock_Agree_WhenItemWasReceivedButNeverIssued()
    {
        // صنف اتستلم امبارح وماصرفش ولا مرة. السؤالين مختلفين ولازم يتقالوا مختلفين:
        // أعمار المخزون بتسأل «بقاله قد إيه مبيتصرفش» (ماصرفش = 999)، والركود بيسأل
        // «مفيش عليه أي حركة» — والاستلام حركة، فالصنف **مش** راكد. قبل كده الشاشتين كانوا
        // يعرضوا نفس الصنف بقيمتين مختلفتين، والركود كان بيعدّ كل صنف عنده رصيد راكد من أول يوم.
        var (central, _) = SeedWarehouses();
        var item = SeedItem("ITM-RECV", "صنف مستلم وماصرفش", minQty: 5m, avgCost: 100m);
        SeedBalance(item, central, 100m);
        SeedMovement(item, central, 100m, DateTime.UtcNow.AddDays(-1));

        var aging = await _service.StockAgingAsync();
        var deadValue = await _service.DeadStockValueAsync(90);
        var (dead, fast) = await _service.DeadAndFastAsync(90);

        var row = aging.Should().ContainSingle(r => r.Sku == "ITM-RECV").Subject;
        row.DaysSinceLastIssue.Should().Be(999, "مفيش صرف مسجّل — مش صفر يوم");
        row.Bucket.Should().Be("ماصرفش");

        // الشاشتين بيتفقوا: الصنف اللي اتحرك امبارح مش راكد، ومش داخل في قيمة الراكد.
        deadValue.Should().BeEmpty("الصنف اتحرك امبارح — الاستلام حركة، فمش راكد");
        dead.Should().BeEmpty("نفس السبب: آخر حركة عليه امبارح");
        fast.Should().BeEmpty();

        // والصنف اللي مالهوش أي حركة خالص بيتعلّم «لم يتحرك أبدًا» بدل رقم أيام مش مقيس.
        var untouched = SeedItem("ITM-NEVER", "صنف مالمسش حاجة", minQty: 0m, avgCost: 50m);
        SeedBalance(untouched, central, 10m);
        await _db.SaveChangesAsync();
        var (dead2, _) = await _service.DeadAndFastAsync(90);
        var never = dead2.Should().ContainSingle(r => r.Sku == "ITM-NEVER").Subject;
        never.NeverMoved.Should().BeTrue();
        never.LastMovement.Should().BeNull();
        dead2.Should().NotContain(r => r.Sku == "ITM-RECV");
    }

    [Fact]
    public async Task LoadAsync_PagesInDatabase_AndReportsTotalCount()
    {
        var (central, _) = SeedWarehouses();
        for (var i = 1; i <= 5; i++)
        {
            var item = SeedItem($"ITM-{i:D2}", $"صنف {i}", minQty: 0m);
            SeedBalance(item, central, i * 10m);
        }

        var first = await _service.LoadAsync(new InventoryFilter(null, null, null, 1, 2));
        var third = await _service.LoadAsync(new InventoryFilter(null, null, null, 3, 2));

        first.Rows.Should().HaveCount(2);
        first.TotalCount.Should().Be(5);
        third.Rows.Should().HaveCount(1);
        first.Rows.Select(r => r.Sku).Should().NotIntersectWith(third.Rows.Select(r => r.Sku));
    }

    [Fact]
    public async Task LoadAsync_StatusFilter_UsesSameRuleAsStatusOf()
    {
        var (central, _) = SeedWarehouses();
        var outOfStock = SeedItem("ITM-OUT", "منعدم", minQty: 0m);
        var low = SeedItem("ITM-LOW", "منخفض", minQty: 100m);
        var ok = SeedItem("ITM-OK", "متاح", minQty: 10m);
        SeedBalance(outOfStock, central, 0m);
        SeedBalance(low, central, 5m);
        SeedBalance(ok, central, 50m);

        var empty = await _service.LoadAsync(new InventoryFilter(null, null, "منعدم", 1, 20));
        var lowRows = await _service.LoadAsync(new InventoryFilter(null, null, "منخفض", 1, 20));
        var okRows = await _service.LoadAsync(new InventoryFilter(null, null, "متاح", 1, 20));

        empty.Rows.Should().ContainSingle().Which.Sku.Should().Be("ITM-OUT");
        lowRows.Rows.Should().ContainSingle().Which.Sku.Should().Be("ITM-LOW");
        okRows.Rows.Should().ContainSingle().Which.Sku.Should().Be("ITM-OK");
    }

    [Fact]
    public async Task LoadAsync_SearchMatchesSkuOrName_AndSummaryUsesFilteredRows()
    {
        var (central, _) = SeedWarehouses();
        var first = SeedItem("FAB-001", "قماش أبيض", minQty: 0m, avgCost: 10m);
        var second = SeedItem("INK-002", "حبر أسود", minQty: 0m, avgCost: 20m);
        SeedBalance(first, central, 10m);
        SeedBalance(second, central, 5m);

        var bySku = await _service.LoadAsync(new InventoryFilter("FAB", null, null, 1, 20));

        bySku.Rows.Should().ContainSingle().Which.Sku.Should().Be("FAB-001");
        bySku.TotalCount.Should().Be(1);
        bySku.Summary.ItemCount.Should().Be(1);
        bySku.Summary.TotalValue.Should().Be(100m);
    }

    /// <summary>
    /// «عدد الأصناف» في الملخص = أصناف مميزة، مش صفوف أرصدة: الصنف اللي في مخزنين
    /// بيتعدّ مرة واحدة، و«الرصيد» في صفحة المخزون هو اللي بيعدّ الصفوف.
    /// قبل الإصلاح كان الرقم بيعدّ (صنف × مخزن)، فصنف واحد في مخزنين كان بيظهر «٢ صنف».
    /// </summary>
    [Fact]
    public async Task Summary_counts_distinct_items_not_balance_rows()
    {
        var (central, sewing) = SeedWarehouses();
        var item = SeedItem("FAB-100", "قماش كتان", minQty: 0m, avgCost: 10m);
        SeedBalance(item, central, 10m);
        SeedBalance(item, sewing, 5m);

        var page = await _service.LoadAsync(new InventoryFilter(null, null, null, 1, 20));

        page.Rows.Should().HaveCount(2, "الصنف له رصيد في مخزنين — صفين في الجدول");
        page.TotalCount.Should().Be(2, "الترقيم بيتحرك على عدد صفوف الأرصدة");
        page.Summary.ItemCount.Should().Be(1, "الملخص بيعدّ الأصناف نفسها");
    }

    /// <summary>
    /// صلاحية عرض السعر بتتحسب على «النهاردة» اللي جاية من ساعة الخدمة، مش على ساعة الجهاز.
    /// قبل كده كان العرض بيبان منتهي لوحده بعد تاريخ الصلاحية، حتى لو الخدمة شغالة بساعة تانية.
    /// </summary>
    [Fact]
    public void Quote_expiry_follows_the_injected_today_not_the_machine_clock()
    {
        var validUntil = new DateOnly(2026, 12, 20);

        QuoteDetail Quote(DateOnly today) => new(1, "QT-1", new DateOnly(2026, 12, 1), validUntil, "sent",
            "مُرسل", "عميل", 1140m, 1000m, 140m, null, Array.Empty<QuoteLineRow>(), today);

        Quote(new DateOnly(2026, 12, 19)).IsExpired.Should().BeFalse("قبل تاريخ الصلاحية");
        Quote(new DateOnly(2026, 12, 20)).IsExpired.Should().BeFalse("يوم الصلاحية نفسه لسه ساري");
        Quote(new DateOnly(2026, 12, 21)).IsExpired.Should().BeTrue("بعد تاريخ الصلاحية");
        Quote(new DateOnly(2026, 12, 19)).CanConvert.Should().BeTrue();
        Quote(new DateOnly(2026, 12, 21)).CanConvert.Should().BeFalse();
    }

}
