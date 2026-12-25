using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>نتيجة توليد أوامر الشراء للناقص.</summary>
public sealed record ReorderGeneration(IReadOnlyList<string> OrderNumbers, int ItemsCovered, int ItemsWithoutSupplier);

/// <summary>
/// إعادة الطلب بضغطة، وطلبات الشراء الداخلية.
/// إعادة الطلب بتاخد الأصناف تحت الحد الأدنى وتعمل أمر شراء مسودة لكل مورد،
/// والطلب الداخلي بيتحوّل لأمر شراء بعد موافقة المدير.
/// </summary>
public sealed partial class InventoryService
{
    /// <summary>
    /// Turns every item at or below its minimum into a draft purchase order, one per supplier.
    /// The suggested quantity brings the item back to twice its minimum, at the last price paid.
    /// </summary>
    public async Task<Result<ReorderGeneration>> GenerateReorderPurchaseOrdersAsync(int? defaultSupplierId,
        DateOnly orderDate, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Purchases, PermissionAction.Create))
            return Result.Failure<ReorderGeneration>(new Error("reorder.permission", "لا تملك صلاحية إنشاء أوامر شراء"));

        var items = await _db.Items.AsNoTracking().Where(i => !i.IsDeleted && i.IsActive && i.MinQty > 0m)
            .Select(i => new { i.Id, i.Name, i.MinQty, i.AvgCost }).ToListAsync(cancellationToken);

        var balances = await _db.StockBalances.AsNoTracking()
            .Select(b => new { b.ItemId, b.Qty }).ToListAsync(cancellationToken);

        var shortages = new List<(int ItemId, decimal Qty, decimal Price)>();
        foreach (var item in items)
        {
            var onHand = balances.Where(b => b.ItemId == item.Id).Sum(b => b.Qty);
            if (onHand >= item.MinQty) continue;

            var target = RoundingPolicy.Quantity(item.MinQty * 2m);
            var qty = RoundingPolicy.Quantity(target - onHand);
            if (qty <= 0m) continue;

            shortages.Add((item.Id, qty, item.AvgCost));
        }

        if (shortages.Count == 0)
            return Result.Success(new ReorderGeneration(Array.Empty<string>(), 0, 0));

        // آخر مورد اشترى الصنف منه، عشان الأمر يروح للي بيتعامل معاه فعلًا.
        var lastSupplier = await (
            from line in _db.PurchaseOrderLines.AsNoTracking()
            join po in _db.PurchaseOrders.AsNoTracking() on line.PoId equals po.Id
            where !po.IsDeleted && po.Status != "cancelled"
            orderby po.OrderDate descending, po.Id descending
            select new { line.ItemId, po.SupplierId, line.UnitPrice }).ToListAsync(cancellationToken);

        var groups = new Dictionary<int, List<(int ItemId, decimal Qty, decimal UnitPrice, decimal VatRatePct)>>();
        var withoutSupplier = 0;

        foreach (var shortage in shortages)
        {
            var last = lastSupplier.FirstOrDefault(x => x.ItemId == shortage.ItemId);
            var supplierId = last?.SupplierId ?? defaultSupplierId;
            if (supplierId is null or 0)
            {
                withoutSupplier++;
                continue;
            }

            var price = last is not null && last.UnitPrice > 0m ? last.UnitPrice : shortage.Price;
            if (!groups.TryGetValue(supplierId.Value, out var list))
            {
                list = new List<(int, decimal, decimal, decimal)>();
                groups[supplierId.Value] = list;
            }

            list.Add((shortage.ItemId, shortage.Qty, price, 0m));
        }

        var numbers = new List<string>();
        var covered = 0;
        foreach (var (supplierId, lines) in groups)
        {
            var created = await CreatePurchaseOrderAsync(supplierId, orderDate, orderDate.AddDays(7), null,
                null, "draft", lines, cancellationToken);
            if (created.IsFailure)
                return Result.Failure<ReorderGeneration>(created.Error);

            numbers.Add(created.Value.PoNumber);
            covered += lines.Count;
        }

        await _audit.WriteAsync("purchase.reorder", "PurchaseOrder", string.Join(",", numbers),
            newValueJson: $"items={covered};suppliers={numbers.Count}",
            cancellationToken: cancellationToken);

        return Result.Success(new ReorderGeneration(numbers, covered, withoutSupplier));
    }

    /// <summary>An internal purchase request from the workshop or the store.</summary>
    public async Task<Result<PurchaseRequest>> CreatePurchaseRequestAsync(string requesterName, string department,
        DateOnly requestDate, IReadOnlyList<(int ItemId, decimal Qty, string? Notes)> lines, string? notes = null,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Purchases, PermissionAction.Create))
            return Result.Failure<PurchaseRequest>(new Error("request.permission", "لا تملك صلاحية عمل طلب شراء"));
        if (string.IsNullOrWhiteSpace(requesterName))
            return Result.Failure<PurchaseRequest>(new Error("request.requester", "اسم الطالب مطلوب"));
        if (lines.Count == 0)
            return Result.Failure<PurchaseRequest>(new Error("request.lines", "الطلب بلا سطور"));

        var number = await _numbers.NextAsync(DocumentNumber.PurchaseRequest, requestDate.Year, cancellationToken);
        var request = new PurchaseRequest
        {
            RequestNumber = number,
            RequesterName = requesterName.Trim(),
            Department = string.IsNullOrWhiteSpace(department) ? "workshop" : department.Trim(),
            RequestDate = requestDate,
            Status = "pending",
            Notes = notes,
            CreatedAt = _clock.UtcNow
        };

        // أصناف طلب الشراء باستعلام واحد بدل استعلام لكل سطر.
        var requestItemIds = lines.Select(l => l.ItemId).Distinct().ToList();
        var requestItems = requestItemIds.Count == 0
            ? new Dictionary<int, Item>()
            : (await _db.Items.AsNoTracking().Where(i => requestItemIds.Contains(i.Id) && !i.IsDeleted)
                    .ToListAsync(cancellationToken))
                .ToDictionary(i => i.Id);

        foreach (var (itemId, qty, lineNotes) in lines)
        {
            if (qty <= 0m)
                return Result.Failure<PurchaseRequest>(new Error("request.qty", "الكمية لازم تكون أكبر من صفر"));
            if (!requestItems.ContainsKey(itemId))
                return Result.Failure<PurchaseRequest>(new Error("request.item", "الصنف غير موجود"));

            request.Lines.Add(new PurchaseRequestLine
            {
                ItemId = itemId, Qty = RoundingPolicy.Quantity(qty), Notes = lineNotes
            });
        }

        _db.PurchaseRequests.Add(request);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("purchase.request.create", nameof(PurchaseRequest), request.Id.ToString(),
            newValueJson: $"requester={request.RequesterName};lines={request.Lines.Count}",
            cancellationToken: cancellationToken);

        return Result.Success(request);
    }

    /// <summary>The manager approves the internal request; only an approved request can become an order.</summary>
    public async Task<Result<PurchaseRequest>> ApprovePurchaseRequestAsync(int requestId,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Purchases, PermissionAction.Edit))
            return Result.Failure<PurchaseRequest>(new Error("request.permission", "لا تملك صلاحية اعتماد الطلب"));

        var request = await _db.PurchaseRequests.Include(r => r.Lines)
            .FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken);
        if (request is null)
            return Result.Failure<PurchaseRequest>(new Error("request.missing", "الطلب غير موجود"));
        if (request.Status != "pending")
            return Result.Failure<PurchaseRequest>(new Error("request.state", "الطلب مش في انتظار الموافقة"));

        request.Status = "approved";
        request.ApprovedByUserId = _currentUser.UserId;
        request.ApprovedAt = _clock.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("purchase.request.approve", nameof(PurchaseRequest), request.Id.ToString(),
            cancellationToken: cancellationToken);

        return Result.Success(request);
    }

    /// <summary>Converts an approved request into a purchase order at the last price paid for each item.</summary>
    public async Task<Result<PurchaseOrder>> ConvertPurchaseRequestToOrderAsync(int requestId, int supplierId,
        DateOnly? expectedDate, CancellationToken cancellationToken = default)
    {
        var request = await _db.PurchaseRequests.Include(r => r.Lines)
            .FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken);
        if (request is null)
            return Result.Failure<PurchaseOrder>(new Error("request.missing", "الطلب غير موجود"));
        if (request.Status != "approved")
            return Result.Failure<PurchaseOrder>(new Error("request.state", "الطلب لازم يتعتمد الأول"));
        if (request.PurchaseOrderId is not null)
            return Result.Failure<PurchaseOrder>(new Error("request.converted", "الطلب اتحوّل لأمر شراء بالفعل"));

        var itemIds = request.Lines.Select(l => l.ItemId).Distinct().ToList();
        var prices = await (
            from line in _db.PurchaseOrderLines.AsNoTracking()
            join po in _db.PurchaseOrders.AsNoTracking() on line.PoId equals po.Id
            where !po.IsDeleted && itemIds.Contains(line.ItemId)
            orderby po.OrderDate descending, po.Id descending
            select new { line.ItemId, line.UnitPrice }).ToListAsync(cancellationToken);
        var costs = await _db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id))
            .Select(i => new { i.Id, i.AvgCost }).ToListAsync(cancellationToken);

        var lines = request.Lines.Select(line =>
        {
            var price = prices.FirstOrDefault(p => p.ItemId == line.ItemId)?.UnitPrice
                        ?? costs.FirstOrDefault(c => c.Id == line.ItemId)?.AvgCost ?? 0m;
            return (line.ItemId, line.Qty, price, 0m);
        }).ToList();

        var created = await CreatePurchaseOrderAsync(supplierId, _clock.Today, expectedDate, null,
            request.RequesterName, "issued", lines, cancellationToken);
        if (created.IsFailure)
            return created;

        request.Status = "converted";
        request.PurchaseOrderId = created.Value.Id;
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("purchase.request.convert", nameof(PurchaseRequest), request.Id.ToString(),
            newValueJson: $"po={created.Value.PoNumber}", cancellationToken: cancellationToken);

        return Result.Success(created.Value);
    }
}
