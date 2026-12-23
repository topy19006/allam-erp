using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// التحويل بين المخازن والجرد الفعلي: التحويل بيتعمل مسودة ويتعتمد، والجرد بيتعمل جلسة
/// بتاخد رصيد النظام وقت الإنشاء والفرق بيتحسب، والاعتماد بيمر على ApproveCountAsync.
/// </summary>
public sealed partial class InventoryService
{
    /// <summary>Creates a draft transfer. Stock does not move until it is approved.</summary>
    public async Task<Result<StockTransfer>> CreateTransferAsync(int fromWarehouseId, int toWarehouseId,
        DateOnly transferDate, IReadOnlyList<(int ItemId, decimal Qty)> lines, string? notes = null,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Stock, PermissionAction.Create))
            return Result.Failure<StockTransfer>(new Error("transfer.permission", "لا تملك صلاحية عمل تحويل مخزني"));
        if (fromWarehouseId == toWarehouseId)
            return Result.Failure<StockTransfer>(new Error("transfer.same", "المخزن المرسل والمستلم واحد"));
        if (lines.Count == 0)
            return Result.Failure<StockTransfer>(new Error("transfer.lines", "التحويل بلا سطور"));

        var from = await _db.Warehouses.FirstOrDefaultAsync(w => w.Id == fromWarehouseId, cancellationToken);
        var to = await _db.Warehouses.FirstOrDefaultAsync(w => w.Id == toWarehouseId, cancellationToken);
        if (from is null || to is null)
            return Result.Failure<StockTransfer>(new Error("transfer.warehouse", "المخزن غير موجود"));

        // بند ١٥: التحويل لازم يكون جوه نطاق مخازن المستخدم.
        if (_scope is not null)
        {
            var fromScope = await _scope.EnsureAccessAsync(fromWarehouseId, cancellationToken);
            if (fromScope.IsFailure) return Result.Failure<StockTransfer>(fromScope.Error);
            var toScope = await _scope.EnsureAccessAsync(toWarehouseId, cancellationToken);
            if (toScope.IsFailure) return Result.Failure<StockTransfer>(toScope.Error);
        }

        var number = await _numbers.NextAsync(DocumentNumber.StockTransfer, transferDate.Year, cancellationToken);
        var transfer = new StockTransfer
        {
            TransferNumber = number,
            FromWarehouseId = fromWarehouseId,
            ToWarehouseId = toWarehouseId,
            TransferDate = transferDate,
            Status = "draft",
            Notes = notes,
            CreatedByUserId = _currentUser.UserId,
            CreatedAt = _clock.UtcNow
        };

        foreach (var (itemId, qty) in lines)
        {
            if (qty <= 0m)
                return Result.Failure<StockTransfer>(new Error("transfer.qty", "الكمية لازم تكون أكبر من صفر"));
            var item = await _db.Items.FirstOrDefaultAsync(i => i.Id == itemId && !i.IsDeleted, cancellationToken);
            if (item is null)
                return Result.Failure<StockTransfer>(new Error("transfer.item", "الصنف غير موجود"));

            transfer.Lines.Add(new StockTransferLine { ItemId = itemId, Qty = RoundingPolicy.Quantity(qty), UnitCost = item.AvgCost });
        }

        _db.StockTransfers.Add(transfer);
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("stock.transfer.create", nameof(StockTransfer), transfer.Id.ToString(),
            newValueJson: $"from={fromWarehouseId};to={toWarehouseId};lines={transfer.Lines.Count}",
            cancellationToken: cancellationToken);

        return Result.Success(transfer);
    }

    /// <summary>Approves a draft transfer: both warehouses move at the same moment, in one transaction.</summary>
    public async Task<Result<StockTransfer>> ApproveTransferAsync(int transferId,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Stock, PermissionAction.Edit))
            return Result.Failure<StockTransfer>(new Error("transfer.permission", "لا تملك صلاحية اعتماد التحويل"));

        var transfer = await _db.StockTransfers.Include(t => t.Lines)
            .FirstOrDefaultAsync(t => t.Id == transferId, cancellationToken);
        if (transfer is null)
            return Result.Failure<StockTransfer>(new Error("transfer.missing", "التحويل غير موجود"));
        if (transfer.Status == "approved")
            return Result.Failure<StockTransfer>(new Error("transfer.approved", "التحويل معتمد بالفعل"));

        var allowNegative = await _settings.GetBoolAsync(SettingKeys.AllowNegativeStock, false, cancellationToken);
        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        foreach (var line in transfer.Lines)
        {
            var fromBalance = await _db.StockBalances
                .FirstOrDefaultAsync(b => b.ItemId == line.ItemId && b.WarehouseId == transfer.FromWarehouseId, cancellationToken);
            var available = fromBalance?.Qty ?? 0m;
            if (!allowNegative && available < line.Qty)
            {
                var name = await _db.Items.Where(i => i.Id == line.ItemId).Select(i => i.Name)
                    .FirstOrDefaultAsync(cancellationToken) ?? line.ItemId.ToString();
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<StockTransfer>(new Error("transfer.stock",
                    $"الرصيد غير كافٍ للصنف {name}: المتاح {available} والمطلوب {line.Qty}"));
            }

            if (fromBalance is not null)
            {
                fromBalance.Qty = RoundingPolicy.Quantity(fromBalance.Qty - line.Qty);
                fromBalance.UpdatedAt = _clock.UtcNow;
            }

            var toBalance = await _db.StockBalances
                .FirstOrDefaultAsync(b => b.ItemId == line.ItemId && b.WarehouseId == transfer.ToWarehouseId, cancellationToken);
            if (toBalance is null)
            {
                toBalance = new StockBalance
                {
                    ItemId = line.ItemId, WarehouseId = transfer.ToWarehouseId, Qty = 0m, UpdatedAt = _clock.UtcNow
                };
                _db.StockBalances.Add(toBalance);
            }

            toBalance.Qty = RoundingPolicy.Quantity(toBalance.Qty + line.Qty);
            toBalance.UpdatedAt = _clock.UtcNow;

            var value = RoundingPolicy.Money(line.Qty * line.UnitCost);
            _db.StockMovements.Add(new StockMovement
            {
                ItemId = line.ItemId,
                WarehouseId = transfer.FromWarehouseId,
                ToWarehouseId = transfer.ToWarehouseId,
                MovementType = "transfer_out",
                Qty = RoundingPolicy.Quantity(-line.Qty),
                UnitCost = line.UnitCost,
                TotalCost = value,
                ReferenceType = nameof(StockTransfer),
                ReferenceId = transfer.Id,
                CreatedAt = _clock.UtcNow,
                CreatedByUserId = _currentUser.UserId
            });
            _db.StockMovements.Add(new StockMovement
            {
                ItemId = line.ItemId,
                WarehouseId = transfer.ToWarehouseId,
                MovementType = "transfer_in",
                Qty = RoundingPolicy.Quantity(line.Qty),
                UnitCost = line.UnitCost,
                TotalCost = value,
                ReferenceType = nameof(StockTransfer),
                ReferenceId = transfer.Id,
                CreatedAt = _clock.UtcNow,
                CreatedByUserId = _currentUser.UserId
            });

            // الشحنة بتتنقل مع الخامة، وإلا صلاحية الحبر بتضيع في التحويل.
            var batches = await _db.ItemBatches
                .Where(b => b.ItemId == line.ItemId && b.WarehouseId == transfer.FromWarehouseId && b.QtyRemaining > 0m)
                .OrderBy(b => b.ExpiryDate ?? DateOnly.MaxValue).ThenBy(b => b.Id)
                .ToListAsync(cancellationToken);
            var left = line.Qty;
            foreach (var batch in batches)
            {
                if (left <= 0m) break;
                var take = Math.Min(batch.QtyRemaining, left);
                batch.QtyRemaining = RoundingPolicy.Quantity(batch.QtyRemaining - take);
                left -= take;
                _db.ItemBatches.Add(new ItemBatch
                {
                    ItemId = batch.ItemId,
                    WarehouseId = transfer.ToWarehouseId,
                    LotNo = batch.LotNo,
                    ExpiryDate = batch.ExpiryDate,
                    QtyReceived = take,
                    QtyRemaining = take,
                    UnitCost = batch.UnitCost,
                    SupplierId = batch.SupplierId,
                    CreatedAt = _clock.UtcNow
                });
            }
        }

        transfer.Status = "approved";
        transfer.ApprovedByUserId = _currentUser.UserId;
        transfer.ApprovedAt = _clock.UtcNow;

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("stock.transfer.approve", nameof(StockTransfer), transfer.Id.ToString(),
            newValueJson: $"value={RoundingPolicy.Money(transfer.Lines.Sum(l => l.Qty * l.UnitCost))}",
            cancellationToken: cancellationToken);

        return Result.Success(transfer);
    }

    /// <summary>
    /// Opens a count session: the system quantity is copied now, the counted quantity comes from the
    /// sheet, and the difference is the variance. ApproveCountAsync posts the adjustment.
    /// </summary>
    public async Task<Result<StockCount>> CreateCountAsync(int warehouseId, DateOnly countDate, bool isBlind,
        IReadOnlyList<(int ItemId, decimal CountedQty, string? Reason)> lines, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Stock, PermissionAction.Create))
            return Result.Failure<StockCount>(new Error("count.permission", "لا تملك صلاحية عمل جرد"));
        if (lines.Count == 0)
            return Result.Failure<StockCount>(new Error("count.lines", "الجرد بلا سطور"));

        var warehouse = await _db.Warehouses.FirstOrDefaultAsync(w => w.Id == warehouseId, cancellationToken);
        if (warehouse is null)
            return Result.Failure<StockCount>(new Error("count.warehouse", "المخزن غير موجود"));

        var number = await _numbers.NextAsync(DocumentNumber.StockCount, countDate.Year, cancellationToken);
        var count = new StockCount
        {
            SessionNumber = number,
            WarehouseId = warehouseId,
            CountDate = countDate,
            IsBlind = isBlind,
            Status = "draft"
        };

        foreach (var (itemId, countedQty, reason) in lines)
        {
            if (countedQty < 0m)
                return Result.Failure<StockCount>(new Error("count.qty", "الكمية المعدودة لا تكون سالبة"));

            var item = await _db.Items.FirstOrDefaultAsync(i => i.Id == itemId && !i.IsDeleted, cancellationToken);
            if (item is null)
                return Result.Failure<StockCount>(new Error("count.item", "الصنف غير موجود"));

            var systemQty = await _db.StockBalances
                .Where(b => b.ItemId == itemId && b.WarehouseId == warehouseId)
                .Select(b => (decimal?)b.Qty).FirstOrDefaultAsync(cancellationToken) ?? 0m;

            count.Lines.Add(new StockCountLine
            {
                ItemId = itemId,
                SystemQty = RoundingPolicy.Quantity(systemQty),
                CountedQty = RoundingPolicy.Quantity(countedQty),
                VarianceQty = RoundingPolicy.Quantity(countedQty - systemQty),
                VarianceReason = reason
            });
        }

        _db.StockCounts.Add(count);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("stock.count.create", nameof(StockCount), count.Id.ToString(),
            newValueJson: $"warehouse={warehouseId};lines={count.Lines.Count}",
            cancellationToken: cancellationToken);

        return Result.Success(count);
    }

    /// <summary>Value of the counted difference at weighted average, before it is approved.</summary>
    public async Task<decimal> CountVarianceValueAsync(int stockCountId, CancellationToken cancellationToken = default)
    {
        var lines = await _db.StockCountLines.AsNoTracking()
            .Where(l => l.SessionId == stockCountId).ToListAsync(cancellationToken);
        if (lines.Count == 0) return 0m;

        var itemIds = lines.Select(l => l.ItemId).Distinct().ToList();
        var costs = await _db.Items.Where(i => itemIds.Contains(i.Id))
            .Select(i => new { i.Id, i.AvgCost }).ToListAsync(cancellationToken);

        var value = 0m;
        foreach (var line in lines)
        {
            var cost = costs.FirstOrDefault(c => c.Id == line.ItemId)?.AvgCost ?? 0m;
            value += RoundingPolicy.Money(Math.Abs(line.VarianceQty) * cost);
        }

        return RoundingPolicy.Money(value);
    }
}
