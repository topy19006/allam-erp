using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>سطر مطابقة ثلاثية: أمر شراء ← استلام ← فاتورة مورد.</summary>
public sealed record ThreeWayMatchLine(int PoLineId, int ItemId, string Sku, string Name, decimal OrderedQty,
    decimal ReceivedQty, decimal InvoicedQty, decimal OrderedPrice, decimal ReceivedPrice, decimal InvoicedPrice)
{
    public decimal QtyVariance => RoundingPolicy.Quantity(InvoicedQty - ReceivedQty);
    public decimal PriceVariance => RoundingPolicy.Money(InvoicedPrice - ReceivedPrice);
    public bool HasVariance => QtyVariance != 0m || PriceVariance != 0m;
}

/// <summary>نتيجة المطابقة الثلاثية لأمر شراء واحد.</summary>
public sealed record ThreeWayMatch(int PoId, string PoNumber, string SupplierName,
    IReadOnlyList<ThreeWayMatchLine> Lines, decimal OrderedValue, decimal ReceivedValue, decimal InvoicedValue)
{
    public decimal TotalVariance => RoundingPolicy.Money(InvoicedValue - ReceivedValue);
    public bool HasVariance => Lines.Any(l => l.HasVariance) || TotalVariance != 0m;
    public string Status => HasVariance ? "variance" : "matched";
}

/// <summary>أمر شراء مستني توريد متأخر.</summary>
public sealed record SupplyDelayAlert(int PoId, string PoNumber, string SupplierName, DateOnly? ExpectedDate,
    int DaysLate, decimal RemainingValue, int RemainingLines);

/// <summary>
/// المشتريات: الاستلام الجزئي بفاتورته، المطابقة الثلاثية، طلب الشراء المجمّع،
/// وموافقات المشتريات فوق حد المبلغ (بنود ١٠٠، ١٠١، ١٠٢، ١٠٣).
/// </summary>
public sealed partial class InventoryService
{
    /// <summary>حد المبلغ اللي فوقه أمر الشراء بيحتاج موافقة، وحد كل دور.</summary>
    public static class PurchaseApproval
    {
        public const string ThresholdKey = "Purchases.ApprovalThreshold";
        public const string ActionKey = "purchase.order.approve";
        public static string RoleLimitKey(string roleName) => $"Purchases.RoleLimit.{roleName}";
    }

    /// <summary>تاريخ التوريد المتفق عليه لسطر أمر شراء — أساس تنبيه التأخير.</summary>
    public async Task<Result> SetLinePromiseDateAsync(int poLineId, DateOnly? expectedDate,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Purchases, PermissionAction.Edit))
            return Result.Failure(new Error("po.permission", "لا تملك صلاحية تعديل أمر الشراء"));

        var line = await _db.PurchaseOrderLines.FirstOrDefaultAsync(l => l.Id == poLineId, cancellationToken);
        if (line is null) return Result.Failure(new Error("po.line", "سطر أمر الشراء غير موجود"));

        line.ExpectedDate = expectedDate;
        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    /// <summary>أوامر الشراء اللي فات تاريخ توريدها ولسه فيها كميات — تنبيه تأخير التوريد.</summary>
    public async Task<IReadOnlyList<SupplyDelayAlert>> SupplyDelayAlertsAsync(DateOnly today,
        CancellationToken cancellationToken = default)
    {
        var pos = await (from po in _db.PurchaseOrders.AsNoTracking()
                         join supplier in _db.Suppliers.AsNoTracking() on po.SupplierId equals supplier.Id
                         where !po.IsDeleted && po.Status != "cancelled" && po.Status != "received"
                         select new { po.Id, po.PoNumber, supplier.Name, po.ExpectedDate }).ToListAsync(cancellationToken);

        if (pos.Count == 0) return Array.Empty<SupplyDelayAlert>();

        var ids = pos.Select(p => p.Id).ToList();
        var lines = await _db.PurchaseOrderLines.AsNoTracking()
            .Where(l => ids.Contains(l.PoId))
            .Select(l => new { l.PoId, l.Qty, l.ReceivedQty, l.UnitPrice, l.ExpectedDate })
            .ToListAsync(cancellationToken);

        var alerts = new List<SupplyDelayAlert>();
        foreach (var po in pos)
        {
            var remaining = lines.Where(l => l.PoId == po.Id)
                .Select(l => new { Qty = l.Qty - l.ReceivedQty, l.UnitPrice, l.ExpectedDate })
                .Where(l => l.Qty > 0m).ToList();
            if (remaining.Count == 0) continue;

            var promise = remaining.Select(l => l.ExpectedDate).Where(d => d is not null)
                .OrderBy(d => d).FirstOrDefault() ?? po.ExpectedDate;
            if (promise is null || promise >= today) continue;

            alerts.Add(new SupplyDelayAlert(po.Id, po.PoNumber, po.Name, promise,
                today.DayNumber - promise.Value.DayNumber,
                RoundingPolicy.Money(remaining.Sum(l => l.Qty * l.UnitPrice)), remaining.Count));
        }

        return alerts.OrderByDescending(a => a.DaysLate).ToList();
    }

    /// <summary>
    /// المطابقة الثلاثية: بيقارن أمر الشراء بالكميات المستلمة فعلاً وبفاتورة المورد،
    /// والفروق في الكمية أو السعر بتظهر سطر بسطر.
    /// </summary>
    public async Task<ThreeWayMatch?> ThreeWayMatchAsync(int poId, CancellationToken cancellationToken = default)
    {
        var po = await _db.PurchaseOrders.AsNoTracking().Include(p => p.Lines)
            .FirstOrDefaultAsync(p => p.Id == poId && !p.IsDeleted, cancellationToken);
        if (po is null) return null;

        var supplier = await _db.Suppliers.AsNoTracking().Where(s => s.Id == po.SupplierId)
            .Select(s => s.Name).FirstOrDefaultAsync(cancellationToken) ?? "—";

        var receipts = await (
            from receipt in _db.GoodsReceipts.AsNoTracking()
            join line in _db.GoodsReceiptLines.AsNoTracking() on receipt.Id equals line.ReceiptId
            where receipt.PoId == poId
            select new { line.ItemId, line.AcceptedQty, line.UnitPrice, line.AllocatedLandedCost })
            .ToListAsync(cancellationToken);

        var bills = await (
            from bill in _db.SupplierBills.AsNoTracking()
            join billLine in _db.SupplierBillLines.AsNoTracking() on bill.Id equals billLine.BillId
            join match in _db.SupplierBillMatches.AsNoTracking() on bill.Id equals match.BillId
            where match.PoId == poId
            select new { billLine.ItemId, billLine.PoLineId, billLine.Qty, billLine.UnitPrice })
            .ToListAsync(cancellationToken);

        var itemIds = po.Lines.Select(l => l.ItemId).Distinct().ToList();
        var items = await _db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id))
            .Select(i => new { i.Id, i.Sku, i.Name }).ToListAsync(cancellationToken);

        var rows = new List<ThreeWayMatchLine>();
        foreach (var line in po.Lines)
        {
            var item = items.FirstOrDefault(i => i.Id == line.ItemId);
            var received = receipts.Where(r => r.ItemId == line.ItemId).ToList();
            var receivedQty = RoundingPolicy.Quantity(received.Sum(r => r.AcceptedQty));
            var receivedPrice = received.Count == 0
                ? 0m
                : RoundingPolicy.Money(received.Sum(r => r.AcceptedQty * r.UnitPrice + r.AllocatedLandedCost)
                                       / (receivedQty == 0m ? 1m : receivedQty));

            var invoiced = bills.Where(b => b.PoLineId == line.Id || (b.PoLineId == null && b.ItemId == line.ItemId)).ToList();
            var invoicedQty = RoundingPolicy.Quantity(invoiced.Sum(b => b.Qty));
            var invoicedPrice = invoiced.Count == 0
                ? 0m
                : RoundingPolicy.Money(invoiced.Sum(b => b.Qty * b.UnitPrice) / (invoicedQty == 0m ? 1m : invoicedQty));

            rows.Add(new ThreeWayMatchLine(line.Id, line.ItemId, item?.Sku ?? "—", item?.Name ?? "—",
                line.Qty, receivedQty, invoicedQty, line.UnitPrice, receivedPrice, invoicedPrice));
        }

        var orderedValue = RoundingPolicy.Money(po.Lines.Sum(l => l.Qty * l.UnitPrice));
        var receivedValue = RoundingPolicy.Money(receipts.Sum(r => r.AcceptedQty * r.UnitPrice + r.AllocatedLandedCost));
        var invoicedValue = RoundingPolicy.Money(bills.Sum(b => b.Qty * b.UnitPrice));

        return new ThreeWayMatch(po.Id, po.PoNumber, supplier, rows, orderedValue, receivedValue, invoicedValue);
    }

    /// <summary>
    /// فاتورة مورد بسطورها مع مطابقة فورية: الفاتورة اللي فيها فروق بتفضل «مستنية مطابقة»
    /// وما بتترحلش للدفاتر غير بعد اعتماد الفرق (بند ١٠١).
    /// </summary>
    public async Task<Result<SupplierBillMatch>> CreateSupplierInvoiceWithLinesAsync(int supplierId, int? poId,
        string billNumber, DateOnly billDate, DateOnly? dueDate,
        IReadOnlyList<(int ItemId, decimal Qty, decimal UnitPrice, int? PoLineId)> lines,
        string? notes = null, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Purchases, PermissionAction.Create))
            return Result.Failure<SupplierBillMatch>(new Error("bill.permission", "لا تملك صلاحية تسجيل فاتورة مورد"));
        if (string.IsNullOrWhiteSpace(billNumber))
            return Result.Failure<SupplierBillMatch>(new Error("bill.number", "رقم فاتورة المورد مطلوب"));
        if (lines.Count == 0)
            return Result.Failure<SupplierBillMatch>(new Error("bill.lines", "الفاتورة بلا سطور"));

        var supplier = await _db.Suppliers.FirstOrDefaultAsync(s => s.Id == supplierId && !s.IsDeleted, cancellationToken);
        if (supplier is null)
            return Result.Failure<SupplierBillMatch>(new Error("bill.supplier", "المورد غير موجود"));

        var duplicate = await _db.SupplierBills.AnyAsync(b => b.SupplierId == supplierId && b.BillNumber == billNumber.Trim(),
            cancellationToken);
        if (duplicate)
            return Result.Failure<SupplierBillMatch>(new Error("bill.duplicate", "فاتورة بنفس الرقم مسجلة للمورد"));

        var invoiceValue = RoundingPolicy.Money(lines.Sum(l => l.Qty * l.UnitPrice));
        if (invoiceValue <= 0m)
            return Result.Failure<SupplierBillMatch>(new Error("bill.value", "قيمة الفاتورة لازم تكون أكبر من صفر"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        var bill = new SupplierBill
        {
            BillNumber = billNumber.Trim(),
            SupplierId = supplierId,
            BillDate = billDate,
            DueDate = dueDate,
            Subtotal = invoiceValue,
            VatAmount = 0m,
            VatTreatment = "standard",
            Total = invoiceValue,
            PaidAmount = 0m,
            Status = "open",
            CreatedAt = _clock.UtcNow
        };
        _db.SupplierBills.Add(bill);
        await _db.SaveChangesAsync(cancellationToken);

        foreach (var (itemId, qty, unitPrice, poLineId) in lines)
        {
            if (qty <= 0m || unitPrice < 0m)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<SupplierBillMatch>(new Error("bill.line", "كمية أو سعر غير صالح في سطور الفاتورة"));
            }

            _db.SupplierBillLines.Add(new SupplierBillLine
            {
                BillId = bill.Id, ItemId = itemId, Qty = RoundingPolicy.Quantity(qty),
                UnitPrice = RoundingPolicy.Money(unitPrice), PoLineId = poLineId
            });
        }

        var match = await BuildMatchAsync(bill, poId, notes, cancellationToken);
        _db.SupplierBillMatches.Add(match);

        // الفاتورة المطابقة بتترحل، والمختلفة بتستنى اعتماد الفرق.
        if (!HasVariance(match))
        {
            var posted = await PostInvoiceVarianceAsync(bill, supplier, 0m, billDate, cancellationToken);
            if (posted.IsFailure)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<SupplierBillMatch>(posted.Error);
            }
        }
        else
        {
            bill.Status = "pending_match";
        }

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("purchase.supplierBill.match", nameof(SupplierBill), bill.Id.ToString(),
            newValueJson: $"po={poId};invoice={invoiceValue};status={match.Status}",
            cancellationToken: cancellationToken);

        return Result.Success(match);
    }

    /// <summary>يعيد حساب مطابقة فاتورة مسجّلة ويحفظ نتيجتها.</summary>
    public async Task<Result<SupplierBillMatch>> MatchSupplierInvoiceAsync(int billId, string? notes = null,
        CancellationToken cancellationToken = default)
    {
        var bill = await _db.SupplierBills.FirstOrDefaultAsync(b => b.Id == billId, cancellationToken);
        if (bill is null) return Result.Failure<SupplierBillMatch>(new Error("bill.missing", "الفاتورة غير موجودة"));

        var existing = await _db.SupplierBillMatches.FirstOrDefaultAsync(m => m.BillId == billId, cancellationToken);
        var poId = existing?.PoId;
        if (existing is not null) _db.SupplierBillMatches.Remove(existing);

        var match = await BuildMatchAsync(bill, poId, notes, cancellationToken);
        _db.SupplierBillMatches.Add(match);
        bill.Status = HasVariance(match) ? "pending_match" : bill.Status;
        await _db.SaveChangesAsync(cancellationToken);

        return Result.Success(match);
    }

    /// <summary>اعتماد فروق المطابقة: بترحّل فرق السعر ويبقى الفاتورة قابلة للسداد.</summary>
    public async Task<Result> ApproveInvoiceVarianceAsync(int billId, string? note = null,
        CancellationToken cancellationToken = default)
    {
        if (!await _approvals.IsApproverAsync(cancellationToken))
            return Result.Failure(new Error("bill.approval", "اعتماد فروق فاتورة المورد للمدير فقط"));

        var bill = await _db.SupplierBills.FirstOrDefaultAsync(b => b.Id == billId, cancellationToken);
        if (bill is null) return Result.Failure(new Error("bill.missing", "الفاتورة غير موجودة"));

        var match = await _db.SupplierBillMatches.OrderByDescending(m => m.Id)
            .FirstOrDefaultAsync(m => m.BillId == billId, cancellationToken);
        if (match is null) return Result.Failure(new Error("bill.match", "مفيش مطابقة مسجلة للفاتورة"));

        var supplier = await _db.Suppliers.FirstOrDefaultAsync(s => s.Id == bill.SupplierId, cancellationToken);
        if (supplier is null) return Result.Failure(new Error("bill.supplier", "المورد غير موجود"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        var posted = await PostInvoiceVarianceAsync(bill, supplier, match.PriceVariance, bill.BillDate,
            cancellationToken);
        if (posted.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure(posted.Error);
        }

        match.MatchedByUserId = _currentUser.UserId;
        match.MatchedAt = _clock.UtcNow;
        match.Notes = note;
        bill.Status = "open";

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("purchase.supplierBill.approveVariance", nameof(SupplierBill), bill.Id.ToString(),
            newValueJson: $"priceVariance={match.PriceVariance};qtyVariance={match.QtyVariance}",
            reason: note, cancellationToken: cancellationToken);

        return Result.Success();
    }

    /// <summary>فاتورة استلام واحد: كل استلام بفاتورته، والمطابقة على نفس الاستلام.</summary>
    public async Task<Result<SupplierBillMatch>> CreateSupplierInvoiceForReceiptAsync(int receiptId,
        string billNumber, DateOnly billDate, DateOnly? dueDate, decimal? unitPriceOverride = null,
        CancellationToken cancellationToken = default)
    {
        var receipt = await _db.GoodsReceipts.AsNoTracking().Include(r => r.Lines)
            .FirstOrDefaultAsync(r => r.Id == receiptId, cancellationToken);
        if (receipt is null) return Result.Failure<SupplierBillMatch>(new Error("bill.receipt", "أمر الاستلام غير موجود"));

        var poLineIds = receipt.PoId is null
            ? new Dictionary<int, int?>()
            : await _db.PurchaseOrderLines.AsNoTracking().Where(l => l.PoId == receipt.PoId)
                .ToDictionaryAsync(l => l.ItemId, l => (int?)l.Id, cancellationToken);

        var lines = receipt.Lines
            .Where(l => l.AcceptedQty > 0m)
            .Select(l => (l.ItemId, l.AcceptedQty,
                unitPriceOverride ?? RoundingPolicy.Money(l.UnitPrice + l.AllocatedLandedCost / (l.AcceptedQty == 0m ? 1m : l.AcceptedQty)),
                poLineIds.TryGetValue(l.ItemId, out var poLineId) ? poLineId : null))
            .ToList();

        if (lines.Count == 0)
            return Result.Failure<SupplierBillMatch>(new Error("bill.receipt", "الاستلام مفيش فيه كميات مقبولة"));

        return await CreateSupplierInvoiceWithLinesAsync(receipt.SupplierId, receipt.PoId, billNumber, billDate, dueDate,
            lines, $"فاتورة استلام {receipt.ReceiptNumber}", cancellationToken);
    }

    private static bool HasVariance(SupplierBillMatch match) =>
        match.Status != "matched" || match.QtyVariance != 0m || match.PriceVariance != 0m;

    private async Task<SupplierBillMatch> BuildMatchAsync(SupplierBill bill, int? poId, string? notes,
        CancellationToken cancellationToken)
    {
        var match = new SupplierBillMatch
        {
            BillId = bill.Id,
            PoId = poId,
            InvoiceValue = RoundingPolicy.Money(bill.Total),
            CreatedAt = _clock.UtcNow,
            Notes = notes
        };

        if (poId is null)
        {
            match.Status = "unmatched";
            return match;
        }

        var matchResult = await ThreeWayMatchAsync(poId.Value, cancellationToken);
        if (matchResult is null)
        {
            match.Status = "unmatched";
            return match;
        }

        match.OrderedQty = RoundingPolicy.Quantity(matchResult.Lines.Sum(l => l.OrderedQty));
        match.ReceivedQty = matchResult.Lines.Sum(l => l.ReceivedQty);
        match.InvoicedQty = matchResult.Lines.Sum(l => l.InvoicedQty);
        match.ReceivedValue = matchResult.ReceivedValue;
        match.InvoiceValue = matchResult.InvoicedValue == 0m ? RoundingPolicy.Money(bill.Total) : matchResult.InvoicedValue;
        match.QtyVariance = RoundingPolicy.Quantity(match.InvoicedQty - match.ReceivedQty);
        match.PriceVariance = RoundingPolicy.Money(match.InvoiceValue - match.ReceivedValue);
        match.Status = match.QtyVariance == 0m && match.PriceVariance == 0m ? "matched" : "variance";
        if (match.QtyVariance != 0m && match.PriceVariance != 0m) match.Status = "variance";

        return match;
    }

    private async Task<Result> PostInvoiceVarianceAsync(SupplierBill bill, Supplier supplier, decimal variance,
        DateOnly date, CancellationToken cancellationToken)
    {
        if (variance == 0m) return Result.Success();

        var inventoryId = await _posting.ResolveAccountIdAsync(AccountKeys.Inventory, cancellationToken);
        var payableId = await _posting.ResolveAccountIdAsync(AccountKeys.AccountsPayable, cancellationToken);
        if (inventoryId is null || payableId is null)
            return Result.Failure(new Error("bill.mapping", "ربط الحسابات غير مكتمل"));

        var lines = variance > 0m
            ? new[]
            {
                new JournalLineRequest(inventoryId.Value, RoundingPolicy.Money(variance), 0m, null,
                    $"فرق فاتورة {bill.BillNumber}"),
                new JournalLineRequest(payableId.Value, 0m, RoundingPolicy.Money(variance), null, supplier.Name)
            }
            : new[]
            {
                new JournalLineRequest(payableId.Value, RoundingPolicy.Money(-variance), 0m, null, supplier.Name),
                new JournalLineRequest(inventoryId.Value, 0m, RoundingPolicy.Money(-variance), null,
                    $"فرق فاتورة {bill.BillNumber}")
            };

        var posted = await _posting.PostAsync(new PostJournalRequest(date, lines, "system",
            $"مطابقة فاتورة مورد {supplier.Name} — {bill.BillNumber}", nameof(SupplierBill), bill.Id), cancellationToken);
        if (posted.IsFailure) return Result.Failure(posted.Error);

        bill.JournalEntryId = posted.Value.Id;
        bill.Variance = RoundingPolicy.Money(variance);
        supplier.Balance = RoundingPolicy.Money(supplier.Balance + variance);
        return Result.Success();
    }

    /// <summary>
    /// طلب شراء واحد مجمّع من كل الأصناف اللي تحت الحد الأدنى، ومقسّم بالمورد جوه الطلب،
    /// بدل ما تتعمل أمر لكل صنف لوحده (بند ١٠٢).
    /// </summary>
    public async Task<Result<PurchaseRequest>> GenerateConsolidatedPurchaseRequestAsync(string requesterName,
        string department, DateOnly requestDate, int? defaultSupplierId = null,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Purchases, PermissionAction.Create))
            return Result.Failure<PurchaseRequest>(new Error("request.permission", "لا تملك صلاحية عمل طلب شراء"));

        var items = await _db.Items.AsNoTracking().Where(i => !i.IsDeleted && i.IsActive && i.MinQty > 0m)
            .Select(i => new { i.Id, i.Name, i.Sku, i.MinQty }).ToListAsync(cancellationToken);
        var balances = await _db.StockBalances.AsNoTracking()
            .Select(b => new { b.ItemId, b.Qty }).ToListAsync(cancellationToken);
        var reservations = await _db.StockReservations.AsNoTracking().Where(r => r.Status == "held")
            .Select(r => new { r.ItemId, r.Qty }).ToListAsync(cancellationToken);
        var prices = await (from price in _db.SupplierItemPrices.AsNoTracking()
                            join supplier in _db.Suppliers.AsNoTracking() on price.SupplierId equals supplier.Id
                            where !supplier.IsDeleted
                            orderby price.UnitPrice
                            select new { price.ItemId, price.SupplierId, supplier.Name, price.UnitPrice })
            .ToListAsync(cancellationToken);

        var shortages = new List<(int ItemId, decimal Qty, string? Supplier, decimal Price)>();
        foreach (var item in items)
        {
            var onHand = balances.Where(b => b.ItemId == item.Id).Sum(b => b.Qty);
            var reserved = reservations.Where(r => r.ItemId == item.Id).Sum(r => r.Qty);
            var available = RoundingPolicy.Quantity(onHand - reserved);
            if (available >= item.MinQty) continue;

            var qty = RoundingPolicy.Quantity(item.MinQty * 2m - available);
            if (qty <= 0m) continue;

            var best = prices.FirstOrDefault(p => p.ItemId == item.Id);
            shortages.Add((item.Id, qty, best?.Name, best?.UnitPrice ?? 0m));
        }

        if (shortages.Count == 0)
            return Result.Failure<PurchaseRequest>(new Error("request.empty", "مفيش أصناف تحت الحد الأدنى"));

        var number = await _numbers.NextAsync(DocumentNumber.PurchaseRequest, requestDate.Year, cancellationToken);
        var bySupplier = shortages.GroupBy(s => s.Supplier ?? "بدون مورد")
            .Select(g => $"{g.Key}: {g.Count()} صنف")
            .ToList();

        var request = new PurchaseRequest
        {
            RequestNumber = number,
            RequesterName = string.IsNullOrWhiteSpace(requesterName) ? "المخزن" : requesterName.Trim(),
            Department = string.IsNullOrWhiteSpace(department) ? "store" : department.Trim(),
            RequestDate = requestDate,
            Status = "pending",
            Notes = "تجميع الناقص حسب المورد — " + string.Join(" | ", bySupplier),
            CreatedAt = _clock.UtcNow
        };

        foreach (var shortage in shortages)
        {
            request.Lines.Add(new PurchaseRequestLine
            {
                ItemId = shortage.ItemId,
                Qty = shortage.Qty,
                Notes = shortage.Supplier is null
                    ? "مفيش سعر مورد مسجّل"
                    : $"المورد المقترح: {shortage.Supplier}" + (shortage.Price > 0m ? $" بسعر {shortage.Price}" : string.Empty)
            });
        }

        _db.PurchaseRequests.Add(request);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("purchase.request.consolidated", nameof(PurchaseRequest), request.Id.ToString(),
            newValueJson: $"items={shortages.Count};suppliers={bySupplier.Count}",
            cancellationToken: cancellationToken);

        return Result.Success(request);
    }

    /// <summary>أوامر الشراء المستنية موافقة، مع حد كل دور.</summary>
    public async Task<IReadOnlyList<(int PoId, string PoNumber, string SupplierName, decimal Total, int? ApprovalRequestId)>>
        PendingApprovalPurchaseOrdersAsync(CancellationToken cancellationToken = default) =>
        await (from po in _db.PurchaseOrders.AsNoTracking()
               join supplier in _db.Suppliers.AsNoTracking() on po.SupplierId equals supplier.Id
               where !po.IsDeleted && po.Status == "pending_approval"
               orderby po.Id descending
               select new ValueTuple<int, string, string, decimal, int?>(po.Id, po.PoNumber, supplier.Name, po.Total,
                   po.ApprovalRequestId)).ToListAsync(cancellationToken);

    /// <summary>
    /// موافقة على أمر شراء: لازم المدير، ولازم مبلغ الأمر في حدود حد دوره (بند ١٠٣).
    /// </summary>
    public async Task<Result<PurchaseOrder>> ApprovePurchaseOrderAsync(int poId, string? note = null,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Purchases, PermissionAction.Edit))
            return Result.Failure<PurchaseOrder>(new Error("po.permission", "لا تملك صلاحية اعتماد أمر شراء"));
        if (!await _approvals.IsApproverAsync(cancellationToken))
            return Result.Failure<PurchaseOrder>(new Error("po.approver", "اعتماد أمر الشراء للمدير فقط"));

        var po = await _db.PurchaseOrders.Include(p => p.Lines)
            .FirstOrDefaultAsync(p => p.Id == poId && !p.IsDeleted, cancellationToken);
        if (po is null) return Result.Failure<PurchaseOrder>(new Error("po.missing", "أمر الشراء غير موجود"));
        if (po.Status != "pending_approval")
            return Result.Failure<PurchaseOrder>(new Error("po.state", "أمر الشراء مش في انتظار الموافقة"));

        var limit = await ApprovalLimitForCurrentRoleAsync(cancellationToken);
        if (limit is not null && po.Total > limit.Value)
            return Result.Failure<PurchaseOrder>(new Error("po.limit",
                $"حد الاعتماد لدورك {limit.Value} وأمر الشراء بقيمة {po.Total} — محتاج اعتماد أعلى"));

        po.Status = "issued";
        po.ApprovedByUserId = _currentUser.UserId;
        po.ApprovedAt = _clock.UtcNow;
        po.ApprovalNote = note;

        if (po.ApprovalRequestId is { } requestId)
            await _approvals.DecideAsync(requestId, true, note, cancellationToken);

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("purchase.order.approve", nameof(PurchaseOrder), po.Id.ToString(),
            oldValueJson: "pending_approval", newValueJson: "issued", reason: note,
            cancellationToken: cancellationToken);

        return Result.Success(po);
    }

    /// <summary>حد الاعتماد لدور المستخدم الحالي (فاضي = بلا حد).</summary>
    public async Task<decimal?> ApprovalLimitForCurrentRoleAsync(CancellationToken cancellationToken = default)
    {
        if (_currentUser.UserId is not { } userId) return null;

        var roleName = await (from user in _db.Users
                              join role in _db.Roles on user.RoleId equals role.Id
                              where user.Id == userId
                              select role.Name).FirstOrDefaultAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(roleName)) return null;

        var raw = await _settings.GetAsync(PurchaseApproval.RoleLimitKey(roleName), cancellationToken);
        return decimal.TryParse(raw, System.Globalization.NumberStyles.Number,
            System.Globalization.CultureInfo.InvariantCulture, out var limit) ? limit : null;
    }
}
