using AllamErp.Shared;
using AllamErp.Application.Security;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record InventoryRow(int ItemId, string Sku, string Name, string Warehouse, string Unit,
    decimal Qty, decimal AvgCost, decimal Value, decimal MinQty, string Status);

/// <summary>
/// إجماليات شاشة المخزون. <paramref name="NoMinimumCount"/> أصناف محدش سجّل لها حد أدنى —
/// <c>null</c> معناها «مش محسوبة» (شاشة مش طالبة الإجماليات)، مش صفر.
/// </summary>
public sealed record InventorySummary(int ItemCount, decimal TotalValue, int BelowMinimum, DateOnly? LastUpdate,
    int? NoMinimumCount = null);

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

    private readonly IClock _clock;

    // الساعة محقونة: تقارير الأعمار والصلاحية بتقارن بتاريخ «النهاردة»، ولما كانت بتقرا
    // ساعة الجهاز كانت الأرقام بتتغيّر لوحدها مع الوقت وأي تيست بتاريخ ثابت بيفشل بعدين.
    public InventoryQueryService(IAppDbContext db, IClock clock, WarehouseScopeService? scope = null)
    {
        _db = db;
        _clock = clock;
        _scope = scope;
    }

    /// <summary>
    /// نطاق المستخدم من المخازن (Security.UserWarehouses). لما يكون null بنعرض كل حاجة —
    /// نفس اللي بيتنفّذ في العمليات، عشان القايمة ماتعرضش مخزن العملية هترفضه.
    /// </summary>
    private readonly WarehouseScopeService? _scope;

    /// <param name="withSummary">
    /// الإجماليات (عدد/قيمة/تحت الحد + آخر حركة) بتتجاهل لما الشاشة مش محتاجاها: كل استعلام تجميع
    /// بيلف على كل النتائج المفلترة، واللي عايز الصفوف بس (زي تقرير الراكد) مالوش لازمة يدفع تمنها.
    /// </param>
    public async Task<InventoryPage> LoadAsync(InventoryFilter filter, CancellationToken cancellationToken = default,
        bool withSummary = true)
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
        if (filter.MinQty is decimal minQty) query = query.Where(x => x.Qty - minQty >= 0m);
        if (filter.MaxQty is decimal maxQty) query = query.Where(x => x.Qty - maxQty <= 0m);
        if (filter.BelowMinimumOnly) query = query.Where(x => x.MinQty > 0m && x.Qty <= x.MinQty);

        // الحالة محسوبة من الرصيد والحد الأدنى — بنفس تعريف StatusOf بالظبط.
        if (!string.IsNullOrWhiteSpace(filter.Status))
        {
            query = filter.Status switch
            {
                // الأسماء القديمة («منعدم») بتفضل مقبولة عشان أي فلتر محفوظ عند المستخدم مايبوظش.
                "منعدم" or ItemStockStatus.OutOfStockLabel => query.Where(x => x.Qty <= 0m),
                ItemStockStatus.LowLabel => query.Where(x => x.Qty > 0m && x.MinQty > 0m && x.Qty <= x.MinQty),
                ItemStockStatus.NoMinimumLabel => query.Where(x => x.Qty > 0m && x.MinQty <= 0m),
                ItemStockStatus.AvailableLabel => query.Where(x => x.Qty > 0m && x.MinQty > 0m && x.Qty > x.MinQty),
                _ => query
            };
        }

        // الصفحة الأول (أرخص استعلام)، وبعدها الإجماليات لو الشاشة طالبةها.
        var totalCount = withSummary ? await query.CountAsync(cancellationToken) : 0;

        // الإجماليات على كل النتائج المفلترة — تجميع في القاعدة.
        // جمع decimal مباشرة على SQLite بيخلي EF يحوّل كل صف في العميل (قياس: ٦٠٣ms على
        // ١٤٠ ألف صف). الضرب بـdouble جوه القاعدة بيرجع نفس الرقم في ١٦ms، والقيمة النهائية
        // بتترجع decimal مقرّبة لأربع خانات (نفس دقة عمود الفلوس في الموديل).
        // معامل التخزين بيتحدد من الـprovider: ÷١٠^٤ على SQLite، و١ على SQL Server.
        // القسمة الثابتة كانت بتخلي قيمة المخزون صفر على SQL Server (شوف MoneySumScale).
        var moneyScale = MoneySumScale.For(_db);
        var totalValue = withSummary
            ? RoundingPolicy.Money((decimal)await query
                .Select(x => ((double)x.Qty / moneyScale) *
                             ((double)(x.WarehouseAvgCost ?? x.ItemAvgCost) / moneyScale))
                .SumAsync(cancellationToken))
            : 0m;
        var notAvailable = withSummary
            ? await query.CountAsync(x => x.Qty <= 0m || (x.MinQty > 0m && x.Qty <= x.MinQty), cancellationToken)
            : 0;
        // «مفيش حد أدنى متسجل» مش «فوق الحد»: الرقم ده بيتعرض جنب اللي فوقه عشان
        // «0 تحت الحد» ما تتقريش «المخزون كله تمام» وهي فعلاً «مفيش مقياس».
        int? noMinimum = withSummary
            ? await query.CountAsync(x => x.MinQty <= 0m, cancellationToken)
            : null;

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
        DateTime? lastMovementUtc = null;
        if (!withSummary)
        {
            // الشاشة مش طالبة الإجماليات — مفيش داعي نلف على الحركات عشان تاريخ.
        }
        else if (!hasFilter)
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
        // «عدد الأصناف» = أصناف مميزة، مش صفوف أرصدة. الاستعلام بيبدأ من (صنف × مخزن)،
        // فـCount(*) كان بيعدّ الصنف الواحد مرة لكل مخزن، والصنف اللي مالوش صف رصيد
        // ما كانش بيتعدّ خالص — رقم غلط بيتعرض باسم «عدد الأصناف».
        var distinctItems = withSummary
            ? await query.Select(x => x.ItemId).Distinct().CountAsync(cancellationToken)
            : mapped.Select(r => r.ItemId).Distinct().Count();

        var summary = new InventorySummary(distinctItems,
            RoundingPolicy.Money(totalValue), notAvailable, lastMovement, noMinimum);

        return new InventoryPage(mapped, withSummary ? totalCount : mapped.Count, summary);
    }

    /// <summary>قائمة المخازن لفلتر الشاشة — كل المخازن غير المحذوفة.</summary>
    public async Task<IReadOnlyList<(int Id, string Name)>> WarehousesAsync(CancellationToken cancellationToken = default)
    {
        var allowed = _scope is null ? null : await _scope.AllowedAsync(cancellationToken);
        var rows = await _db.Warehouses.AsNoTracking()
            .Where(w => !w.IsDeleted && (allowed == null || allowed.Contains(w.Id)))
            .OrderBy(w => w.Code)
            .Select(w => new { w.Id, w.NameAr })
            .ToListAsync(cancellationToken);

        return rows.Select(r => (r.Id, r.NameAr)).ToList();
    }

    /// <summary>حالة الصنف من التعريف الواحد — مش قاعدة تانية خاصة بالشاشة دي.</summary>
    private static string StatusOf(decimal qty, decimal minQty) => ItemStockStatus.Label(qty, minQty);
}
