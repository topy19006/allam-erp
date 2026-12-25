using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>سطر حجز: الصنف والمخزن والكمية ومصدر الحجز وحالته.</summary>
public sealed record ReservationRow(int Id, int ItemId, string ItemName, int WarehouseId, string WarehouseName,
    decimal Qty, string SourceType, int? SourceId, string Status, string? Note, DateTime CreatedAt);

/// <summary>الرصيد والمحجوز والمتاح لصنف في مخزن.</summary>
public sealed record AvailableQty(int ItemId, int WarehouseId, decimal OnHand, decimal Reserved)
{
    public decimal Available => RoundingPolicy.Quantity(OnHand - Reserved);
}

/// <summary>
/// حجز الكميات قبل الصرف (بند ٩١ و١١٠): أمرين تشغيل مايحجزوش نفس الخامة.
/// المتاح = الرصيد − المحجوز، والحجز بيتحوّل لصرف أو بيتفك بسبب مكتوب.
/// </summary>
public sealed partial class InventoryService
{
    public async Task<decimal> ReservedQtyAsync(int itemId, int warehouseId, CancellationToken cancellationToken = default)
    {
        var reserved = await _db.StockReservations.AsNoTracking()
            .Where(r => r.ItemId == itemId && r.WarehouseId == warehouseId && r.Status == "held")
            .SumAsync(r => (decimal?)r.Qty, cancellationToken) ?? 0m;
        return RoundingPolicy.Quantity(reserved);
    }

    public async Task<AvailableQty> AvailableAsync(int itemId, int warehouseId,
        CancellationToken cancellationToken = default)
    {
        var onHand = await _db.StockBalances.AsNoTracking()
            .Where(b => b.ItemId == itemId && b.WarehouseId == warehouseId)
            .Select(b => (decimal?)b.Qty).FirstOrDefaultAsync(cancellationToken) ?? 0m;
        var reserved = await ReservedQtyAsync(itemId, warehouseId, cancellationToken);
        return new AvailableQty(itemId, warehouseId, RoundingPolicy.Quantity(onHand), reserved);
    }

    /// <summary>
    /// المتاح لكل صنف في مخزن: الرصيد ناقص المحجوز — ده الرقم اللي الشاشات بتعرضه
    /// والقرارات بتتاخد عليه، مش الرصيد الخام.
    /// </summary>
    public async Task<IReadOnlyList<AvailableQty>> AvailableListAsync(int? warehouseId = null,
        CancellationToken cancellationToken = default)
    {
        var balances = await _db.StockBalances.AsNoTracking()
            .Where(b => warehouseId == null || b.WarehouseId == warehouseId)
            .Select(b => new { b.ItemId, b.WarehouseId, b.Qty }).ToListAsync(cancellationToken);

        var reservations = await _db.StockReservations.AsNoTracking()
            .Where(r => r.Status == "held" && (warehouseId == null || r.WarehouseId == warehouseId))
            .Select(r => new { r.ItemId, r.WarehouseId, r.Qty }).ToListAsync(cancellationToken);

        return balances
            .GroupBy(b => new { b.ItemId, b.WarehouseId })
            .Select(g => new AvailableQty(g.Key.ItemId, g.Key.WarehouseId,
                RoundingPolicy.Quantity(g.Sum(x => x.Qty)),
                RoundingPolicy.Quantity(reservations
                    .Where(r => r.ItemId == g.Key.ItemId && r.WarehouseId == g.Key.WarehouseId)
                    .Sum(r => r.Qty))))
            .ToList();
    }

    public async Task<IReadOnlyList<ReservationRow>> ListReservationsAsync(string? status = "held",
        int? sourceId = null, CancellationToken cancellationToken = default)
    {
        var query = from reservation in _db.StockReservations.AsNoTracking()
                    join item in _db.Items.AsNoTracking() on reservation.ItemId equals item.Id
                    join warehouse in _db.Warehouses.AsNoTracking() on reservation.WarehouseId equals warehouse.Id
                    where status == null || reservation.Status == status
                    where sourceId == null || reservation.SourceId == sourceId
                    orderby reservation.Id descending
                    select new ReservationRow(reservation.Id, reservation.ItemId, item.Name, reservation.WarehouseId,
                        warehouse.NameAr, reservation.Qty, reservation.SourceType, reservation.SourceId,
                        reservation.Status, reservation.Note, reservation.CreatedAt);

        return await query.ToListAsync(cancellationToken);
    }

    /// <summary>يحجز كمية من المتاح. الحجز فوق المتاح مرفوض إلا لو المخزون السالب مسموح.</summary>
    public async Task<Result<StockReservation>> ReserveAsync(int itemId, int warehouseId, decimal qty,
        string sourceType, int? sourceId = null, string? note = null, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Stock, PermissionAction.Create))
            return Result.Failure<StockReservation>(new Error("reserve.permission", "لا تملك صلاحية حجز كميات"));
        if (qty <= 0m)
            return Result.Failure<StockReservation>(new Error("reserve.qty", "الكمية المحجوزة لازم تكون أكبر من صفر"));

        var item = await _db.Items.FirstOrDefaultAsync(i => i.Id == itemId && !i.IsDeleted, cancellationToken);
        if (item is null) return Result.Failure<StockReservation>(new Error("reserve.item", "الصنف غير موجود"));
        var warehouse = await _db.Warehouses.FirstOrDefaultAsync(w => w.Id == warehouseId, cancellationToken);
        if (warehouse is null) return Result.Failure<StockReservation>(new Error("reserve.warehouse", "المخزن غير موجود"));

        var allowNegative = await _settings.GetBoolAsync(SettingKeys.AllowNegativeStock, false, cancellationToken);
        var state = await AvailableAsync(itemId, warehouseId, cancellationToken);
        if (!allowNegative && state.Available < qty)
            return Result.Failure<StockReservation>(new Error("reserve.stock",
                $"المتاح من {item.Name} {state.Available} فقط (الرصيد {state.OnHand} والمحجوز {state.Reserved})، والمطلوب {qty}"));

        var reservation = new StockReservation
        {
            ItemId = itemId,
            WarehouseId = warehouseId,
            Qty = RoundingPolicy.Quantity(qty),
            SourceType = string.IsNullOrWhiteSpace(sourceType) ? "manual" : sourceType.Trim(),
            SourceId = sourceId,
            Status = "held",
            Note = note,
            CreatedByUserId = _currentUser.UserId,
            CreatedAt = _clock.UtcNow
        };

        _db.StockReservations.Add(reservation);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("stock.reserve", nameof(StockReservation), reservation.Id.ToString(),
            newValueJson: $"item={itemId};warehouse={warehouseId};qty={reservation.Qty};source={reservation.SourceType}:{sourceId}",
            cancellationToken: cancellationToken);

        return Result.Success(reservation);
    }

    /// <summary>حجز خامات أمر تشغيل عند اعتماده، قبل الصرف الفعلي.</summary>
    public async Task<Result<IReadOnlyList<StockReservation>>> ReserveForProductionOrderAsync(int productionOrderId,
        int warehouseId, IReadOnlyList<(int ItemId, decimal Qty)> lines, CancellationToken cancellationToken = default)
    {
        var order = await _db.ProductionOrders.AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == productionOrderId && !o.IsDeleted, cancellationToken);
        if (order is null)
            return Result.Failure<IReadOnlyList<StockReservation>>(new Error("reserve.order", "أمر التشغيل غير موجود"));
        if (lines.Count == 0)
            return Result.Failure<IReadOnlyList<StockReservation>>(new Error("reserve.lines", "مفيش خامات مطلوبة للحجز"));

        // أي سطر فاشل بيفك اللي اتحجز قبله عشان مايفضلش حجز معلّق بلا أمر.
        return await ReserveLinesAsync("production_order", productionOrderId, warehouseId,
            $"حجز خامات أمر {order.OrderNumber}", lines, cancellationToken);
    }

    /// <summary>حجز خامات أمر طباعة (سلك سكرين) على مخزن محدد.</summary>
    public async Task<Result<IReadOnlyList<StockReservation>>> ReserveForPrintingJobAsync(int printingJobId,
        int warehouseId, IReadOnlyList<(int ItemId, decimal Qty)> lines, CancellationToken cancellationToken = default)
    {
        var job = await _db.PrintingJobs.AsNoTracking()
            .FirstOrDefaultAsync(j => j.Id == printingJobId && !j.IsDeleted, cancellationToken);
        if (job is null)
            return Result.Failure<IReadOnlyList<StockReservation>>(new Error("reserve.job", "أمر الطباعة غير موجود"));

        return await ReserveLinesAsync("printing_job", printingJobId, warehouseId,
            $"حجز خامات أمر طباعة {job.JobNumber}", lines, cancellationToken);
    }

    /// <summary>
    /// حجز مجموعة سطور على مخزن واحد: نفس فحوصات ReserveAsync بالحرف (صلاحية، كمية، صنف، مخزن،
    /// متاح)، لكن الحجز بيتسجل مرة واحدة في الآخر بدل ما كل سطر ياخد قفل كتابة لوحده.
    /// المتاح لكل سطر بينقص بالحجوزات اللي لسه متسجلتش في نفس النداء، عشان نفس ترتيب
    /// الفحص القديم مايتغيرش. ولو سطر فشل، اللي قبله بيتفك ويتسجل «released» بنفس حقوله.
    /// </summary>
    private async Task<Result<IReadOnlyList<StockReservation>>> ReserveLinesAsync(string sourceType, int sourceId,
        int warehouseId, string note, IReadOnlyList<(int ItemId, decimal Qty)> lines,
        CancellationToken cancellationToken)
    {
        if (!_currentUser.HasPermission(Modules.Stock, PermissionAction.Create))
            return Result.Failure<IReadOnlyList<StockReservation>>(
                new Error("reserve.permission", "لا تملك صلاحية حجز كميات"));

        var warehouse = await _db.Warehouses.FirstOrDefaultAsync(w => w.Id == warehouseId, cancellationToken);
        if (warehouse is null)
            return Result.Failure<IReadOnlyList<StockReservation>>(new Error("reserve.warehouse", "المخزن غير موجود"));

        var allowNegative = await _settings.GetBoolAsync(SettingKeys.AllowNegativeStock, false, cancellationToken);
        var created = new List<StockReservation>(lines.Count);
        var pendingHolds = new Dictionary<int, decimal>();
        Error? failure = null;

        foreach (var (itemId, qty) in lines)
        {
            if (qty <= 0m)
            {
                failure = new Error("reserve.qty", "الكمية المحجوزة لازم تكون أكبر من صفر");
                break;
            }

            var item = await _db.Items.FirstOrDefaultAsync(i => i.Id == itemId && !i.IsDeleted, cancellationToken);
            if (item is null)
            {
                failure = new Error("reserve.item", "الصنف غير موجود");
                break;
            }

            var state = await AvailableAsync(itemId, warehouseId, cancellationToken);
            var staged = pendingHolds.TryGetValue(itemId, out var held) ? held : 0m;
            var available = RoundingPolicy.Quantity(state.Available - staged);
            if (!allowNegative && available < qty)
            {
                failure = new Error("reserve.stock",
                    $"المتاح من {item.Name} {available} فقط (الرصيد {state.OnHand} والمحجوز {state.Reserved})، والمطلوب {qty}");
                break;
            }

            var reservation = new StockReservation
            {
                ItemId = itemId,
                WarehouseId = warehouseId,
                Qty = RoundingPolicy.Quantity(qty),
                SourceType = string.IsNullOrWhiteSpace(sourceType) ? "manual" : sourceType.Trim(),
                SourceId = sourceId,
                Status = "held",
                Note = note,
                CreatedByUserId = _currentUser.UserId,
                CreatedAt = _clock.UtcNow
            };

            _db.StockReservations.Add(reservation);
            created.Add(reservation);
            pendingHolds[itemId] = RoundingPolicy.Quantity(staged + reservation.Qty);
        }

        if (failure is not null)
        {
            foreach (var done in created)
            {
                done.Status = "released";
                done.ReleaseReason = "فشل حجز باقي خامات الأمر";
                done.ClosedAt = _clock.UtcNow;
            }
        }

        if (created.Count > 0)
        {
            await _db.SaveChangesAsync(cancellationToken);

            // سطر التدقيق لكل حجز محتاج رقم الحجز، فبيتضاف بعد الحفظ وبيتسجل في حفظ واحد.
            foreach (var reservation in created)
            {
                _audit.Stage("stock.reserve", nameof(StockReservation), reservation.Id.ToString(),
                    newValueJson: $"item={reservation.ItemId};warehouse={warehouseId};qty={reservation.Qty};" +
                                  $"source={reservation.SourceType}:{reservation.SourceId}");
            }

            await _db.SaveChangesAsync(cancellationToken);
        }

        return failure is not null
            ? Result.Failure<IReadOnlyList<StockReservation>>(failure)
            : Result.Success<IReadOnlyList<StockReservation>>(created);
    }

    public async Task<Result> ReleaseReservationAsync(int reservationId, string reason,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return Result.Failure(new Error("reserve.reason", "سبب فك الحجز مطلوب"));

        var reservation = await _db.StockReservations.FirstOrDefaultAsync(r => r.Id == reservationId, cancellationToken);
        if (reservation is null) return Result.Failure(new Error("reserve.missing", "الحجز غير موجود"));
        if (reservation.Status != "held")
            return Result.Failure(new Error("reserve.state", "الحجز مش قائم، مفيش حاجة تتفك"));

        reservation.Status = "released";
        reservation.ReleaseReason = reason.Trim();
        reservation.ClosedAt = _clock.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("stock.reserve.release", nameof(StockReservation), reservation.Id.ToString(),
            newValueJson: $"qty={reservation.Qty};reason={reason}", cancellationToken: cancellationToken);

        return Result.Success();
    }

    /// <summary>يفك كل حجوزات مصدر معيّن (أمر اتقفل أو اتلغى).</summary>
    public async Task<int> ReleaseReservationsForSourceAsync(string sourceType, int sourceId, string reason,
        CancellationToken cancellationToken = default)
    {
        var held = await _db.StockReservations
            .Where(r => r.SourceType == sourceType && r.SourceId == sourceId && r.Status == "held")
            .ToListAsync(cancellationToken);
        foreach (var reservation in held)
        {
            reservation.Status = "released";
            reservation.ReleaseReason = reason;
            reservation.ClosedAt = _clock.UtcNow;
        }

        if (held.Count > 0) await _db.SaveChangesAsync(cancellationToken);
        return held.Count;
    }

    /// <summary>الحجز بيتحوّل لصرف فعلي: بيتصرف من المخزن ويتقفل الحجز مربوطًا بسند الصرف.</summary>
    public async Task<Result<MaterialIssue>> IssueReservationAsync(int reservationId, DateOnly issueDate,
        CancellationToken cancellationToken = default)
    {
        var reservation = await _db.StockReservations.FirstOrDefaultAsync(r => r.Id == reservationId, cancellationToken);
        if (reservation is null) return Result.Failure<MaterialIssue>(new Error("reserve.missing", "الحجز غير موجود"));
        if (reservation.Status != "held")
            return Result.Failure<MaterialIssue>(new Error("reserve.state", "الحجز مش قائم، مفيش حاجة تتصرف"));

        var issued = await IssueAsync(reservation.WarehouseId, issueDate, new[] { (reservation.ItemId, reservation.Qty) },
            productionOrderId: reservation.SourceType == "production_order" ? reservation.SourceId : null,
            printingJobId: reservation.SourceType == "printing_job" ? reservation.SourceId : null,
            ignoreReservations: true, cancellationToken: cancellationToken);

        if (issued.IsFailure) return issued;

        reservation.Status = "issued";
        reservation.MaterialIssueId = issued.Value.Id;
        reservation.ClosedAt = _clock.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);

        return issued;
    }

    /// <summary>المحجوز لأوامر تانية غير الأمر اللي بيتصرف له دلوقتي.</summary>
    private async Task<decimal> ReservedForOthersAsync(int itemId, int warehouseId, int? productionOrderId,
        int? printingJobId, CancellationToken cancellationToken)
    {
        var query = _db.StockReservations.AsNoTracking()
            .Where(r => r.ItemId == itemId && r.WarehouseId == warehouseId && r.Status == "held");

        if (productionOrderId is not null)
            query = query.Where(r => !(r.SourceType == "production_order" && r.SourceId == productionOrderId));
        if (printingJobId is not null)
            query = query.Where(r => !(r.SourceType == "printing_job" && r.SourceId == printingJobId));

        var reserved = await query.SumAsync(r => (decimal?)r.Qty, cancellationToken) ?? 0m;
        return RoundingPolicy.Quantity(reserved);
    }

    /// <summary>
    /// المحجوز لصالح أمر معيّن بيمتص عند الصرف الفعلي بدل ما يتحسب مرتين.
    /// </summary>
    private async Task ConsumeReservationsAsync(int itemId, int warehouseId, decimal qty, int? productionOrderId,
        int? printingJobId, int materialIssueId, CancellationToken cancellationToken)
    {
        if (productionOrderId is null && printingJobId is null) return;

        var sourceType = productionOrderId is not null ? "production_order" : "printing_job";
        var sourceId = productionOrderId ?? printingJobId;

        var held = await _db.StockReservations
            .Where(r => r.ItemId == itemId && r.WarehouseId == warehouseId && r.Status == "held"
                        && r.SourceType == sourceType && r.SourceId == sourceId)
            .OrderBy(r => r.Id)
            .ToListAsync(cancellationToken);

        var left = qty;
        foreach (var reservation in held)
        {
            if (left <= 0m) break;
            var take = Math.Min(reservation.Qty, left);
            left -= take;

            if (take >= reservation.Qty)
            {
                reservation.Status = "issued";
                reservation.MaterialIssueId = materialIssueId;
                reservation.ClosedAt = _clock.UtcNow;
            }
            else
            {
                reservation.Qty = RoundingPolicy.Quantity(reservation.Qty - take);
            }
        }
    }
}
