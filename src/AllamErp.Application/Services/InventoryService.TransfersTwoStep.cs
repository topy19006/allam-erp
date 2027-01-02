using AllamErp.Domain.Calculators;
using System.Text.Json;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>سطر «في الطريق»: تحويل اتبعت ولسه ما اتستلمش.</summary>
public sealed record InTransitRow(int TransferId, string TransferNumber, int ItemId, string ItemName,
    int FromWarehouseId, int ToWarehouseId, decimal Qty, DateOnly TransferDate, DateTime? SentAt,
    DateOnly? AutoCloseDate, bool IsOverdue);

/// <summary>توزيع شحنة داخل سطر تحويل.</summary>
internal sealed record TransferBatchShare(int BatchId, string LotNo, string? ExpiryDate, decimal Qty, decimal UnitCost);

/// <summary>
/// التحويل بخطوتين (بند ٩٢): «مرسل» ثم «مستلم»، والفرق بينهم بيظهر كـ«في الطريق»،
/// والتحويل بيتقفل تلقائيًا لو المستلم ما استلمش بعد المدة المحددة.
/// </summary>
public sealed partial class InventoryService
{
    /// <summary>خطوة الإرسال: الكمية بتخرج من المخزن المرسل وتبقى «في الطريق» لحد الاستلام.</summary>
    public async Task<Result<StockTransfer>> SendTransferAsync(int transferId,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Stock, PermissionAction.Edit))
            return Result.Failure<StockTransfer>(new Error("transfer.permission", "لا تملك صلاحية إرسال التحويل"));

        var transfer = await _db.StockTransfers.Include(t => t.Lines)
            .FirstOrDefaultAsync(t => t.Id == transferId, cancellationToken);
        if (transfer is null)
            return Result.Failure<StockTransfer>(new Error("transfer.missing", "التحويل غير موجود"));
        // الإرسال للمسودة بس: التحويل المعتمد (خطوة واحدة) أو المقفول بدون استلام رصيده اتحرك خلاص،
        // وإرساله تاني كان بيخصم من المخزن المرسل مرة زيادة.
        if (!string.Equals(transfer.Status, "draft", StringComparison.OrdinalIgnoreCase))
            return Result.Failure<StockTransfer>(new Error("transfer.notDraft",
                $"التحويل {transfer.TransferNumber} حالته «{StatusLabel(transfer.Status)}» — الإرسال للمسودة بس"));

        if (await IsWarehouseLockedAsync(transfer.FromWarehouseId, cancellationToken))
            return Result.Failure<StockTransfer>(new Error("transfer.locked", "المخزن المرسل مقفول لجرد جاري"));

        var allowNegative = await _settings.GetBoolAsync(SettingKeys.AllowNegativeStock, false, cancellationToken);
        var autoCloseDays = await _settings.GetDecimalAsync("Stock.TransferAutoCloseDays", 7m, cancellationToken);

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        // أرصدة المصدر وأسماء الأصناف وشحناته باستعلام لكل نوع بدل ٣ استعلامات لكل سطر.
        // ReservedQtyAsync بيفضل لكل سطر: حسابه تجميعي على الحجوزات ولو نفس الصنف اتكرر
        // في نفس التحويل، ضغطه في استعلام واحد بيغيّر الناتج.
        var sendItemIds = transfer.Lines.Select(l => l.ItemId).Distinct().ToList();
        var sendNames = sendItemIds.Count == 0
            ? new Dictionary<int, string>()
            : (await _db.Items.Where(i => sendItemIds.Contains(i.Id))
                    .Select(i => new { i.Id, i.Name }).ToListAsync(cancellationToken))
                .ToDictionary(i => i.Id, i => i.Name);
        var sendBalances = sendItemIds.Count == 0
            ? new Dictionary<int, StockBalance>()
            : (await _db.StockBalances
                    .Where(b => sendItemIds.Contains(b.ItemId) && b.WarehouseId == transfer.FromWarehouseId)
                    .ToListAsync(cancellationToken))
                .ToDictionary(b => b.ItemId);
        var sendBatches = sendItemIds.Count == 0
            ? new Dictionary<int, List<ItemBatch>>()
            : (await _db.ItemBatches
                    .Where(b => sendItemIds.Contains(b.ItemId) && b.WarehouseId == transfer.FromWarehouseId
                                && b.QtyRemaining > 0m)
                    .OrderBy(b => b.ExpiryDate ?? DateOnly.MaxValue).ThenBy(b => b.Id)
                    .ToListAsync(cancellationToken))
                .GroupBy(b => b.ItemId)
                .ToDictionary(g => g.Key, g => g.ToList());

        foreach (var line in transfer.Lines)
        {
            sendBalances.TryGetValue(line.ItemId, out var fromBalance);
            var onHand = fromBalance?.Qty ?? 0m;
            var reserved = await ReservedQtyAsync(line.ItemId, transfer.FromWarehouseId, cancellationToken);
            var available = RoundingPolicy.Quantity(onHand - reserved);
            if (!allowNegative && available < line.Qty)
            {
                var name = sendNames.TryGetValue(line.ItemId, out var itemName) ? itemName : line.ItemId.ToString();
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<StockTransfer>(new Error("transfer.stock",
                    $"المتاح من {name} {available} فقط (الرصيد {onHand} والمحجوز {reserved})، والمطلوب {line.Qty}"));
            }

            if (fromBalance is not null)
            {
                fromBalance.Qty = RoundingPolicy.Quantity(fromBalance.Qty - line.Qty);
                fromBalance.UpdatedAt = _clock.UtcNow;
            }

            // الشحنة بتسافر مع الخامة: بنخصم من شحنات المصدر ونسجّل التوزيع على السطر.
            var shares = new List<TransferBatchShare>();
            var batches = sendBatches.TryGetValue(line.ItemId, out var lineBatches)
                ? lineBatches
                : new List<ItemBatch>();
            var left = line.Qty;
            foreach (var batch in batches)
            {
                if (left <= 0m) break;
                var take = Math.Min(batch.QtyRemaining, left);
                batch.QtyRemaining = RoundingPolicy.Quantity(batch.QtyRemaining - take);
                left -= take;
                shares.Add(new TransferBatchShare(batch.Id, batch.LotNo,
                    batch.ExpiryDate?.ToString("dd/MM/yyyy"), take, batch.UnitCost));
            }

            line.BatchJson = shares.Count == 0 ? null : JsonSerializer.Serialize(shares);

            _db.StockMovements.Add(new StockMovement
            {
                ItemId = line.ItemId,
                WarehouseId = transfer.FromWarehouseId,
                ToWarehouseId = transfer.ToWarehouseId,
                MovementType = "transfer_out",
                Qty = RoundingPolicy.Quantity(-line.Qty),
                UnitCost = line.UnitCost,
                TotalCost = RoundingPolicy.Money(line.Qty * line.UnitCost),
                ReferenceType = nameof(StockTransfer),
                ReferenceId = transfer.Id,
                Reason = "في الطريق للمخزن المستلم",
                CreatedAt = _clock.UtcNow,
                CreatedByUserId = _currentUser.UserId
            });
        }

        transfer.Status = "sent";
        transfer.SentAt = _clock.UtcNow;
        transfer.SentByUserId = _currentUser.UserId;
        transfer.AutoCloseAt = _clock.UtcNow.AddDays((double)autoCloseDays);

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("stock.transfer.send", nameof(StockTransfer), transfer.Id.ToString(),
            newValueJson: $"autoCloseAt={transfer.AutoCloseAt:O};lines={transfer.Lines.Count}",
            cancellationToken: cancellationToken);

        return Result.Success(transfer);
    }

    /// <summary>خطوة الاستلام: الكمية بتدخل المخزن المستلم والشحنات بتتولد عنده بصلاحيتها.</summary>
    public async Task<Result<StockTransfer>> ReceiveTransferAsync(int transferId,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Stock, PermissionAction.Edit))
            return Result.Failure<StockTransfer>(new Error("transfer.permission", "لا تملك صلاحية استلام التحويل"));

        var transfer = await _db.StockTransfers.Include(t => t.Lines)
            .FirstOrDefaultAsync(t => t.Id == transferId, cancellationToken);
        if (transfer is null)
            return Result.Failure<StockTransfer>(new Error("transfer.missing", "التحويل غير موجود"));
        if (transfer.Status == "received")
            return Result.Failure<StockTransfer>(new Error("transfer.received", "التحويل مستلم بالفعل"));
        if (transfer.Status != "sent")
            return Result.Failure<StockTransfer>(new Error("transfer.notSent", "التحويل لازم يتبعت الأول"));

        if (await IsWarehouseLockedAsync(transfer.ToWarehouseId, cancellationToken))
            return Result.Failure<StockTransfer>(new Error("transfer.locked", "المخزن المستلم مقفول لجرد جاري"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        // أرصدة المخزن المستلم باستعلام واحد بدل استعلام لكل سطر.
        var receiveItemIds = transfer.Lines.Select(l => l.ItemId).Distinct().ToList();
        var receiveItemCosts = receiveItemIds.Count == 0
            ? new Dictionary<int, decimal>()
            : (await _db.Items.AsNoTracking().Where(i => receiveItemIds.Contains(i.Id))
                    .Select(i => new { i.Id, i.AvgCost }).ToListAsync(cancellationToken))
                .ToDictionary(x => x.Id, x => x.AvgCost);
        var receiveBalances = receiveItemIds.Count == 0
            ? new Dictionary<int, StockBalance>()
            : (await _db.StockBalances
                    .Where(b => receiveItemIds.Contains(b.ItemId) && b.WarehouseId == transfer.ToWarehouseId)
                    .ToListAsync(cancellationToken))
                .ToDictionary(b => b.ItemId);

        foreach (var line in transfer.Lines)
        {
            if (!receiveBalances.TryGetValue(line.ItemId, out var toBalance))
            {
                toBalance = new StockBalance
                {
                    ItemId = line.ItemId, WarehouseId = transfer.ToWarehouseId, Qty = 0m, UpdatedAt = _clock.UtcNow
                };
                _db.StockBalances.Add(toBalance);
                receiveBalances[line.ItemId] = toBalance;
            }

            // التحويل بيحمل تكلفته معاه: متوسط المخزن المستلم بيتحدّث بتكلفة سطر التحويل.
            toBalance.AvgCost = WacCalculator.NewAverage(Math.Max(0m, toBalance.Qty),
                toBalance.AvgCost ?? (receiveItemCosts.TryGetValue(line.ItemId, out var itemAvg) ? itemAvg : line.UnitCost),
                line.Qty, line.UnitCost);
            toBalance.Qty = RoundingPolicy.Quantity(toBalance.Qty + line.Qty);
            toBalance.UpdatedAt = _clock.UtcNow;

            _db.StockMovements.Add(new StockMovement
            {
                ItemId = line.ItemId,
                WarehouseId = transfer.ToWarehouseId,
                ToWarehouseId = null,
                MovementType = "transfer_in",
                Qty = RoundingPolicy.Quantity(line.Qty),
                UnitCost = line.UnitCost,
                TotalCost = RoundingPolicy.Money(line.Qty * line.UnitCost),
                ReferenceType = nameof(StockTransfer),
                ReferenceId = transfer.Id,
                Reason = "استلام تحويل",
                CreatedAt = _clock.UtcNow,
                CreatedByUserId = _currentUser.UserId
            });

            if (string.IsNullOrWhiteSpace(line.BatchJson)) continue;

            List<TransferBatchShare>? shares = null;
            try { shares = JsonSerializer.Deserialize<List<TransferBatchShare>>(line.BatchJson); }
            catch (JsonException) { shares = null; }
            if (shares is null) continue;

            foreach (var share in shares)
            {
                DateOnly? expiry = ArabicInput.TryDate(share.ExpiryDate, out var parsed) ? parsed : null;
                _db.ItemBatches.Add(new ItemBatch
                {
                    ItemId = line.ItemId,
                    WarehouseId = transfer.ToWarehouseId,
                    LotNo = share.LotNo,
                    ExpiryDate = expiry,
                    QtyReceived = RoundingPolicy.Quantity(share.Qty),
                    QtyRemaining = RoundingPolicy.Quantity(share.Qty),
                    UnitCost = share.UnitCost,
                    CreatedAt = _clock.UtcNow
                });
            }
        }

        transfer.Status = "received";
        transfer.ReceivedAt = _clock.UtcNow;
        transfer.ReceivedByUserId = _currentUser.UserId;
        transfer.ApprovedByUserId ??= _currentUser.UserId;
        transfer.ApprovedAt ??= _clock.UtcNow;

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("stock.transfer.receive", nameof(StockTransfer), transfer.Id.ToString(),
            newValueJson: $"lines={transfer.Lines.Count}",
            cancellationToken: cancellationToken);

        return Result.Success(transfer);
    }

    /// <summary>الكميات اللي في الطريق لكل صنف — تظهر في شاشة المخزون كرصيد ثالث.</summary>
    public async Task<IReadOnlyList<InTransitRow>> InTransitAsync(int? warehouseId = null,
        CancellationToken cancellationToken = default)
    {
        var today = _clock.Today;
        var query = from transfer in _db.StockTransfers.AsNoTracking()
                    join line in _db.StockTransferLines.AsNoTracking() on transfer.Id equals line.TransferId
                    join item in _db.Items.AsNoTracking() on line.ItemId equals item.Id
                    where transfer.Status == "sent"
                    where warehouseId == null || transfer.ToWarehouseId == warehouseId
                          || transfer.FromWarehouseId == warehouseId
                    orderby transfer.SentAt
                    select new
                    {
                        transfer.Id, transfer.TransferNumber, line.ItemId, item.Name,
                        transfer.FromWarehouseId, transfer.ToWarehouseId, line.Qty, transfer.TransferDate,
                        transfer.SentAt, transfer.AutoCloseAt
                    };

        var rows = await query.ToListAsync(cancellationToken);
        return rows.Select(row => new InTransitRow(row.Id, row.TransferNumber, row.ItemId, row.Name,
                row.FromWarehouseId, row.ToWarehouseId, row.Qty, row.TransferDate, row.SentAt,
                row.AutoCloseAt is null ? null : DateOnly.FromDateTime(row.AutoCloseAt.Value),
                row.AutoCloseAt is not null && row.AutoCloseAt.Value < _clock.UtcNow))
            .ToList();
    }

    /// <summary>إجمالي الكمية في الطريق لصنف (اختياريًا لمخزن معيّن).</summary>
    public async Task<decimal> InTransitQtyAsync(int itemId, int? warehouseId = null,
        CancellationToken cancellationToken = default)
    {
        var qty = await (from transfer in _db.StockTransfers.AsNoTracking()
                         join line in _db.StockTransferLines.AsNoTracking() on transfer.Id equals line.TransferId
                         where transfer.Status == "sent" && line.ItemId == itemId
                         where warehouseId == null || transfer.ToWarehouseId == warehouseId
                         select (decimal?)line.Qty).SumAsync(cancellationToken) ?? 0m;
        return RoundingPolicy.Quantity(qty);
    }

    /// <summary>
    /// إقفال التحويلات اللي المستلم ما استلمهاش بعد المدة: الكمية بترجع للمخزن المرسل
    /// والتحويل بيتقفل بسبب مكتوب، عشان الرصيد مايفضلش معلّق في الطريق للأبد.
    /// </summary>
    public async Task<int> CloseStaleTransfersAsync(DateOnly today, CancellationToken cancellationToken = default)
    {
        var now = _clock.UtcNow;
        var stale = await _db.StockTransfers.Include(t => t.Lines)
            .Where(t => t.Status == "sent" && t.AutoCloseAt != null && t.AutoCloseAt < now)
            .ToListAsync(cancellationToken);

        // أرصدة كل سطور كل التحويلات المتأخرة باستعلام واحد بدل استعلام لكل سطر.
        var stalePairs = stale.SelectMany(t => t.Lines.Select(l => (l.ItemId, t.FromWarehouseId)))
            .Distinct().ToList();
        var staleItemIds = stalePairs.Select(p => p.ItemId).Distinct().ToList();
        var staleBalances = staleItemIds.Count == 0
            ? new Dictionary<(int ItemId, int WarehouseId), StockBalance>()
            : (await _db.StockBalances.Where(b => staleItemIds.Contains(b.ItemId))
                    .ToListAsync(cancellationToken))
                .ToDictionary(b => (b.ItemId, b.WarehouseId));

        var closed = 0;
        foreach (var transfer in stale)
        {
            await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

            foreach (var line in transfer.Lines)
            {
                staleBalances.TryGetValue((line.ItemId, transfer.FromWarehouseId), out var fromBalance);
                if (fromBalance is not null)
                {
                    fromBalance.Qty = RoundingPolicy.Quantity(fromBalance.Qty + line.Qty);
                    fromBalance.UpdatedAt = now;
                }

                _db.StockMovements.Add(new StockMovement
                {
                    ItemId = line.ItemId,
                    WarehouseId = transfer.FromWarehouseId,
                    MovementType = "transfer_return",
                    Qty = RoundingPolicy.Quantity(line.Qty),
                    UnitCost = line.UnitCost,
                    TotalCost = RoundingPolicy.Money(line.Qty * line.UnitCost),
                    ReferenceType = nameof(StockTransfer),
                    ReferenceId = transfer.Id,
                    Reason = "إقفال تحويل لم يُستلم — رجوع للمخزن المرسل",
                    CreatedAt = now,
                    CreatedByUserId = _currentUser.UserId
                });
            }

            transfer.Status = "closed_unreceived";
            transfer.CloseReason = "المخزن المستلم لم يؤكد الاستلام في المدة المحددة، فرجعت الكمية للمرسل";
            closed++;

            await _db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            await _audit.WriteAsync("stock.transfer.autoClose", nameof(StockTransfer), transfer.Id.ToString(),
                newValueJson: $"closedAt={today:yyyy-MM-dd};lines={transfer.Lines.Count}",
                cancellationToken: cancellationToken);
        }

        return closed;
    }
}
