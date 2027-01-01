using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>مرتجع للمورد: بيخصم من المخزون وبيقلّل مستحق المورد في نفس الحركة.</summary>
public sealed record SupplierReturnResult(string ReturnNumber, IReadOnlyList<SupplierReturn> Lines, decimal TotalValue);

/// <summary>سطر عهدة للورشة أو للعامل: الكمية اللي اترجعت واللي اتحولت لاستهلاك.</summary>
public sealed record CustodyLineRequest(int ItemId, decimal Qty);

/// <summary>
/// المرتجع للمورد وعهدة الخامات في الورشة وطلبات الشراء الداخلية.
/// المرتجع بيخصم المخزون ومستحق المورد، والعهدة بتنقل الخامة من المخزن للورشة من غير ما تستهلكها.
/// </summary>
public sealed partial class InventoryService
{
    /// <summary>Returns goods to the supplier: stock down, supplier payable down, one journal entry.</summary>
    public async Task<Result<SupplierReturnResult>> CreateSupplierReturnAsync(int supplierId, int warehouseId,
        int? receiptId, DateOnly returnDate,
        IReadOnlyList<(int ItemId, decimal Qty, decimal UnitCost, string? Reason)> lines,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Stock, PermissionAction.Create))
            return Result.Failure<SupplierReturnResult>(new Error("return.permission", "لا تملك صلاحية تسجيل مرتجع"));
        if (lines.Count == 0)
            return Result.Failure<SupplierReturnResult>(new Error("return.lines", "المرتجع بلا سطور"));

        var supplier = await _db.Suppliers.FirstOrDefaultAsync(s => s.Id == supplierId, cancellationToken);
        if (supplier is null)
            return Result.Failure<SupplierReturnResult>(new Error("return.supplier", "المورد غير موجود"));
        var warehouse = await _db.Warehouses.FirstOrDefaultAsync(w => w.Id == warehouseId, cancellationToken);
        if (warehouse is null)
            return Result.Failure<SupplierReturnResult>(new Error("return.warehouse", "المخزن غير موجود"));

        var allowNegative = await _settings.GetBoolAsync(SettingKeys.AllowNegativeStock, false, cancellationToken);
        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);
        var number = await _numbers.NextAsync(DocumentNumber.SupplierReturn, returnDate.Year, cancellationToken);

        var created = new List<SupplierReturn>();
        var totalValue = 0m;

        // الأصناف وأرصدتها وشحناتها باستعلام لكل نوع بدل ٣ لكل سطر.
        var returnItemIds = lines.Select(l => l.ItemId).Distinct().ToList();
        var returnItems = returnItemIds.Count == 0
            ? new Dictionary<int, Item>()
            : (await _db.Items.Where(i => returnItemIds.Contains(i.Id)).ToListAsync(cancellationToken))
                .ToDictionary(i => i.Id);
        var returnBalances = returnItemIds.Count == 0
            ? new Dictionary<int, StockBalance>()
            : (await _db.StockBalances
                    .Where(b => returnItemIds.Contains(b.ItemId) && b.WarehouseId == warehouseId)
                    .ToListAsync(cancellationToken))
                .ToDictionary(b => b.ItemId);
        var returnBatches = returnItemIds.Count == 0
            ? new Dictionary<int, List<ItemBatch>>()
            : (await _db.ItemBatches
                    .Where(b => returnItemIds.Contains(b.ItemId) && b.WarehouseId == warehouseId && b.QtyRemaining > 0m)
                    .OrderBy(b => b.ExpiryDate ?? DateOnly.MaxValue).ThenBy(b => b.Id)
                    .ToListAsync(cancellationToken))
                .GroupBy(b => b.ItemId)
                .ToDictionary(g => g.Key, g => g.ToList());

        foreach (var (itemId, qty, unitCost, reason) in lines)
        {
            if (qty <= 0m)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<SupplierReturnResult>(new Error("return.qty", "الكمية لازم تكون أكبر من صفر"));
            }

            if (!returnItems.TryGetValue(itemId, out var item))
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<SupplierReturnResult>(new Error("return.item", "الصنف غير موجود"));
            }

            returnBalances.TryGetValue(itemId, out var balance);
            var available = balance?.Qty ?? 0m;
            if (!allowNegative && available < qty)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<SupplierReturnResult>(new Error("return.stock",
                    $"الرصيد غير كافٍ للصنف {item.Name}: المتاح {available} والمطلوب {qty}"));
            }

            var cost = unitCost > 0m ? unitCost : item.AvgCost;
            var value = RoundingPolicy.Money(qty * cost);
            totalValue += value;

            if (balance is not null)
            {
                balance.Qty = RoundingPolicy.Quantity(balance.Qty - qty);
                balance.UpdatedAt = _clock.UtcNow;
            }

            // الشحنة بتتخصم من الأقرب انتهاءً، عشان المرتجع ميسيبش شحنة منتهية في المخزن.
            var batches = returnBatches.TryGetValue(itemId, out var itemBatches)
                ? itemBatches
                : new List<ItemBatch>();
            var left = qty;
            foreach (var batch in batches)
            {
                if (left <= 0m) break;
                var take = Math.Min(batch.QtyRemaining, left);
                batch.QtyRemaining = RoundingPolicy.Quantity(batch.QtyRemaining - take);
                left -= take;
            }

            var row = new SupplierReturn
            {
                ReturnNumber = number,
                ReceiptId = receiptId ?? 0,
                SupplierId = supplierId,
                ItemId = itemId,
                Qty = RoundingPolicy.Quantity(qty),
                UnitCost = cost,
                Reason = reason,
                ReturnDate = returnDate
            };
            _db.SupplierReturns.Add(row);
            created.Add(row);

            _db.StockMovements.Add(new StockMovement
            {
                ItemId = itemId,
                WarehouseId = warehouseId,
                MovementType = "supplier_return",
                Qty = RoundingPolicy.Quantity(-qty),
                UnitCost = cost,
                TotalCost = value,
                ReferenceType = nameof(SupplierReturn),
                ReferenceId = row.Id,
                Reason = reason,
                CreatedAt = _clock.UtcNow,
                CreatedByUserId = _currentUser.UserId
            });
        }

        var payableId = await _posting.ResolveAccountIdAsync(AccountKeys.AccountsPayable, cancellationToken);
        var inventoryId = await _posting.ResolveAccountIdAsync(AccountKeys.Inventory, cancellationToken);
        if (payableId is null || inventoryId is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<SupplierReturnResult>(new Error("return.mapping", "ربط الحسابات غير مكتمل"));
        }

        // قيد مجمّع لسند مرتجع ممكن يكون فيه أكتر من صف ومفيش كيان للسند كله،
        // فالمرجع فاضي والرقم في الوصف هو اللي يتتبع منه.
        var posted = await _posting.PostAsync(new PostJournalRequest(returnDate, new[]
        {
            new JournalLineRequest(payableId.Value, RoundingPolicy.Money(totalValue), 0m, null, $"مرتجع {number}"),
            new JournalLineRequest(inventoryId.Value, 0m, RoundingPolicy.Money(totalValue), null, $"مورد {supplier.Name}")
        }, "system", $"مرتجع للمورد {supplier.Name} — {number}", nameof(SupplierReturn)), cancellationToken);

        if (posted.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<SupplierReturnResult>(posted.Error);
        }

        foreach (var row in created) row.JournalEntryId = posted.Value.Id;
        supplier.Balance = RoundingPolicy.Money(supplier.Balance - RoundingPolicy.Money(totalValue));

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("stock.supplierReturn", nameof(SupplierReturn), number,
            newValueJson: $"supplier={supplierId};value={RoundingPolicy.Money(totalValue)}",
            cancellationToken: cancellationToken);

        return Result.Success(new SupplierReturnResult(number, created, RoundingPolicy.Money(totalValue)));
    }

    /// <summary>
    /// Issues material to a workshop or a worker as custody: it leaves the warehouse but is still
    /// inventory value, so no expense is posted until it is consumed.
    /// </summary>
    public async Task<Result<WorkshopCustody>> CreateCustodyAsync(int warehouseId, string custodianName,
        DateOnly issueDate, IReadOnlyList<CustodyLineRequest> lines, string? notes = null,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Stock, PermissionAction.Create))
            return Result.Failure<WorkshopCustody>(new Error("custody.permission", "لا تملك صلاحية تسجيل عهدة"));

        var custodianClear = await EnsureCustodianClearAsync(custodianName, cancellationToken);
        if (custodianClear.IsFailure)
            return Result.Failure<WorkshopCustody>(custodianClear.Error);
        if (string.IsNullOrWhiteSpace(custodianName))
            return Result.Failure<WorkshopCustody>(new Error("custody.custodian", "اسم الورشة أو العامل مطلوب"));
        if (lines.Count == 0)
            return Result.Failure<WorkshopCustody>(new Error("custody.lines", "العهدة بلا سطور"));

        var warehouse = await _db.Warehouses.FirstOrDefaultAsync(w => w.Id == warehouseId, cancellationToken);
        if (warehouse is null)
            return Result.Failure<WorkshopCustody>(new Error("custody.warehouse", "المخزن غير موجود"));

        var allowNegative = await _settings.GetBoolAsync(SettingKeys.AllowNegativeStock, false, cancellationToken);
        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);
        var number = await _numbers.NextAsync(DocumentNumber.WorkshopCustody, issueDate.Year, cancellationToken);

        var custody = new WorkshopCustody
        {
            CustodyNumber = number,
            WarehouseId = warehouseId,
            CustodianName = custodianName.Trim(),
            IssueDate = issueDate,
            Status = "open",
            Notes = notes,
            CreatedByUserId = _currentUser.UserId,
            CreatedAt = _clock.UtcNow
        };

        // أصناف العهدة وأرصدتها باستعلامين بدل استعلامين لكل سطر.
        var custodyItemIds = lines.Select(l => l.ItemId).Distinct().ToList();
        var custodyItems = custodyItemIds.Count == 0
            ? new Dictionary<int, Item>()
            : (await _db.Items.Where(i => custodyItemIds.Contains(i.Id)).ToListAsync(cancellationToken))
                .ToDictionary(i => i.Id);
        var custodyBalances = custodyItemIds.Count == 0
            ? new Dictionary<int, StockBalance>()
            : (await _db.StockBalances
                    .Where(b => custodyItemIds.Contains(b.ItemId) && b.WarehouseId == warehouseId)
                    .ToListAsync(cancellationToken))
                .ToDictionary(b => b.ItemId);

        foreach (var line in lines)
        {
            if (line.Qty <= 0m)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<WorkshopCustody>(new Error("custody.qty", "الكمية لازم تكون أكبر من صفر"));
            }

            if (!custodyItems.TryGetValue(line.ItemId, out var item))
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<WorkshopCustody>(new Error("custody.item", "الصنف غير موجود"));
            }

            custodyBalances.TryGetValue(line.ItemId, out var balance);
            var available = balance?.Qty ?? 0m;
            if (!allowNegative && available < line.Qty)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<WorkshopCustody>(new Error("custody.stock",
                    $"الرصيد غير كافٍ للصنف {item.Name}: المتاح {available} والمطلوب {line.Qty}"));
            }

            if (balance is not null)
            {
                balance.Qty = RoundingPolicy.Quantity(balance.Qty - line.Qty);
                balance.UpdatedAt = _clock.UtcNow;
            }

            custody.Lines.Add(new WorkshopCustodyLine
            {
                ItemId = line.ItemId,
                Qty = RoundingPolicy.Quantity(line.Qty),
                UnitCost = item.AvgCost
            });

            _db.StockMovements.Add(new StockMovement
            {
                ItemId = line.ItemId,
                WarehouseId = warehouseId,
                MovementType = "custody_out",
                Qty = RoundingPolicy.Quantity(-line.Qty),
                UnitCost = item.AvgCost,
                TotalCost = RoundingPolicy.Money(line.Qty * item.AvgCost),
                ReferenceType = nameof(WorkshopCustody),
                Reason = custodianName.Trim(),
                CreatedAt = _clock.UtcNow,
                CreatedByUserId = _currentUser.UserId
            });
        }

        _db.WorkshopCustodies.Add(custody);
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("stock.custody.create", nameof(WorkshopCustody), custody.Id.ToString(),
            newValueJson: $"custodian={custodianName};lines={custody.Lines.Count}",
            cancellationToken: cancellationToken);

        return Result.Success(custody);
    }

    /// <summary>Returns custody material to the warehouse: stock comes back, nothing is expensed.</summary>
    public async Task<Result<WorkshopCustody>> ReturnCustodyAsync(int custodyId,
        IReadOnlyList<(int LineId, decimal Qty)> lines, CancellationToken cancellationToken = default)
    {
        var custody = await _db.WorkshopCustodies.Include(c => c.Lines)
            .FirstOrDefaultAsync(c => c.Id == custodyId, cancellationToken);
        if (custody is null)
            return Result.Failure<WorkshopCustody>(new Error("custody.missing", "العهدة غير موجودة"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        // أرصدة أصناف العهدة باستعلام واحد بدل استعلام لكل سطر إرجاع.
        var returnLineItemIds = lines
            .Select(x => custody.Lines.FirstOrDefault(l => l.Id == x.LineId)?.ItemId)
            .Where(id => id is not null).Select(id => id!.Value).Distinct().ToList();
        var custodyReturnBalances = returnLineItemIds.Count == 0
            ? new Dictionary<int, StockBalance>()
            : (await _db.StockBalances
                    .Where(b => returnLineItemIds.Contains(b.ItemId) && b.WarehouseId == custody.WarehouseId)
                    .ToListAsync(cancellationToken))
                .ToDictionary(b => b.ItemId);

        foreach (var (lineId, qty) in lines)
        {
            if (qty <= 0m) continue;
            var line = custody.Lines.FirstOrDefault(l => l.Id == lineId);
            if (line is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<WorkshopCustody>(new Error("custody.line", "سطر العهدة غير موجود"));
            }

            var open = RoundingPolicy.Quantity(line.Qty - line.ReturnedQty - line.ConsumedQty);
            if (qty > open)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<WorkshopCustody>(new Error("custody.open",
                    $"الكمية المفتوحة في العهدة {open} والمطلوب إرجاعه {qty}"));
            }

            line.ReturnedQty = RoundingPolicy.Quantity(line.ReturnedQty + qty);

            if (!custodyReturnBalances.TryGetValue(line.ItemId, out var balance))
            {
                balance = new StockBalance
                {
                    ItemId = line.ItemId, WarehouseId = custody.WarehouseId, Qty = 0m, UpdatedAt = _clock.UtcNow
                };
                _db.StockBalances.Add(balance);
                custodyReturnBalances[line.ItemId] = balance;
            }

            balance.Qty = RoundingPolicy.Quantity(balance.Qty + qty);
            balance.UpdatedAt = _clock.UtcNow;

            _db.StockMovements.Add(new StockMovement
            {
                ItemId = line.ItemId,
                WarehouseId = custody.WarehouseId,
                MovementType = "custody_return",
                Qty = RoundingPolicy.Quantity(qty),
                UnitCost = line.UnitCost,
                TotalCost = RoundingPolicy.Money(qty * line.UnitCost),
                ReferenceType = nameof(WorkshopCustody),
                ReferenceId = custody.Id,
                Reason = custody.CustodianName,
                CreatedAt = _clock.UtcNow,
                CreatedByUserId = _currentUser.UserId
            });
        }

        if (custody.Lines.All(l => RoundingPolicy.Quantity(l.Qty - l.ReturnedQty - l.ConsumedQty) <= 0m))
        {
            custody.Status = "closed";
        }

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(custody);
    }

    /// <summary>Consumes custody material: it becomes cost of goods, and the inventory value leaves.</summary>
    public async Task<Result<WorkshopCustody>> ConsumeCustodyAsync(int custodyId,
        IReadOnlyList<(int LineId, decimal Qty)> lines, CancellationToken cancellationToken = default)
    {
        var custody = await _db.WorkshopCustodies.Include(c => c.Lines)
            .FirstOrDefaultAsync(c => c.Id == custodyId, cancellationToken);
        if (custody is null)
            return Result.Failure<WorkshopCustody>(new Error("custody.missing", "العهدة غير موجودة"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);
        var value = 0m;

        foreach (var (lineId, qty) in lines)
        {
            if (qty <= 0m) continue;
            var line = custody.Lines.FirstOrDefault(l => l.Id == lineId);
            if (line is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<WorkshopCustody>(new Error("custody.line", "سطر العهدة غير موجود"));
            }

            var open = RoundingPolicy.Quantity(line.Qty - line.ReturnedQty - line.ConsumedQty);
            if (qty > open)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<WorkshopCustody>(new Error("custody.open",
                    $"الكمية المفتوحة في العهدة {open} والمطلوب استهلاكه {qty}"));
            }

            line.ConsumedQty = RoundingPolicy.Quantity(line.ConsumedQty + qty);
            var lineValue = RoundingPolicy.Money(qty * line.UnitCost);
            value += lineValue;

            _db.StockMovements.Add(new StockMovement
            {
                ItemId = line.ItemId,
                WarehouseId = custody.WarehouseId,
                MovementType = "custody_consume",
                Qty = RoundingPolicy.Quantity(-qty),
                UnitCost = line.UnitCost,
                TotalCost = lineValue,
                ReferenceType = nameof(WorkshopCustody),
                ReferenceId = custody.Id,
                Reason = custody.CustodianName,
                CreatedAt = _clock.UtcNow,
                CreatedByUserId = _currentUser.UserId
            });
        }

        if (value > 0m)
        {
            var cogsId = await _posting.ResolveAccountIdAsync(AccountKeys.CostOfGoodsSold, cancellationToken);
            var inventoryId = await _posting.ResolveAccountIdAsync(AccountKeys.Inventory, cancellationToken);
            if (cogsId is null || inventoryId is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<WorkshopCustody>(new Error("custody.mapping", "ربط الحسابات غير مكتمل"));
            }

            var posted = await _posting.PostAsync(new PostJournalRequest(_clock.Today, new[]
            {
                new JournalLineRequest(cogsId.Value, RoundingPolicy.Money(value), 0m, null,
                    $"استهلاك عهدة {custody.CustodyNumber}"),
                new JournalLineRequest(inventoryId.Value, 0m, RoundingPolicy.Money(value), null, custody.CustodianName)
            }, "system", $"استهلاك عهدة {custody.CustodianName}", nameof(WorkshopCustody), custody.Id), cancellationToken);

            if (posted.IsFailure)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<WorkshopCustody>(posted.Error);
            }
        }

        if (custody.Lines.All(l => RoundingPolicy.Quantity(l.Qty - l.ReturnedQty - l.ConsumedQty) <= 0m))
        {
            custody.Status = "closed";
        }

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(custody);
    }
}
