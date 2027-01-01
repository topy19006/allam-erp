using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record ItemCardHeader(int ItemId, string Sku, string Name, string Unit, decimal Qty, decimal AvgCost,
    decimal Value, decimal MinQty, string? MaterialKind);

public sealed record ItemCardMovement(DateTime At, string TypeLabel, decimal InQty, decimal OutQty, decimal Balance,
    decimal UnitCost, string Reference);

public sealed record ItemCardData(ItemCardHeader Header, IReadOnlyList<ItemCardMovement> Movements,
    decimal? LastPurchasePrice, DateOnly? LastPurchaseDate, string? LastSupplier);

public sealed record ReorderRow(int ItemId, string Sku, string Name, decimal Qty, decimal MinQty, decimal SuggestedQty,
    string? Supplier, decimal LastPrice);

public sealed record ValuationRow(string Sku, string Name, decimal Qty, decimal AvgCost, decimal Value,
    decimal? LastPrice, decimal? Difference, decimal? DifferencePct);

public sealed record DeadStockRow(string Sku, string Name, decimal Qty, decimal Value, DateOnly? LastMovement, int DaysIdle);

public sealed record FastMoverRow(string Sku, string Name, decimal QtyOut, decimal ValueOut);

public sealed record BatchExpiryRow(int BatchId, string Sku, string Name, string LotNo, DateOnly? ExpiryDate,
    decimal QtyRemaining, decimal UnitCost, int DaysLeft, string Status);

/// <summary>
/// تقارير المخزون: كارت الصنف وحركته، الأصناف الناقصة، التقييم مقابل آخر شراء، الراكد، وصلاحية الشحنات.
/// كل الحسابات بعد القراءة من القاعدة، عشان SQLite مايحسبش أرقام عشرية على السيرفر.
/// </summary>
public sealed partial class InventoryQueryService
{
    private static readonly Dictionary<string, string> MovementLabels = new(StringComparer.Ordinal)
    {
        ["in"] = "استلام",
        ["issue"] = "صرف",
        ["issue_cancel"] = "إلغاء صرف",
        ["adjustment"] = "تسوية جرد",
        ["transfer_in"] = "تحويل وارد",
        ["transfer_out"] = "تحويل صادر",
        ["supplier_return"] = "مرتجع للمورد",
        ["custody_out"] = "عهدة ورشة",
        ["custody_return"] = "إرجاع عهدة",
        ["custody_consume"] = "استهلاك عهدة"
    };

    /// <summary>Everything that happened to one item, with the running balance after each movement.</summary>
    public async Task<ItemCardData?> ItemCardAsync(int itemId, CancellationToken cancellationToken = default)
    {
        var item = await _db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Id == itemId, cancellationToken);
        if (item is null) return null;

        var qty = await _db.StockBalances.AsNoTracking().Where(b => b.ItemId == itemId)
            .Select(b => (decimal?)b.Qty).ToListAsync(cancellationToken);
        var onHand = qty.Sum(q => q ?? 0m);

        var movements = await _db.StockMovements.AsNoTracking().Where(m => m.ItemId == itemId)
            .OrderBy(m => m.CreatedAt).ThenBy(m => m.Id).ToListAsync(cancellationToken);

        var rows = new List<ItemCardMovement>();
        var running = 0m;
        foreach (var movement in movements)
        {
            // استهلاك العهدة مش بيصرف من المخزن تاني — الخامة خرجت وقت إنشاء العهدة،
            // فالسطر بيتعرض بقيمته من غير ما ينزل بالرصيد الجاري (كان الرصيد يقل مرتين).
            var affectsStock = movement.MovementType != "custody_consume";
            if (affectsStock) running += movement.Qty;
            rows.Add(new ItemCardMovement(movement.CreatedAt, Label(movement.MovementType),
                movement.Qty > 0m ? movement.Qty : 0m,
                movement.Qty < 0m && affectsStock ? -movement.Qty : 0m,
                RoundingPolicy.Quantity(running), movement.UnitCost,
                string.IsNullOrWhiteSpace(movement.ReferenceType) ? "—" : movement.ReferenceType!));
        }

        var purchases = await (
            from line in _db.GoodsReceiptLines.AsNoTracking()
            join receipt in _db.GoodsReceipts.AsNoTracking() on line.ReceiptId equals receipt.Id
            join supplier in _db.Suppliers.AsNoTracking() on receipt.SupplierId equals supplier.Id
            where line.ItemId == itemId && line.AcceptedQty > 0m
            orderby receipt.ReceiptDate descending, receipt.Id descending
            select new { receipt.ReceiptDate, line.UnitPrice, Supplier = supplier.Name }).ToListAsync(cancellationToken);

        var last = purchases.FirstOrDefault();
        var header = new ItemCardHeader(item.Id, item.Sku, item.Name, item.BaseUnit ?? "قطعة", RoundingPolicy.Quantity(onHand),
            item.AvgCost, RoundingPolicy.Money(onHand * item.AvgCost), item.MinQty, item.MaterialKind);

        return new ItemCardData(header, rows, last?.UnitPrice, last?.ReceiptDate, last?.Supplier);
    }

    /// <summary>Items at or below their minimum, with the quantity that brings them back to twice the minimum.</summary>
    public async Task<IReadOnlyList<ReorderRow>> ReorderSuggestionsAsync(CancellationToken cancellationToken = default)
    {
        var items = await _db.Items.AsNoTracking().Where(i => !i.IsDeleted && i.IsActive && i.MinQty > 0m)
            .Select(i => new { i.Id, i.Sku, i.Name, i.MinQty, i.AvgCost }).ToListAsync(cancellationToken);

        // الرصيد بيتجمع في القاعدة مرة واحدة لكل صنف، بدل ما يتلف لف على كل صفوف الأرصدة لكل صنف.
        var balances = await _db.StockBalances.AsNoTracking()
            .GroupBy(b => b.ItemId)
            .Select(g => new { ItemId = g.Key, Qty = g.Sum(x => x.Qty) })
            .ToListAsync(cancellationToken);
        var onHandByItem = balances.ToDictionary(b => b.ItemId, b => b.Qty);

        // الأصناف اللي فعلاً تحت الحد الأدنى بس — دول اللي محتاجين آخر شراء، مش كل الأصناف.
        var candidates = items.Where(i => onHandByItem.GetValueOrDefault(i.Id) < i.MinQty).ToList();
        var candidateIds = candidates.Select(c => c.Id).ToList();

        var lastPurchases = candidateIds.Count == 0
            ? new List<(int ItemId, decimal UnitPrice, string Supplier, DateOnly OrderDate, int PoId)>()
            : (await (
                from line in _db.PurchaseOrderLines.AsNoTracking()
                join po in _db.PurchaseOrders.AsNoTracking() on line.PoId equals po.Id
                join supplier in _db.Suppliers.AsNoTracking() on po.SupplierId equals supplier.Id
                where !po.IsDeleted && po.Status != "cancelled" && candidateIds.Contains(line.ItemId)
                select new { line.ItemId, line.UnitPrice, Supplier = supplier.Name, po.OrderDate, PoId = po.Id })
                .ToListAsync(cancellationToken))
              .Select(x => (x.ItemId, x.UnitPrice, x.Supplier, x.OrderDate, x.PoId)).ToList();

        // آخر شراء لكل صنف: الأحدث بتاريخ الأمر وبعده الأحدث بالمعرّف.
        var lastByItem = lastPurchases
            .GroupBy(p => p.ItemId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(p => p.OrderDate).ThenByDescending(p => p.PoId).First());

        var rows = new List<ReorderRow>();
        foreach (var item in candidates)
        {
            var onHand = onHandByItem.GetValueOrDefault(item.Id);
            var suggested = RoundingPolicy.Quantity(item.MinQty * 2m - onHand);
            lastByItem.TryGetValue(item.Id, out var last);
            rows.Add(new ReorderRow(item.Id, item.Sku, item.Name, RoundingPolicy.Quantity(onHand), item.MinQty,
                suggested, lastByItem.ContainsKey(item.Id) ? last.Supplier : null,
                lastByItem.ContainsKey(item.Id) ? last.UnitPrice : item.AvgCost));
        }

        return rows.OrderBy(r => r.Qty - r.MinQty).ToList();
    }

    /// <summary>Book value at weighted average against the last price actually paid.</summary>
    public async Task<IReadOnlyList<ValuationRow>> ValuationVsLastPurchaseAsync(
        CancellationToken cancellationToken = default)
    {
        // التقييم بيقرا كل الأرصدة مباشرة: قبل كده كان بياخد صفحة واحدة بحد ٥٠٠٠ سطر،
        // فأي شركة عندها أكتر من كده كان التقرير بيطلع ناقص من غير ما حد يعرف.
        var balances = await (
            from balance in _db.StockBalances.AsNoTracking()
            join item in _db.Items.AsNoTracking() on balance.ItemId equals item.Id
            join warehouse in _db.Warehouses.AsNoTracking() on balance.WarehouseId equals warehouse.Id
            where balance.Qty != 0m && !item.IsDeleted && !warehouse.IsDeleted
            select new
            {
                item.Id, item.Sku, item.Name, Unit = item.BaseUnit ?? "قطعة",
                balance.Qty, ItemAvgCost = item.AvgCost, WarehouseAvgCost = balance.AvgCost, balance.WarehouseId
            }).ToListAsync(cancellationToken);

        var purchases = await (
            from line in _db.GoodsReceiptLines.AsNoTracking()
            join receipt in _db.GoodsReceipts.AsNoTracking() on line.ReceiptId equals receipt.Id
            where line.AcceptedQty > 0m
            orderby receipt.ReceiptDate descending, receipt.Id descending
            select new { line.ItemId, line.UnitPrice }).ToListAsync(cancellationToken);

        return balances.Select(row =>
        {
            // نفس مصدر قيمة المخزون في كل الشاشات: تكلفة المخزن أولًا وإلا متوسط الصنف.
            var unitCost = row.WarehouseAvgCost ?? row.ItemAvgCost;
            var last = purchases.FirstOrDefault(p => p.ItemId == row.Id)?.UnitPrice;
            var difference = last is null ? (decimal?)null : RoundingPolicy.Money(last.Value - unitCost);
            var percent = last is null || unitCost <= 0m
                ? (decimal?)null
                : RoundingPolicy.Percent((last.Value - unitCost) / unitCost * 100m);
            return new ValuationRow(row.Sku, row.Name, RoundingPolicy.Quantity(row.Qty), unitCost,
                RoundingPolicy.Money(row.Qty * unitCost), last, difference, percent);
        }).OrderBy(r => r.Sku, StringComparer.Ordinal).ToList();
    }

    /// <summary>Items with no movement for the given number of days, and the fastest movers of the same window.</summary>
    public async Task<(IReadOnlyList<DeadStockRow> Dead, IReadOnlyList<FastMoverRow> Fast)> DeadAndFastAsync(
        int days, CancellationToken cancellationToken = default)
    {
        var since = DateTime.UtcNow.AddDays(-Math.Abs(days));
        // الصفوف بس — الإجماليات مش مستخدمة هنا، وحسابها بيلف على كل النتائج.
        var rows = await LoadAsync(new InventoryFilter(null, null, null, 1, 5000), cancellationToken, withSummary: false);

        // آخر حركة لكل صنف: تجميع في القاعدة. قبل كده كان بيسحب ٤٠٠ ألف حركة للذاكرة
        // ويدوّر على كل صنف فيهم بلفة كاملة (١٥ ألف صنف × ٤٠٠ ألف حركة).
        //
        // **أي اتجاه، مش الصرف بس.** قبل كده كان `Qty < 0` بس، فالصنف اللي اترصّد النهاردة
        // وعمره ما اتصرف كان بيتحسب «متحركش أبدًا» وياخد `idle = days` — يعني صنف عمره
        // ساعات في المخزن كان بيتقال عليه «راكد ٣٠ يوم»، والرقم ده مختلق مش مقاس.
        var lastMovements = await _db.StockMovements.AsNoTracking()
            .GroupBy(m => m.ItemId)
            .Select(g => new { ItemId = g.Key, Last = g.Max(m => m.CreatedAt) })
            .ToListAsync(cancellationToken);
        var lastByItem = lastMovements.GroupBy(x => x.ItemId).ToDictionary(g => g.Key, g => g.First().Last);

        var dead = new List<DeadStockRow>();
        foreach (var row in rows.Rows)
        {
            if (row.Qty <= 0m) continue;
            var last = lastByItem.TryGetValue(row.ItemId, out var at) ? at : DateTime.MinValue;
            if (last >= since) continue;

            // ٩٩٩ = مفيش حركة مسجّلة خالص (نفس عُرف StockAgingAsync، والشاشة بتعرضها «—»).
            // `days` كان رقم مختلق: بيقول «راكد ٣٠ يوم» لصنف عمره ساعات في المخزن.
            var idle = last == DateTime.MinValue ? 999 : (int)(DateTime.UtcNow - last).TotalDays;
            dead.Add(new DeadStockRow(row.Sku, row.Name, row.Qty, row.Value,
                last == DateTime.MinValue ? null : DateOnly.FromDateTime(last), idle));
        }

        // أسرع ١٠ أصناف خروجاً في الفترة: بنسحب حركات الفترة (من تاريخ محدد) وبنجمع في الذاكرة —
        // مجموعة صغيرة ومحدودة بالتاريخ، وبكده مفيش أي تجميع عشري على SQLite.
        var outs = await _db.StockMovements.AsNoTracking()
            .Where(m => m.Qty < 0m && m.CreatedAt >= since)
            .Select(m => new { m.ItemId, m.Qty, m.TotalCost })
            .ToListAsync(cancellationToken);
        var fast = outs
            .GroupBy(m => m.ItemId)
            .Select(group => new
            {
                ItemId = group.Key,
                QtyOut = group.Sum(x => -x.Qty),
                ValueOut = group.Sum(x => x.TotalCost)
            })
            .OrderByDescending(x => x.QtyOut)
            .Take(10)
            .ToList();

        // الشاشة بترجع سطر لكل صنف في كل مخزن، فالصنف الواحد ممكن يتكرر — بناخد اسمه مرة واحدة.
        var names = rows.Rows
            .GroupBy(r => r.ItemId)
            .ToDictionary(g => g.Key, g => (g.First().Sku, g.First().Name));
        var fastRows = fast.Where(f => names.ContainsKey(f.ItemId))
            .Select(f => new FastMoverRow(names[f.ItemId].Sku, names[f.ItemId].Name,
                RoundingPolicy.Quantity(f.QtyOut), RoundingPolicy.Money(f.ValueOut)))
            .ToList();

        return (dead.OrderByDescending(d => d.Value).ToList(), fastRows);
    }

    /// <summary>Batches with an expiry date, soonest first, including what is already expired.</summary>
    public async Task<IReadOnlyList<BatchExpiryRow>> ExpiringBatchesAsync(int withinDays,
        CancellationToken cancellationToken = default)
    {
        var today = _clock.Today;
        var limit = today.AddDays(Math.Abs(withinDays));

        var batches = await _db.ItemBatches.AsNoTracking()
            .Where(b => b.QtyRemaining > 0m && b.ExpiryDate != null && b.ExpiryDate <= limit)
            .ToListAsync(cancellationToken);
        if (batches.Count == 0) return Array.Empty<BatchExpiryRow>();

        var itemIds = batches.Select(b => b.ItemId).Distinct().ToList();
        var items = await _db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id))
            .Select(i => new { i.Id, i.Sku, i.Name }).ToListAsync(cancellationToken);

        var rows = new List<BatchExpiryRow>();
        foreach (var batch in batches.OrderBy(b => b.ExpiryDate))
        {
            var item = items.FirstOrDefault(i => i.Id == batch.ItemId);
            var daysLeft = batch.ExpiryDate is { } expiry ? expiry.DayNumber - today.DayNumber : int.MaxValue;
            var status = daysLeft < 0 ? "منتهية" : daysLeft <= 30 ? "قربت تنتهي" : "سليمة";
            rows.Add(new BatchExpiryRow(batch.Id, item?.Sku ?? "—", item?.Name ?? "—", batch.LotNo,
                batch.ExpiryDate, batch.QtyRemaining, batch.UnitCost, daysLeft, status));
        }

        return rows;
    }

    private static string Label(string movementType) =>
        MovementLabels.TryGetValue(movementType, out var label) ? label : movementType;
}
