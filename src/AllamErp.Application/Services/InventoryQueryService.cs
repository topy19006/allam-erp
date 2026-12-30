using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record InventoryRow(int ItemId, string Sku, string Name, string Warehouse, string Unit,
    decimal Qty, decimal AvgCost, decimal Value, decimal MinQty, string Status);

public sealed record InventorySummary(int ItemCount, decimal TotalValue, int BelowMinimum, DateOnly? LastUpdate);

public sealed record InventoryPage(IReadOnlyList<InventoryRow> Rows, int TotalCount, InventorySummary Summary);

/// <summary>
/// فلتر شاشة المخزون: البحث والمخزن والحالة + تصفية متقدمة على الرصيد
/// (<paramref name="MinQty"/>، <paramref name="MaxQty"/>) و«تحت الحد الأدنى بس».
/// </summary>
public sealed record InventoryFilter(string? Search, int? WarehouseId, string? Status, int Page, int PageSize,
    decimal? MinQty = null, decimal? MaxQty = null, bool BelowMinimumOnly = false);

/// <summary>Read model for the inventory screen: stock rows, summary figures and paging.</summary>
public sealed partial class InventoryQueryService
{
    private readonly IAppDbContext _db;

    public InventoryQueryService(IAppDbContext db) => _db = db;

    public async Task<InventoryPage> LoadAsync(InventoryFilter filter, CancellationToken cancellationToken = default)
    {
        // كل الفلترة والعدّ والجمع بيحصلوا في القاعدة، والصفحة بس اللي بتترجع.
        // قبل كده كان بيسحب كل صفوف الأرصدة (صنف × مخزن) للذاكرة ويعدّ ويجمع فيها،
        // فشاشة حركات المخزون كانت بتاخد ٣ ثواني على ١٥ ألف صنف و١٠٥ آلاف سطر رصيد.
        var query =
            from balance in _db.StockBalances
            join item in _db.Items on balance.ItemId equals item.Id
            join warehouse in _db.Warehouses on balance.WarehouseId equals warehouse.Id
            where !item.IsDeleted && !warehouse.IsDeleted
            select new
            {
                ItemId = item.Id,
                item.Sku,
                item.Name,
                Warehouse = warehouse.NameAr,
                WarehouseId = balance.WarehouseId,
                Unit = item.BaseUnit ?? "قطعة",
                balance.Qty,
                ItemAvgCost = item.AvgCost,
                WarehouseAvgCost = balance.AvgCost,
                item.MinQty
            };

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim();
            query = query.Where(x => x.Name.Contains(term) || x.Sku.Contains(term));
        }

        // الفلتر بمعرّف المخزن مش باسمه: مخزنين بنفس الاسم (فرعين مثلاً) كانوا بيرجعوا أرصدة بعض.
        if (filter.WarehouseId is > 0)
            query = query.Where(x => x.WarehouseId == filter.WarehouseId);

        // التصفية المتقدمة على الرصيد — في القاعدة مش في الذاكرة.
        if (filter.MinQty is decimal minQty) query = query.Where(x => x.Qty >= minQty);
        if (filter.MaxQty is decimal maxQty) query = query.Where(x => x.Qty <= maxQty);
        if (filter.BelowMinimumOnly) query = query.Where(x => x.MinQty > 0m && x.Qty < x.MinQty);

        // الحالة محسوبة من الرصيد والحد الأدنى — بنفس تعريف StatusOf بالظبط.
        if (!string.IsNullOrWhiteSpace(filter.Status))
        {
            query = filter.Status switch
            {
                "منعدم" => query.Where(x => x.Qty <= 0m),
                "منخفض" => query.Where(x => x.Qty > 0m && x.MinQty > 0m && x.Qty < x.MinQty),
                "متاح" => query.Where(x => x.Qty > 0m && !(x.MinQty > 0m && x.Qty < x.MinQty)),
                _ => query
            };
        }

        var totalCount = await query.CountAsync(cancellationToken);

        // الإجماليات على كل النتائج المفلترة — استعلامات تجميع في القاعدة، مش جمع في الذاكرة.
        var totalValue = await query
            .SumAsync(x => (decimal?)(x.Qty * (x.WarehouseAvgCost ?? x.ItemAvgCost)), cancellationToken);
        var notAvailable = await query
            .CountAsync(x => x.Qty <= 0m || (x.MinQty > 0m && x.Qty < x.MinQty), cancellationToken);

        var pageSize = filter.PageSize <= 0 ? 12 : filter.PageSize;
        var page = filter.Page <= 0 ? 1 : filter.Page;
        var pageRows = await query
            .OrderBy(x => x.Sku)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var mapped = pageRows.Select(x =>
        {
            // صف قديم من غير متوسط مخزن بيرجع لمتوسط الصنف — نفس قيمة ما قبل التغيير.
            var rowCost = x.WarehouseAvgCost ?? x.ItemAvgCost;
            return new InventoryRow(x.ItemId, x.Sku, x.Name, x.Warehouse, x.Unit,
                x.Qty, rowCost, RoundingPolicy.Money(x.Qty * rowCost), x.MinQty, StatusOf(x.Qty, x.MinQty));
        }).ToList();

        // «آخر حركة» في الشاشة معناها آخر حركة مخزون فعلية، مش آخر مرة اتكتب فيها سطر رصيد:
        // الرصيد بيتكتب عند التهيئة/الاستيراد كمان، فالكارت كان بيقول «آخر حركة ٢٧/١٢» وقايمة الحركات فاضية.
        // بنحسبها كاستعلام فرعي على نفس الفلتر بدل ما نسحب كل معرّفات الأصناف للذاكرة.
        // من غير أي فلتر، «آخر حركة» هي آخر حركة في القاعدة كلها — استعلام واحد على الفهرس
        // بدل استعلام فرعي على كل أصناف الفلتر. الفلتر لو موجود بنحسبها على الأصناف المفلترة بس.
        var hasFilter = !string.IsNullOrWhiteSpace(filter.Search) || filter.WarehouseId is > 0
            || !string.IsNullOrWhiteSpace(filter.Status) || filter.MinQty is not null
            || filter.MaxQty is not null || filter.BelowMinimumOnly;
        DateTime? lastMovementUtc;
        if (!hasFilter)
        {
            lastMovementUtc = await _db.StockMovements.AsNoTracking()
                .MaxAsync(m => (DateTime?)m.CreatedAt, cancellationToken);
        }
        else
        {
            var filteredItemIds = query.Select(x => x.ItemId).Distinct();
            var movementQuery = _db.StockMovements.AsNoTracking().Where(m => filteredItemIds.Contains(m.ItemId));
            if (filter.WarehouseId is > 0)
                movementQuery = movementQuery.Where(m => m.WarehouseId == filter.WarehouseId);
            lastMovementUtc = await movementQuery.MaxAsync(m => (DateTime?)m.CreatedAt, cancellationToken);
        }

        // الحركة متسجلة UTC، والتاريخ المعروض يوم محلي.
        var lastMovement = lastMovementUtc is { Year: >= 2000 } utc
            ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc),
                TimeZoneInfo.Local))
            : (DateOnly?)null;
        var summary = new InventorySummary(totalCount, RoundingPolicy.Money(totalValue ?? 0m),
            notAvailable, lastMovement);

        return new InventoryPage(mapped, totalCount, summary);
    }

    /// <summary>قائمة المخازن لفلتر الشاشة — كل المخازن غير المحذوفة.</summary>
    public async Task<IReadOnlyList<(int Id, string Name)>> WarehousesAsync(CancellationToken cancellationToken = default)
    {
        var rows = await _db.Warehouses.AsNoTracking().Where(w => !w.IsDeleted)
            .OrderBy(w => w.NameAr)
            .Select(w => new { w.Id, w.NameAr })
            .ToListAsync(cancellationToken);

        return rows.Select(r => (r.Id, r.NameAr)).ToList();
    }

    private static string StatusOf(decimal qty, decimal minQty) =>
        qty <= 0 ? "منعدم" : minQty > 0 && qty < minQty ? "منخفض" : "متاح";
}
