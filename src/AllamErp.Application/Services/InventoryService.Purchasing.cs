using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>سطر استلام على أمر شراء: الكميات الفعلية وسعر الفاتورة وتاريخ الصلاحية.</summary>
public sealed record PoReceiptLineRequest(int PoLineId, decimal ReceivedQty, decimal AcceptedQty,
    decimal RejectedQty, decimal UnitPrice, string? RejectReason = null, string? LotNo = null,
    DateOnly? ExpiryDate = null);

/// <summary>نتيجة مطابقة فاتورة المورد بأمر الشراء.</summary>
public sealed record SupplierInvoiceMatch(SupplierBill Bill, decimal ReceivedValue, decimal InvoiceValue,
    decimal PriceVariance, decimal ReceivedQty, decimal InvoicedQty);

/// <summary>
/// أوامر الشراء والاستلام الجزئي وفاتورة المورد.
/// الاستلام بيتسجّل على الكميات اللي وصلت بس، والباقي بيفضل مستني على الأمر.
/// </summary>
public sealed partial class InventoryService
{
    /// <summary>Creates a purchase order with its lines. The number comes from the sequence, never the clock.</summary>
    public async Task<Result<PurchaseOrder>> CreatePurchaseOrderAsync(int supplierId, DateOnly orderDate,
        DateOnly? expectedDate, int? productionOrderId, string? followUpOwner, string status,
        IReadOnlyList<(int ItemId, decimal Qty, decimal UnitPrice, decimal VatRatePct)> lines,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Purchases, PermissionAction.Create))
            return Result.Failure<PurchaseOrder>(new Error("po.permission", "لا تملك صلاحية إنشاء أمر شراء"));
        if (lines.Count == 0)
            return Result.Failure<PurchaseOrder>(new Error("po.lines", "أمر الشراء بلا سطور"));

        var supplier = await _db.Suppliers.FirstOrDefaultAsync(s => s.Id == supplierId && !s.IsDeleted, cancellationToken);
        if (supplier is null)
            return Result.Failure<PurchaseOrder>(new Error("po.supplier", "المورد غير موجود"));

        if (productionOrderId is not null)
        {
            var order = await _db.ProductionOrders.AsNoTracking()
                .FirstOrDefaultAsync(o => o.Id == productionOrderId && !o.IsDeleted, cancellationToken);
            if (order is null)
                return Result.Failure<PurchaseOrder>(new Error("po.production", "أمر الإنتاج غير موجود"));
        }

        var number = await _numbers.NextAsync(DocumentNumber.PurchaseOrder, orderDate.Year, cancellationToken);
        var po = new PurchaseOrder
        {
            PoNumber = number,
            SupplierId = supplierId,
            OrderDate = orderDate,
            ExpectedDate = expectedDate,
            ProductionOrderId = productionOrderId,
            FollowUpOwner = string.IsNullOrWhiteSpace(followUpOwner) ? null : followUpOwner.Trim(),
            Status = string.IsNullOrWhiteSpace(status) ? "draft" : status,
            CreatedAt = _clock.UtcNow
        };

        // أصناف أمر الشراء باستعلام واحد بدل استعلام لكل سطر.
        var poItemIds = lines.Select(l => l.ItemId).Distinct().ToList();
        var poItems = poItemIds.Count == 0
            ? new Dictionary<int, Item>()
            : (await _db.Items.Where(i => poItemIds.Contains(i.Id) && !i.IsDeleted)
                    .ToListAsync(cancellationToken))
                .ToDictionary(i => i.Id);

        foreach (var (itemId, qty, unitPrice, vatRatePct) in lines)
        {
            if (qty <= 0m)
                return Result.Failure<PurchaseOrder>(new Error("po.qty", "الكمية لازم تكون أكبر من صفر"));
            if (unitPrice < 0m)
                return Result.Failure<PurchaseOrder>(new Error("po.price", "السعر لا يكون سالبًا"));

            if (!poItems.TryGetValue(itemId, out var item))
                return Result.Failure<PurchaseOrder>(new Error("po.item", "الصنف غير موجود"));

            po.Lines.Add(new PurchaseOrderLine
            {
                ItemId = itemId,
                Qty = RoundingPolicy.Quantity(qty),
                UnitPrice = RoundingPolicy.Money(unitPrice),
                VatRatePct = RoundingPolicy.Percent(vatRatePct)
            });
        }

        var subtotal = po.Lines.Sum(l => RoundingPolicy.Money(l.Qty * l.UnitPrice));
        var vat = po.Lines.Sum(l => RoundingPolicy.Money(l.Qty * l.UnitPrice * l.VatRatePct / 100m));
        po.Subtotal = RoundingPolicy.Money(subtotal);
        po.VatAmount = RoundingPolicy.Money(vat);
        po.Total = RoundingPolicy.Money(po.Subtotal + po.VatAmount);

        _db.PurchaseOrders.Add(po);
        await _db.SaveChangesAsync(cancellationToken);

        // ملخص «آخر سعر»: الأمر الجديد بيسجّل آخر سعر لكل صنف عنده (الأحدث بيغلب).
        // بيتعمل هنا مباشرة (مش عن طريق حقن اختياري) عشان أي مسار بيحفظ أمر يحدّث الملخص،
        // حتى في الاختبارات والأدوات اللي بتبني الخدمة بإيدها.
        await new SupplierPriceIndex(_db, _clock).ApplyAsync(supplierId, orderDate,
            po.Lines.Select(l => (l.ItemId, l.UnitPrice, l.Id)), cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);

        // أمر الشراء فوق حد المبلغ بيتحوّل تلقائيًا لطلب موافقة (بند ١٠٣).
        var threshold = await _settings.GetDecimalAsync(PurchaseApproval.ThresholdKey, 0m, cancellationToken);
        if (threshold > 0m && po.Total >= threshold && po.Status != "pending_approval")
        {
            po.Status = "pending_approval";
            var request = await _approvals.RequestAsync(PurchaseApproval.ActionKey, nameof(PurchaseOrder),
                po.Id.ToString(), $"total={po.Total}", $"أمر شراء {po.PoNumber} فوق حد الاعتماد {threshold}",
                cancellationToken);
            if (request.IsSuccess) po.ApprovalRequestId = request.Value.Id;
            await _db.SaveChangesAsync(cancellationToken);
        }

        await _audit.WriteAsync("purchase.order.create", nameof(PurchaseOrder), po.Id.ToString(),
            newValueJson: $"supplier={supplierId};total={po.Total};lines={po.Lines.Count};status={po.Status}",
            cancellationToken: cancellationToken);

        return Result.Success(po);
    }

    /// <summary>
    /// Receives part of a purchase order at the actual delivered quantities and prices.
    /// Only what arrived moves stock and cost; the rest stays open on the order.
    /// </summary>
    public async Task<Result<GoodsReceipt>> ReceiveAgainstPoAsync(int poId, int warehouseId, DateOnly receiptDate,
        decimal landedCostTotal, IReadOnlyList<PoReceiptLineRequest> lines, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Purchases, PermissionAction.Create))
            return Result.Failure<GoodsReceipt>(new Error("receipt.permission", "لا تملك صلاحية تسجيل استلام"));
        if (lines.Count == 0)
            return Result.Failure<GoodsReceipt>(new Error("receipt.lines", "الاستلام بلا سطور"));

        var po = await _db.PurchaseOrders.Include(p => p.Lines)
            .FirstOrDefaultAsync(p => p.Id == poId && !p.IsDeleted, cancellationToken);
        if (po is null)
            return Result.Failure<GoodsReceipt>(new Error("receipt.po", "أمر الشراء غير موجود"));
        if (po.Status == "cancelled")
            return Result.Failure<GoodsReceipt>(new Error("receipt.cancelled", "أمر الشراء ملغي"));

        var supplier = await _db.Suppliers.FirstOrDefaultAsync(s => s.Id == po.SupplierId, cancellationToken);
        var warehouse = await _db.Warehouses.FirstOrDefaultAsync(w => w.Id == warehouseId, cancellationToken);
        if (supplier is null || warehouse is null)
            return Result.Failure<GoodsReceipt>(new Error("receipt.master", "المورد أو المخزن غير موجود"));

        if (lines.All(l => RoundingPolicy.Quantity(l.ReceivedQty) <= 0m))

            return Result.Failure<GoodsReceipt>(new Error("receipt.empty",

                "السند مفيهوش كمية — اكتب كمية أو ألغِ السند"));

        foreach (var line in lines)
        {
            if (line.AcceptedQty < 0m || line.RejectedQty < 0m || line.UnitPrice < 0m)
                return Result.Failure<GoodsReceipt>(new Error("receipt.values", "الكميات والأسعار لا تكون سالبة"));
            if (RoundingPolicy.Quantity(line.AcceptedQty + line.RejectedQty) != RoundingPolicy.Quantity(line.ReceivedQty))
                return Result.Failure<GoodsReceipt>(new Error("receipt.received", "الكمية المستلمة لا تساوي المقبول + المرفوض"));

            var poLine = po.Lines.FirstOrDefault(l => l.Id == line.PoLineId);
            if (poLine is null)
                return Result.Failure<GoodsReceipt>(new Error("receipt.line", "سطر أمر الشراء غير موجود"));

            var remaining = RoundingPolicy.Quantity(poLine.Qty - poLine.ReceivedQty);
            if (RoundingPolicy.Quantity(line.ReceivedQty) > remaining)
                return Result.Failure<GoodsReceipt>(new Error("receipt.over",
                    $"الكمية المستلمة أكبر من الباقي على الأمر: الباقي {remaining} والمستلم {line.ReceivedQty}"));
        }

        if (landedCostTotal < 0m)
            return Result.Failure<GoodsReceipt>(new Error("receipt.landed", "التكلفة الإضافية لا تكون سالبة"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);
        var number = await _numbers.NextAsync(DocumentNumber.GoodsReceipt, receiptDate.Year, cancellationToken);

        var receipt = new GoodsReceipt
        {
            ReceiptNumber = number,
            PoId = po.Id,
            SupplierId = supplier.Id,
            ReceiptDate = receiptDate,
            LandedCostTotal = RoundingPolicy.Money(landedCostTotal),
            Status = "posted",
            CreatedAt = _clock.UtcNow
        };
        _db.GoodsReceipts.Add(receipt);
        await _db.SaveChangesAsync(cancellationToken);

        var goodsValue = lines.Sum(l => RoundingPolicy.Money(l.AcceptedQty * l.UnitPrice));
        var allocated = 0m;

        // الأصناف وأرصدتها باستعلامين بدل استعلامين لكل سطر.
        // (الـSaveChanges جوه اللوب مش نطاقي — وكيل تاني شايله.)
        var receiptItemIds = lines
            .Select(l => po.Lines.FirstOrDefault(p => p.Id == l.PoLineId)?.ItemId)
            .Where(id => id is not null).Select(id => id!.Value).Distinct().ToList();
        var receiptItems = receiptItemIds.Count == 0
            ? new Dictionary<int, Item>()
            : (await _db.Items.Where(i => receiptItemIds.Contains(i.Id)).ToListAsync(cancellationToken))
                .ToDictionary(i => i.Id);
        var receiptBalances = receiptItemIds.Count == 0
            ? new Dictionary<int, StockBalance>()
            : (await _db.StockBalances
                    .Where(b => receiptItemIds.Contains(b.ItemId) && b.WarehouseId == warehouse.Id)
                    .ToListAsync(cancellationToken))
                .ToDictionary(b => b.ItemId);

        // كمية الصنف في **كل** المخازن قبل الاستلام — هي اللي متوسط الصنف بيتحسب عليها.
        // قبل كده كان بياخد كمية المخزن المستلِم، فاستلام في مخزن تاني كان بيمسح كمية
        // المخزن الأول من المعادلة (٥٠×٨٠ + ٥٠×١٢٠ كان يطلع ١٢٠ مش ١٠٠).
        var itemQtyBefore = receiptItemIds.Count == 0
            ? new Dictionary<int, decimal>()
            : await _db.StockBalances
                .Where(b => receiptItemIds.Contains(b.ItemId))
                .GroupBy(b => b.ItemId)
                .Select(g => new { ItemId = g.Key, Qty = g.Sum(b => b.Qty) })
                .ToDictionaryAsync(x => x.ItemId, x => x.Qty, cancellationToken);

        // سطور الاستلام بتتضاف كلها مرة واحدة، وبعديها الدفعات، وبعديها الحركات:
        // كل سطر كان بياخد قفل كتابة لوحده (استلام ٢٠٠ سطر = ٤٠٠+ عملية حفظ)،
        // والمعاملة واحدة فالناتج نفسه بالظبط — بس الكتابة بتحصل ٤ مرات بدل ٤٠٠.
        var receiptLines = new List<GoodsReceiptLine>(lines.Count);
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var poLine = po.Lines.First(l => l.Id == line.PoLineId);
            var lineValue = RoundingPolicy.Money(line.AcceptedQty * line.UnitPrice);
            var share = goodsValue > 0m
                ? (i == lines.Count - 1
                    ? RoundingPolicy.Money(landedCostTotal - allocated)
                    : RoundingPolicy.Money(landedCostTotal * lineValue / goodsValue))
                : 0m;
            allocated += share;

            var receiptLine = new GoodsReceiptLine
            {
                ReceiptId = receipt.Id,
                ItemId = poLine.ItemId,
                ReceivedQty = RoundingPolicy.Quantity(line.ReceivedQty),
                AcceptedQty = RoundingPolicy.Quantity(line.AcceptedQty),
                RejectedQty = RoundingPolicy.Quantity(line.RejectedQty),
                RejectReason = line.RejectReason,
                UnitPrice = RoundingPolicy.Money(line.UnitPrice),
                AllocatedLandedCost = share,
                LotNo = line.LotNo,
                ExpiryDate = line.ExpiryDate
            };
            receiptLines.Add(receiptLine);
            _db.GoodsReceiptLines.Add(receiptLine);
        }

        await _db.SaveChangesAsync(cancellationToken);

        // الدفعات محتاجة رقم سطر الاستلام اللي اتولد فوق، والحركات محتاجة رقم الدفعة —
        // فالحفظ التاني بيدي أرقام الدفعات قبل ما الحركات تتضاف.
        var movements = new List<(int ItemId, decimal AcceptedQty, decimal UnitCost, decimal TotalCost, ItemBatch? Batch)>(lines.Count);
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var poLine = po.Lines.First(l => l.Id == line.PoLineId);
            poLine.ReceivedQty = RoundingPolicy.Quantity(poLine.ReceivedQty + line.ReceivedQty);
            if (line.AcceptedQty <= 0m) continue;

            if (!receiptItems.TryGetValue(poLine.ItemId, out var item))
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<GoodsReceipt>(new Error("receipt.item", "أحد الأصناف غير موجود"));
            }

            var landedUnitCost = RoundingPolicy.Money(line.UnitPrice + (receiptLines[i].AllocatedLandedCost / line.AcceptedQty));
            if (!receiptBalances.TryGetValue(item.Id, out var balance))
            {
                balance = new StockBalance { ItemId = item.Id, WarehouseId = warehouse.Id, Qty = 0m, UpdatedAt = _clock.UtcNow };
                _db.StockBalances.Add(balance);
                receiptBalances[item.Id] = balance;
            }

            // متوسط المخزن (balance.AvgCost) كان بينزل null على طول: الكود بيكتب متوسط الصنف
            // والكمية بس. فأي قارئ بياخد balance.AvgCost ?? item.AvgCost كان بيقع على متوسط
            // الصنف العام — مع مخزن واحد الرقم بيطلع صح بالغلط، وبمخزنين بأسعار مختلفة بيطلع غلط.
            // الكيان نفسه بيقول إن العمود بيتحدّث مع كل استلام (Inventory.cs).
            balance.AvgCost = WacCalculator.NewAverage(balance.Qty, balance.AvgCost ?? item.AvgCost,
                line.AcceptedQty, landedUnitCost);
            // متوسط الصنف بالكمية القديمة للصنف كله (كل المخازن)، ومتوسط المخزن بكمية المخزن.
            var itemQtyOld = itemQtyBefore.TryGetValue(item.Id, out var known) ? known : 0m;
            item.AvgCost = WacCalculator.NewAverage(itemQtyOld, item.AvgCost, line.AcceptedQty, landedUnitCost);
            itemQtyBefore[item.Id] = itemQtyOld + line.AcceptedQty;
            balance.Qty = RoundingPolicy.Quantity(balance.Qty + line.AcceptedQty);
            balance.UpdatedAt = _clock.UtcNow;

            ItemBatch? batch = null;
            if (!string.IsNullOrWhiteSpace(line.LotNo) || line.ExpiryDate is not null)
            {
                batch = new ItemBatch
                {
                    ItemId = item.Id,
                    WarehouseId = warehouse.Id,
                    LotNo = string.IsNullOrWhiteSpace(line.LotNo) ? number : line.LotNo.Trim(),
                    ExpiryDate = line.ExpiryDate,
                    QtyReceived = RoundingPolicy.Quantity(line.AcceptedQty),
                    QtyRemaining = RoundingPolicy.Quantity(line.AcceptedQty),
                    UnitCost = landedUnitCost,
                    SupplierId = supplier.Id,
                    GoodsReceiptLineId = receiptLines[i].Id,
                    CreatedAt = _clock.UtcNow
                };
                _db.ItemBatches.Add(batch);
            }

            movements.Add((item.Id, RoundingPolicy.Quantity(line.AcceptedQty), landedUnitCost,
                RoundingPolicy.Money(line.AcceptedQty * landedUnitCost), batch));
        }

        if (movements.Any(m => m.Batch is not null))
            await _db.SaveChangesAsync(cancellationToken);

        foreach (var movement in movements)
        {
            _db.StockMovements.Add(new StockMovement
            {
                ItemId = movement.ItemId,
                WarehouseId = warehouse.Id,
                MovementType = "in",
                Qty = movement.AcceptedQty,
                UnitCost = movement.UnitCost,
                TotalCost = movement.TotalCost,
                BatchId = movement.Batch?.Id,
                ReferenceType = nameof(GoodsReceipt),
                ReferenceId = receipt.Id,
                CreatedAt = _clock.UtcNow,
                CreatedByUserId = _currentUser.UserId
            });
        }

        po.Status = po.Lines.All(l => RoundingPolicy.Quantity(l.Qty - l.ReceivedQty) <= 0m)
            ? "received"
            : "partially_received";

        var inventoryId = await _posting.ResolveAccountIdAsync(AccountKeys.Inventory, cancellationToken);
        var payableId = await _posting.ResolveAccountIdAsync(AccountKeys.AccountsPayable, cancellationToken);
        if (inventoryId is null || payableId is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<GoodsReceipt>(new Error("receipt.mapping", "ربط الحسابات غير مكتمل"));
        }

        var totalValue = RoundingPolicy.Money(goodsValue + landedCostTotal);
        // استلام كله مرفوض (مفيش كمية مقبولة ولا تكلفة إضافية) قيمته صفر: بيتسجل بالرفض من غير قيد،
        // بدل ما محرك القيود يرفضه برسالة إنجليزية ويمنع تسجيل الرفض خالص.
        if (totalValue > 0m)
        {
            var posted = await _posting.PostAsync(new PostJournalRequest(receiptDate, new[]
            {
                new JournalLineRequest(inventoryId.Value, totalValue, 0m, null, $"استلام {number}"),
                new JournalLineRequest(payableId.Value, 0m, totalValue, null, $"مورد {supplier.Name}")
            }, "system", $"استلام خامات {po.PoNumber}", nameof(GoodsReceipt), receipt.Id), cancellationToken);

            if (posted.IsFailure)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<GoodsReceipt>(posted.Error);
            }

            receipt.JournalEntryId = posted.Value.Id;
            supplier.Balance = RoundingPolicy.Money(supplier.Balance + totalValue);
        }

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("purchase.receipt", nameof(GoodsReceipt), receipt.Id.ToString(),
            newValueJson: $"po={po.PoNumber};value={totalValue};status={po.Status}",
            cancellationToken: cancellationToken);

        return Result.Success(receipt);
    }

    /// <summary>
    /// Records the supplier invoice and matches it against what was actually received on the order.
    /// Receipt already posted inventory against the payable, so only the price difference is posted here.
    /// </summary>
    public async Task<Result<SupplierInvoiceMatch>> CreateSupplierInvoiceAsync(int supplierId, int? poId,
        string billNumber, DateOnly billDate, DateOnly? dueDate, decimal invoiceValue,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Purchases, PermissionAction.Create))
            return Result.Failure<SupplierInvoiceMatch>(new Error("bill.permission", "لا تملك صلاحية تسجيل فاتورة مورد"));
        if (string.IsNullOrWhiteSpace(billNumber))
            return Result.Failure<SupplierInvoiceMatch>(new Error("bill.number", "رقم فاتورة المورد مطلوب"));
        if (invoiceValue <= 0m)
            return Result.Failure<SupplierInvoiceMatch>(new Error("bill.value", "قيمة الفاتورة لازم تكون أكبر من صفر"));

        var supplier = await _db.Suppliers.FirstOrDefaultAsync(s => s.Id == supplierId && !s.IsDeleted, cancellationToken);
        if (supplier is null)
            return Result.Failure<SupplierInvoiceMatch>(new Error("bill.supplier", "المورد غير موجود"));

        var exists = await _db.SupplierBills.AnyAsync(b => b.SupplierId == supplierId && b.BillNumber == billNumber.Trim(),
            cancellationToken);
        if (exists)
            return Result.Failure<SupplierInvoiceMatch>(new Error("bill.duplicate", "فاتورة بنفس الرقم مسجلة للمورد"));

        var receivedValue = 0m;
        var receivedQty = 0m;
        if (poId is not null)
        {
            var po = await _db.PurchaseOrders.AsNoTracking().FirstOrDefaultAsync(p => p.Id == poId, cancellationToken);
            if (po is null)
                return Result.Failure<SupplierInvoiceMatch>(new Error("bill.po", "أمر الشراء غير موجود"));

            var receiptLines = await (
                from line in _db.GoodsReceiptLines.AsNoTracking()
                join receipt in _db.GoodsReceipts.AsNoTracking() on line.ReceiptId equals receipt.Id
                where receipt.PoId == poId
                select new { line.AcceptedQty, line.UnitPrice, line.AllocatedLandedCost }).ToListAsync(cancellationToken);

            receivedValue = RoundingPolicy.Money(receiptLines.Sum(l => l.AcceptedQty * l.UnitPrice + l.AllocatedLandedCost));
            receivedQty = RoundingPolicy.Quantity(receiptLines.Sum(l => l.AcceptedQty));
        }

        var variance = RoundingPolicy.Money(invoiceValue - receivedValue);
        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        var bill = new SupplierBill
        {
            BillNumber = billNumber.Trim(),
            SupplierId = supplierId,
            BillDate = billDate,
            DueDate = dueDate,
            Subtotal = RoundingPolicy.Money(invoiceValue),
            VatAmount = 0m,
            VatTreatment = "standard",
            Total = RoundingPolicy.Money(invoiceValue),
            PaidAmount = 0m,
            Status = "open",
            CreatedAt = _clock.UtcNow
        };

        IReadOnlyList<JournalLineRequest>? varianceLines = null;
        if (variance != 0m)
        {
            var inventoryId = await _posting.ResolveAccountIdAsync(AccountKeys.Inventory, cancellationToken);
            var payableId = await _posting.ResolveAccountIdAsync(AccountKeys.AccountsPayable, cancellationToken);
            if (inventoryId is null || payableId is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<SupplierInvoiceMatch>(new Error("bill.mapping", "ربط الحسابات غير مكتمل"));
            }

            varianceLines = variance > 0m
                ? new[]
                {
                    new JournalLineRequest(inventoryId.Value, RoundingPolicy.Money(variance), 0m, null, $"فرق فاتورة {bill.BillNumber}"),
                    new JournalLineRequest(payableId.Value, 0m, RoundingPolicy.Money(variance), null, supplier.Name)
                }
                : new[]
                {
                    new JournalLineRequest(payableId.Value, RoundingPolicy.Money(-variance), 0m, null, supplier.Name),
                    new JournalLineRequest(inventoryId.Value, 0m, RoundingPolicy.Money(-variance), null, $"فرق فاتورة {bill.BillNumber}")
                };
        }

        // الفاتورة بتتحفظ قبل الترحيل عشان القيد ياخد رقمها كمرجع — القيد المرحّل مايتعدلش بعد كده.
        _db.SupplierBills.Add(bill);
        await _db.SaveChangesAsync(cancellationToken);

        if (varianceLines is not null)
        {
            var posted = await _posting.PostAsync(new PostJournalRequest(billDate, varianceLines, "system",
                $"مطابقة فاتورة مورد {supplier.Name} — {bill.BillNumber}", nameof(SupplierBill), bill.Id), cancellationToken);
            if (posted.IsFailure)
            {
                await transaction.RollbackAsync(cancellationToken);
                // الفاتورة رجعت في القاعدة والكيان فاضل متتبَّع بالـId — بيتشال.
                EntityTracker.Detach(_db, bill);
                return Result.Failure<SupplierInvoiceMatch>(posted.Error);
            }

            bill.JournalEntryId = posted.Value.Id;
            bill.Variance = RoundingPolicy.Money(variance);
            supplier.Balance = RoundingPolicy.Money(supplier.Balance + variance);
            await _db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("purchase.supplierBill", nameof(SupplierBill), bill.Id.ToString(),
            newValueJson: $"supplier={supplierId};value={invoiceValue};variance={variance}",
            cancellationToken: cancellationToken);

        return Result.Success(new SupplierInvoiceMatch(bill, receivedValue, RoundingPolicy.Money(invoiceValue),
            variance, receivedQty, 0m));
    }
}
