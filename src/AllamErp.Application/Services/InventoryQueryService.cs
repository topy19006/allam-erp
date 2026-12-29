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
                item.MinQty,
                balance.UpdatedAt
            };

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim();
            query = query.Where(x => x.Name.Contains(term) || x.Sku.Contains(term));
        }

        // الفلتر بمعرّف المخزن مش باسمه: مخزنين بنفس الاسم (فرعين مثلاً) كانوا بيرجعوا أرصدة بعض،
        // فالشاشة كانت بتعرض أصناف مخزن تاني على إنها أصناف المخزن المختار.
        if (filter.WarehouseId is > 0)
            query = query.Where(x => x.WarehouseId == filter.WarehouseId);

        var rows = await query.OrderBy(x => x.Sku).ToListAsync(cancellationToken);

        var mapped = rows.Select(x =>
        {
            // صف قديم من غير متوسط مخزن بيرجع لمتوسط الصنف — نفس قيمة ما قبل التغيير.
            var rowCost = x.WarehouseAvgCost ?? x.ItemAvgCost;
            return new InventoryRow(x.ItemId, x.Sku, x.Name, x.Warehouse, x.Unit,
                x.Qty, rowCost, RoundingPolicy.Money(x.Qty * rowCost), x.MinQty, StatusOf(x.Qty, x.MinQty));
        }).ToList();

        if (!string.IsNullOrWhiteSpace(filter.Status))
        {
            mapped = mapped.Where(r => r.Status == filter.Status).ToList();
        }

        // التصفية المتقدمة: مدى الرصيد، أو اللي تحت الحد الأدنى بس.
        if (filter.MinQty is decimal minQty) mapped = mapped.Where(r => r.Qty >= minQty).ToList();
        if (filter.MaxQty is decimal maxQty) mapped = mapped.Where(r => r.Qty <= maxQty).ToList();
        if (filter.BelowMinimumOnly) mapped = mapped.Where(r => r.MinQty > 0m && r.Qty < r.MinQty).ToList();

        var pageSize = filter.PageSize <= 0 ? 12 : filter.PageSize;
        var page = filter.Page <= 0 ? 1 : filter.Page;
        var pageRows = mapped.Skip((page - 1) * pageSize).Take(pageSize).ToList();

        // «آخر حركة» في الشاشة معناها آخر حركة مخزون فعلية، مش آخر مرة اتكتب فيها سطر رصيد:
        // الرصيد بيتكتب عند التهيئة/الاستيراد كمان، فالكارت كان بيقول «آخر حركة ٢٧/١٢» وقايمة الحركات فاضية.
        var itemIds = rows.Select(x => x.ItemId).Distinct().ToList();
        DateTime? lastMovementUtc = null;
        if (itemIds.Count > 0)
        {
            var movementQuery = _db.StockMovements.AsNoTracking().Where(m => itemIds.Contains(m.ItemId));
            if (filter.WarehouseId is > 0)
                movementQuery = movementQuery.Where(m => m.WarehouseId == filter.WarehouseId);
            lastMovementUtc = await movementQuery.OrderByDescending(m => m.CreatedAt)
                .Select(m => (DateTime?)m.CreatedAt).FirstOrDefaultAsync(cancellationToken);
        }

        // الحركة متسجلة UTC، والتاريخ المعروض يوم محلي.
        var lastMovement = lastMovementUtc is { Year: >= 2000 } utc
            ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc),
                TimeZoneInfo.Local))
            : (DateOnly?)null;
        var summary = new InventorySummary(mapped.Count, mapped.Sum(r => r.Value),
            mapped.Count(r => r.Status != "متاح"), lastMovement);

        return new InventoryPage(pageRows, mapped.Count, summary);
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
