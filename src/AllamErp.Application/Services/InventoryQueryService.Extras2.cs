using AllamErp.Shared;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>سطر حركة في كشف تكلفة الصنف: الكمية الداخلة وتكلفتها والرصيد والمتوسط بعد الحركة.</summary>
public sealed record ItemCostTimelineRow(DateTime At, string MovementType, string TypeLabel, decimal InQty,
    decimal InUnitCost, decimal OutQty, decimal BalanceQty, decimal AvgCostAfter, decimal ValueAfter);

/// <summary>سطر حركة صنف بفترة ومخزن.</summary>
public sealed record ItemMovementRow(DateTime At, int ItemId, string Sku, string Name, string Warehouse,
    string MovementType, string TypeLabel, decimal InQty, decimal OutQty, decimal UnitCost, decimal Value);

/// <summary>عمر المخزون: كام يوم بقاله من غير صرف، وقيمته.</summary>
public sealed record StockAgingRow(string Sku, string Name, string Warehouse, decimal Qty, decimal Value,
    int DaysSinceLastIssue, string Bucket);

/// <summary>صنف تحت الحد الأدنى: المتاح ومعدل الصرف اليومي وكام يوم يكفي.</summary>
public sealed record CoverRow(int ItemId, string Sku, string Name, decimal Available, decimal MinQty,
    decimal DailyIssue, int DaysOfCover, bool NeedsReorder);

/// <summary>
/// تقارير المخزون المطلوبة (بند ١٠٨) وكشف تكلفة الصنف سطر بسطر (بند ١٠٥).
/// </summary>
public sealed partial class InventoryQueryService
{
    /// <summary>
    /// كشف تكلفة الصنف: كل حركة بتظهر بالكمية الداخلة وتكلفتها والرصيد الجديد
    /// ومتوسط التكلفة بعد الحركة — مش رقم نهائي بس.
    /// </summary>
    public async Task<IReadOnlyList<ItemCostTimelineRow>> ItemCostTimelineAsync(int itemId, int? warehouseId = null,
        CancellationToken cancellationToken = default)
    {
        var movements = await _db.StockMovements.AsNoTracking()
            .Where(m => m.ItemId == itemId && (warehouseId == null || m.WarehouseId == warehouseId))
            .OrderBy(m => m.CreatedAt).ThenBy(m => m.Id)
            .Select(m => new { m.CreatedAt, m.MovementType, m.Qty, m.UnitCost, m.TotalCost })
            .ToListAsync(cancellationToken);

        var rows = new List<ItemCostTimelineRow>();
        var balance = 0m;
        var average = 0m;

        foreach (var movement in movements)
        {
            var inQty = movement.Qty > 0m ? movement.Qty : 0m;
            var outQty = movement.Qty < 0m ? -movement.Qty : 0m;

            if (inQty > 0m)
            {
                average = Domain.Calculators.WacCalculator.NewAverage(balance, average, inQty, movement.UnitCost);
                balance = RoundingPolicy.Quantity(balance + inQty);
            }
            else
            {
                balance = RoundingPolicy.Quantity(balance - outQty);
            }

            rows.Add(new ItemCostTimelineRow(movement.CreatedAt, movement.MovementType,
                MovementLabel(movement.MovementType), RoundingPolicy.Quantity(inQty), movement.UnitCost,
                RoundingPolicy.Quantity(outQty), balance, RoundingPolicy.Money(average),
                RoundingPolicy.Money(balance * average)));
        }

        return rows;
    }

    /// <summary>حركة صنف بفترة ومخزن: الوارد والمنصرف والتكلفة لكل حركة.</summary>
    public async Task<IReadOnlyList<ItemMovementRow>> ItemMovementAsync(DateOnly fromDate, DateOnly toDate,
        int? itemId = null, int? warehouseId = null, CancellationToken cancellationToken = default)
    {
        var start = LocalDayRange.StartUtc(fromDate);
        var end = LocalDayRange.StartUtc(toDate.AddDays(1));

        var query = from movement in _db.StockMovements.AsNoTracking()
                    join item in _db.Items.AsNoTracking() on movement.ItemId equals item.Id
                    join warehouse in _db.Warehouses.AsNoTracking() on movement.WarehouseId equals warehouse.Id
                    where movement.CreatedAt >= start && movement.CreatedAt < end
                    where itemId == null || movement.ItemId == itemId
                    where warehouseId == null || movement.WarehouseId == warehouseId
                    orderby movement.CreatedAt descending, movement.Id descending
                    select new
                    {
                        movement.CreatedAt, movement.ItemId, item.Sku, item.Name, Warehouse = warehouse.NameAr,
                        movement.MovementType, movement.Qty, movement.UnitCost, movement.TotalCost
                    };

        var rows = await query.Take(5000).ToListAsync(cancellationToken);
        return rows.Select(row => new ItemMovementRow(row.CreatedAt, row.ItemId, row.Sku, row.Name, row.Warehouse,
            row.MovementType, MovementLabel(row.MovementType),
            row.Qty > 0m ? row.Qty : 0m, row.Qty < 0m ? -row.Qty : 0m, row.UnitCost, row.TotalCost)).ToList();
    }

    /// <summary>
    /// أعمار المخزون: كل رصيد وكام يوم بقاله من غير صرف (من آخر حركة صرف)،
    /// مقسّم لأعمار ٣٠ / ٦٠ / ٩٠ / أكثر.
    /// </summary>
    public async Task<IReadOnlyList<StockAgingRow>> StockAgingAsync(CancellationToken cancellationToken = default)
    {
        // «النهاردة» يوم محلي، والحركة متسجلة UTC — الاتنين لازم يتحوّلوا لنفس المرجع
        // وإلا كل صنف بيطلع يوم زيادة كل ليلة بين ١٢ و٢ الصبح.
        var today = _clock.Today;
        var balances = await (
            from balance in _db.StockBalances.AsNoTracking()
            join item in _db.Items.AsNoTracking() on balance.ItemId equals item.Id
            join warehouse in _db.Warehouses.AsNoTracking() on balance.WarehouseId equals warehouse.Id
            where balance.Qty > 0m && !item.IsDeleted
            select new { item.Sku, item.Name, Warehouse = warehouse.NameAr, balance.Qty, ItemAvgCost = item.AvgCost, WarehouseAvgCost = balance.AvgCost, balance.ItemId })
            .ToListAsync(cancellationToken);

        var lastIssues = await _db.StockMovements.AsNoTracking()
            .Where(m => m.Qty < 0m)
            .GroupBy(m => m.ItemId)
            .Select(g => new { ItemId = g.Key, LastAt = g.Max(m => m.CreatedAt) })
            .ToListAsync(cancellationToken);

        return balances.Select(row =>
        {
            var last = lastIssues.FirstOrDefault(i => i.ItemId == row.ItemId)?.LastAt;
            var lastLocal = last is null
                ? (DateOnly?)null
                : DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(
                    DateTime.SpecifyKind(last.Value, DateTimeKind.Utc), TimeZoneInfo.Local));
            var days = lastLocal is null ? 999 : Math.Max(0, today.DayNumber - lastLocal.Value.DayNumber);
            // ٩٩٩ = مفيش حركة صرف مسجلة للصنف، فالشريحة بتقول «ماصرفش» بدل «أكثر من 90»
            var bucket = days >= 999 ? "ماصرفش" : days <= 30 ? "0-30" : days <= 60 ? "31-60" : days <= 90 ? "61-90" : "أكثر من 90";
            return new StockAgingRow(row.Sku, row.Name, row.Warehouse, row.Qty,
                RoundingPolicy.Money(row.Qty * (row.WarehouseAvgCost ?? row.ItemAvgCost)), days, bucket);
        }).OrderByDescending(row => row.DaysSinceLastIssue).ToList();
    }

    /// <summary>
    /// قيمة المخزون الراكد مقسّمة بالمخزن.
    /// <para>
    /// نفس تعريف <see cref="DeadAndFastAsync"/> بالحرف: آخر **حركة** (استلام أو صرف) أقدم من
    /// المدة. قبل كده كان مبني على StockAging اللي بيقيس آخر **صرف**، فشاشة الراكد وشاشة
    /// أعمار المخزون كانوا يعرضوا صنف واحد بقيمتين مختلفتين. أعمار المخزون بتسأل سؤال تاني
    /// («بقاله قد إيه مبيتصرفش») وده يخصها؛ الركود بيسأل «مفيش عليه أي حركة».
    /// </para>
    /// </summary>
    public async Task<IReadOnlyList<(string Warehouse, decimal Value, int Items)>> DeadStockValueAsync(int days,
        CancellationToken cancellationToken = default)
    {
        var since = DateTime.UtcNow.AddDays(-Math.Abs(days));
        var lastByItem = await LastMovementByItemAsync(cancellationToken);

        var balances = await (
            from balance in _db.StockBalances.AsNoTracking()
            join item in _db.Items.AsNoTracking() on balance.ItemId equals item.Id
            join warehouse in _db.Warehouses.AsNoTracking() on balance.WarehouseId equals warehouse.Id
            where balance.Qty > 0m && !item.IsDeleted
            select new
            {
                balance.ItemId, Warehouse = warehouse.NameAr, balance.Qty,
                ItemAvgCost = item.AvgCost, WarehouseAvgCost = balance.AvgCost
            }).ToListAsync(cancellationToken);

        return balances
            .Where(row => !lastByItem.TryGetValue(row.ItemId, out var at) || at < since)
            .GroupBy(row => row.Warehouse)
            .Select(g => (g.Key,
                RoundingPolicy.Money(g.Sum(r => r.Qty * (r.WarehouseAvgCost ?? r.ItemAvgCost))), g.Count()))
            .OrderByDescending(row => row.Item2)
            .ToList();
    }

    /// <summary>
    /// آخر حركة لكل صنف — **أي حركة** (استلام أو صرف). التعريف الوحيد للركود:
    /// <see cref="DeadAndFastAsync"/> و<see cref="DeadStockValueAsync"/> بيقروا من هنا،
    /// فمستحيل يختلفوا.
    /// <para>
    /// مفيش fallback على StockBalance.UpdatedAt: الصنف اللي رصيده اتكتب من غير حركة (استيراد
    /// رصيد افتتاحي) مالوش تاريخ حركة أصلًا، فبيتعلّم «لم يتحرك أبدًا» — وده وصفه الصح، بدل
    /// ما نخترع له تاريخ من سطر رصيد اتكتب مرة في الاستيراد.
    /// </para>
    /// </summary>
    private async Task<Dictionary<int, DateTime>> LastMovementByItemAsync(CancellationToken cancellationToken)
    {
        var movements = await _db.StockMovements.AsNoTracking()
            .GroupBy(m => m.ItemId)
            .Select(g => new { ItemId = g.Key, Last = g.Max(m => m.CreatedAt) })
            .ToListAsync(cancellationToken);
        return movements.ToDictionary(row => row.ItemId, row => row.Last);
    }

    /// <summary>
    /// أصناف تحت الحد الأدنى بكمية تكفي كام يوم حسب معدل الصرف الفعلي لآخر ٩٠ يوم.
    /// </summary>
    public async Task<IReadOnlyList<CoverRow>> BelowMinCoverageAsync(int lookbackDays = 90,
        CancellationToken cancellationToken = default)
    {
        var since = DateTime.UtcNow.AddDays(-lookbackDays);
        var items = await _db.Items.AsNoTracking()
            .Where(i => !i.IsDeleted && i.IsActive)
            .Select(i => new { i.Id, i.Sku, i.Name, i.MinQty })
            .ToListAsync(cancellationToken);

        var balances = await _db.StockBalances.AsNoTracking()
            .Select(b => new { b.ItemId, b.Qty }).ToListAsync(cancellationToken);
        var reservations = await _db.StockReservations.AsNoTracking().Where(r => r.Status == "held")
            .Select(r => new { r.ItemId, r.Qty }).ToListAsync(cancellationToken);
        var issued = await _db.StockMovements.AsNoTracking()
            .Where(m => m.Qty < 0m && m.CreatedAt >= since)
            .GroupBy(m => m.ItemId)
            .Select(g => new { ItemId = g.Key, Qty = g.Sum(m => -m.Qty) })
            .ToListAsync(cancellationToken);

        var rows = new List<CoverRow>();
        foreach (var item in items)
        {
            var onHand = balances.Where(b => b.ItemId == item.Id).Sum(b => b.Qty);
            var reserved = reservations.Where(r => r.ItemId == item.Id).Sum(r => r.Qty);
            var available = RoundingPolicy.Quantity(onHand - reserved);
            if (item.MinQty <= 0m && available > 0m) continue;

            var daily = RoundingPolicy.Quantity(issued.FirstOrDefault(i => i.ItemId == item.Id)?.Qty ?? 0m)
                        / Math.Max(1, lookbackDays);
            var cover = daily <= 0m ? (available > 0m ? 999 : 0) : (int)Math.Floor((double)(available / daily));

            if (available > item.MinQty && cover > 30) continue;

            rows.Add(new CoverRow(item.Id, item.Sku, item.Name, available, item.MinQty,
                RoundingPolicy.Quantity(daily), cover, available <= item.MinQty));
        }

        return rows.OrderBy(row => row.DaysOfCover).ToList();
    }

    private static string MovementLabel(string type) => type switch
    {
        "in" => "وارد",
        "issue" => "صرف",
        "issue_cancel" => "إلغاء صرف",
        "return" => "إرجاع",
        "adjustment" => "تسوية",
        "transfer_out" => "تحويل صادر",
        "transfer_in" => "تحويل وارد",
        "transfer_return" => "رجوع تحويل",
        _ => type
    };
}
