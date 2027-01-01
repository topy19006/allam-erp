using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>سطر تسوية مخزون بالسبب والقيمة.</summary>
public sealed record AdjustmentRow(int Id, string AdjustmentNumber, int WarehouseId, string WarehouseName,
    int ItemId, string ItemName, decimal Qty, decimal Value, string ReasonCode, string ReasonLabel,
    string? Notes, DateTime CreatedAt);

/// <summary>
/// تسوية فروق المخزون بسبب إلزامي (بند ١٠٦): تلف، سرقة، خطأ إدخال، فرق جرد — مع قيد محاسبي
/// مربوط، وتقرير فروق بالسبب.
/// </summary>
public sealed partial class InventoryService
{
    public async Task<Result<StockAdjustment>> AdjustAsync(int warehouseId, int itemId, decimal qty,
        string reasonCode, string? notes = null, int? stockCountId = null,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Stock, PermissionAction.Edit))
            return Result.Failure<StockAdjustment>(new Error("adjust.permission", "لا تملك صلاحية تسوية المخزون"));
        // التسوية بتتخزن بـ٣ خانات؛ كمية أصغر من كده كانت بتتحول لحركة بكمية صفر وتخبط على قيد القاعدة.
        if (RoundingPolicy.Quantity(qty) == 0m)
            return Result.Failure<StockAdjustment>(new Error("adjust.qty",
                $"كمية التسوية {qty} أصغر من دقة القياس (٣ خانات عشرية) — لازم كمية تتحس"));

        // الرصيد والحركة والقيمة كلهم على نفس الكمية المقرّبة.
        qty = RoundingPolicy.Quantity(qty);
        if (!StockAdjustmentReason.IsValid(reasonCode))
            return Result.Failure<StockAdjustment>(new Error("adjust.reason", "سبب التسوية مطلوب من القائمة: تلف / سرقة / خطأ إدخال / فرق جرد / انتهاء صلاحية"));

        var item = await _db.Items.FirstOrDefaultAsync(i => i.Id == itemId && !i.IsDeleted, cancellationToken);
        if (item is null) return Result.Failure<StockAdjustment>(new Error("adjust.item", "الصنف غير موجود"));
        var warehouse = await _db.Warehouses.FirstOrDefaultAsync(w => w.Id == warehouseId, cancellationToken);
        if (warehouse is null) return Result.Failure<StockAdjustment>(new Error("adjust.warehouse", "المخزن غير موجود"));

        if (await IsWarehouseLockedAsync(warehouseId, cancellationToken))
            return Result.Failure<StockAdjustment>(new Error("adjust.locked",
                "المخزن مقفول لجرد جاري — التسوية بتتعمل من شاشة الجرد"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        var balance = await _db.StockBalances
            .FirstOrDefaultAsync(b => b.ItemId == itemId && b.WarehouseId == warehouseId, cancellationToken);
        if (balance is null)
        {
            balance = new StockBalance { ItemId = itemId, WarehouseId = warehouseId, Qty = 0m, UpdatedAt = _clock.UtcNow };
            _db.StockBalances.Add(balance);
        }

        // نفس قاعدة قيمة المخزون في كل الشاشات: تكلفة المخزن أولًا وإلا متوسط الصنف.
        // قبل كده كانت التسوية بتقيّم بمتوسط الصنف، فقيدها كان بيحرّك حساب المخزون بمبلغ
        // غير اللي الشاشات بتعرضه لنفس الحركة — وده اللي بيكسّر تسوية المخزون مع الدفاتر.
        var unitCost = balance.AvgCost ?? item.AvgCost;
        var value = RoundingPolicy.Money(Math.Abs(qty) * unitCost);
        var number = await _numbers.NextAsync(DocumentNumber.StockAdjustment, _clock.Today.Year, cancellationToken);

        // رصيد المخزن قبل التسوية وبعدها — السجل لازم يوضّح الحركة نفسها مش الكمية بس.
        var qtyBefore = balance.Qty;
        var label = StockAdjustmentReason.Label(reasonCode);

        var adjustment = new StockAdjustment
        {
            AdjustmentNumber = number,
            WarehouseId = warehouseId,
            ItemId = itemId,
            Qty = RoundingPolicy.Quantity(qty),
            UnitCost = unitCost,
            Value = value,
            ReasonCode = reasonCode,
            Notes = notes,
            StockCountId = stockCountId,
            CreatedByUserId = _currentUser.UserId,
            CreatedAt = _clock.UtcNow
        };

        // التسوية بتتحفظ قبل الترحيل عشان القيد ياخد رقمها كمرجع — القيد المرحّل مايتعدلش بعد كده.
        _db.StockAdjustments.Add(adjustment);
        await _db.SaveChangesAsync(cancellationToken);

        var expenseId = await _posting.ResolveAccountIdAsync(AccountKeys.OperatingExpenses, cancellationToken);
        var otherRevenueId = await _posting.ResolveAccountIdAsync(AccountKeys.OtherRevenue, cancellationToken);
        var inventoryId = await _posting.ResolveAccountIdAsync(AccountKeys.Inventory, cancellationToken);
        if (expenseId is null || otherRevenueId is null || inventoryId is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<StockAdjustment>(new Error("adjust.mapping", "ربط الحسابات غير مكتمل"));
        }

        var description = $"تسوية مخزون {number} — {item.Name} ({label})";
        var lines = qty < 0m
            ? new[]
            {
                new JournalLineRequest(expenseId.Value, value, 0m, null, description),
                new JournalLineRequest(inventoryId.Value, 0m, value, null, description)
            }
            : new[]
            {
                new JournalLineRequest(inventoryId.Value, value, 0m, null, description),
                new JournalLineRequest(otherRevenueId.Value, 0m, value, null, description)
            };

        var posted = await _posting.PostAsync(new PostJournalRequest(_clock.Today, lines, "adjustment",
            description, nameof(StockAdjustment), adjustment.Id), cancellationToken);
        if (posted.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            // الصف رجع في القاعدة والكيان فاضل متتبَّع بالـId — بيتشال عشان أول تسوية تانية
            // في نفس الـcontext ما تقعش بتتبّع.
            EntityTracker.Detach(_db, adjustment);
            return Result.Failure<StockAdjustment>(posted.Error);
        }

        // الرصيد والحركة بعد الترحيل: لو القيد فشل مفيش مخزون اتحرك في الذاكرة.
        balance.Qty = RoundingPolicy.Quantity(qtyBefore + qty);
        var qtyAfter = balance.Qty;
        balance.UpdatedAt = _clock.UtcNow;
        _db.StockMovements.Add(new StockMovement
        {
            ItemId = itemId,
            WarehouseId = warehouseId,
            MovementType = "adjustment",
            Qty = RoundingPolicy.Quantity(qty),
            UnitCost = unitCost,
            TotalCost = value,
            ReferenceType = nameof(StockAdjustment),
            ReferenceId = adjustment.Id,
            Reason = string.IsNullOrWhiteSpace(notes) ? $"{label}" : $"{label}: {notes}",
            CreatedAt = _clock.UtcNow,
            CreatedByUserId = _currentUser.UserId
        });

        adjustment.JournalEntryId = posted.Value.Id;
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("stock.adjust", nameof(StockAdjustment), adjustment.Id.ToString(),
            oldValueJson: $"item={itemId};warehouse={warehouseId};qtyBefore={qtyBefore}",
            newValueJson: $"item={itemId};warehouse={warehouseId};qty={adjustment.Qty};qtyAfter={qtyAfter};" +
                          $"value={value};reason={reasonCode}",
            reason: notes, cancellationToken: cancellationToken);

        return Result.Success(adjustment);
    }

    public async Task<IReadOnlyList<AdjustmentRow>> ListAdjustmentsAsync(DateOnly fromDate, DateOnly toDate,
        int? warehouseId = null, CancellationToken cancellationToken = default)
    {
        var utcRange1 = LocalDayRange.StartUtc(fromDate);
        var utcRange2 = LocalDayRange.StartUtc(toDate.AddDays(1));
        var rows = await (from adjustment in _db.StockAdjustments.AsNoTracking()
                          join item in _db.Items.AsNoTracking() on adjustment.ItemId equals item.Id
                          join warehouse in _db.Warehouses.AsNoTracking() on adjustment.WarehouseId equals warehouse.Id
                          where adjustment.CreatedAt >= utcRange1
                                && adjustment.CreatedAt < utcRange2
                          where warehouseId == null || adjustment.WarehouseId == warehouseId
                          orderby adjustment.Id descending
                          select new
                          {
                              adjustment.Id, adjustment.AdjustmentNumber, adjustment.WarehouseId, warehouse.NameAr,
                              adjustment.ItemId, item.Name, adjustment.Qty, adjustment.Value, adjustment.ReasonCode,
                              adjustment.Notes, adjustment.CreatedAt
                          }).ToListAsync(cancellationToken);

        return rows.Select(row => new AdjustmentRow(row.Id, row.AdjustmentNumber, row.WarehouseId, row.NameAr,
            row.ItemId, row.Name, row.Qty, row.Value, row.ReasonCode, StockAdjustmentReason.Label(row.ReasonCode),
            row.Notes, row.CreatedAt)).ToList();
    }

    /// <summary>
    /// تقرير الفروق بالسبب: العجز والفائض لكل سبب، من التسويات ومن فروق الجرد،
    /// عشان تعرف الخسارة جاية من التلف ولا من السرقة ولا من خطأ إدخال.
    /// </summary>
    public async Task<IReadOnlyList<StockVarianceReasonRow>> VarianceByReasonAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var utcRange3 = LocalDayRange.StartUtc(fromDate);
        var utcRange4 = LocalDayRange.StartUtc(toDate.AddDays(1));
        var adjustments = await _db.StockAdjustments.AsNoTracking()
            .Where(a => a.CreatedAt >= utcRange3
                        && a.CreatedAt < utcRange4)
            .Select(a => new { a.ReasonCode, a.Qty, a.Value }).ToListAsync(cancellationToken);

        var countLines = await (from line in _db.StockCountLines.AsNoTracking()
                                join count in _db.StockCounts.AsNoTracking() on line.SessionId equals count.Id
                                where count.Status == "approved" && count.CountDate >= fromDate && count.CountDate <= toDate
                                select new { line.VarianceQty, line.VarianceReason, line.ItemId, count.WarehouseId })
            .ToListAsync(cancellationToken);

        var itemCosts = await _db.Items.AsNoTracking().Select(i => new { i.Id, i.AvgCost })
            .ToDictionaryAsync(i => i.Id, i => i.AvgCost, cancellationToken);

        // فروق الجرد بتتقيّم بنفس قاعدة التسوية: تكلفة المخزن اللي اتجرد، وإلا متوسط الصنف.
        var warehouseCosts = await _db.StockBalances.AsNoTracking()
            .Where(b => b.AvgCost != null)
            .Select(b => new { b.ItemId, b.WarehouseId, Cost = b.AvgCost!.Value })
            .ToListAsync(cancellationToken);
        var warehouseCostOf = warehouseCosts
            .GroupBy(b => (b.ItemId, b.WarehouseId))
            .ToDictionary(g => g.Key, g => g.First().Cost);

        var buckets = new Dictionary<string, (decimal Shortage, decimal Surplus, int Lines)>();

        void Add(string? code, decimal signedValue, bool isShortage)
        {
            var key = StockAdjustmentReason.IsValid(code) ? code! : StockAdjustmentReason.CountDifference;
            if (!buckets.TryGetValue(key, out var current)) current = (0m, 0m, 0);
            buckets[key] = isShortage
                ? (RoundingPolicy.Money(current.Shortage + signedValue), current.Surplus, current.Lines + 1)
                : (current.Shortage, RoundingPolicy.Money(current.Surplus + signedValue), current.Lines + 1);
        }

        foreach (var adjustment in adjustments)
            Add(adjustment.ReasonCode, adjustment.Value, adjustment.Qty < 0m);

        foreach (var line in countLines)
        {
            if (line.VarianceQty == 0m) continue;
            var cost = warehouseCostOf.TryGetValue((line.ItemId, line.WarehouseId), out var warehouseCost)
                ? warehouseCost
                : itemCosts.TryGetValue(line.ItemId, out var value) ? value : 0m;
            Add(line.VarianceReason, RoundingPolicy.Money(Math.Abs(line.VarianceQty) * cost), line.VarianceQty < 0m);
        }

        return buckets
            .Select(pair => new StockVarianceReasonRow(pair.Key, StockAdjustmentReason.Label(pair.Key),
                pair.Value.Shortage, pair.Value.Surplus, pair.Value.Lines))
            .OrderByDescending(row => row.ShortageValue)
            .ToList();
    }
}
