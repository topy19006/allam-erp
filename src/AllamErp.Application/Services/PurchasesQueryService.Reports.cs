using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record SupplierPriceRow(string Sku, string Name, string Supplier, decimal LastPrice, DateOnly LastDate,
    decimal BestPrice, decimal Difference);

public sealed record DeliveryFollowUpRow(string Number, string Supplier, DateOnly OrderDate, DateOnly? ExpectedDate,
    int DaysLate, string Status, string Owner, decimal RemainingValue);

public sealed record SupplierStatementRow(DateOnly Date, string Document, string Type, decimal Debit, decimal Credit,
    decimal Balance);

public sealed record SupplierAging(decimal Current, decimal Days30, decimal Days60, decimal Days90Plus, decimal Total);

public sealed record SupplierStatement(int SupplierId, string Supplier, IReadOnlyList<SupplierStatementRow> Rows,
    SupplierAging Aging, decimal Balance);

public sealed record PrintingMaterialRow(int ItemId, string Sku, string Name, string Kind, decimal Qty, decimal MinQty,
    decimal AvgCost, decimal Value);

public sealed record OpenPurchaseOrderRow(int Id, string Number, string Supplier, DateOnly OrderDate,
    DateOnly? ExpectedDate, string Status, decimal RemainingValue);

public sealed record OpenPurchaseOrderLine(int LineId, string Sku, string Name, decimal Qty, decimal ReceivedQty,
    decimal UnitPrice, decimal VatRatePct);

public sealed record PurchaseRequestRow(int Id, string Number, string Requester, string Department, DateOnly RequestDate,
    string Status, int Lines);

/// <summary>
/// تقارير المشتريات: مقارنة أسعار الموردين، متابعة مواعيد التوريد، كشف حساب المورد وأعمار المستحقات،
/// وتصنيف خامات الطباعة، بالإضافة لقوايم أوامر الشراء المفتوحة والطلبات الداخلية.
/// </summary>
public sealed partial class PurchasesQueryService
{
    /// <summary>The last price each supplier gave for the same item, so the cheapest is visible before ordering.</summary>
    public async Task<IReadOnlyList<SupplierPriceRow>> SupplierPriceComparisonAsync(string? search,
        CancellationToken cancellationToken = default)
    {
        var prices = await (
            from line in _db.PurchaseOrderLines.AsNoTracking()
            join po in _db.PurchaseOrders.AsNoTracking() on line.PoId equals po.Id
            join supplier in _db.Suppliers.AsNoTracking() on po.SupplierId equals supplier.Id
            join item in _db.Items.AsNoTracking() on line.ItemId equals item.Id
            where !po.IsDeleted && po.Status != "cancelled"
            orderby po.OrderDate descending, po.Id descending
            select new
            {
                item.Sku,
                item.Name,
                Supplier = supplier.Name,
                line.UnitPrice,
                po.OrderDate
            }).ToListAsync(cancellationToken);

        var grouped = prices.GroupBy(p => new { p.Sku, p.Name });
        var rows = new List<SupplierPriceRow>();
        foreach (var group in grouped)
        {
            if (!string.IsNullOrWhiteSpace(search)
                && !group.Key.Sku.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase)
                && !group.Key.Name.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var best = group.Min(p => p.UnitPrice);
            foreach (var supplierGroup in group.GroupBy(p => p.Supplier))
            {
                var last = supplierGroup.First();
                rows.Add(new SupplierPriceRow(group.Key.Sku, group.Key.Name, last.Supplier,
                    RoundingPolicy.Money(last.UnitPrice), last.OrderDate,
                    RoundingPolicy.Money(best), RoundingPolicy.Money(last.UnitPrice - best)));
            }
        }

        return rows.OrderBy(r => r.Sku).ThenBy(r => r.LastPrice).ToList();
    }

    /// <summary>Orders whose expected date has passed, with how late they are and who is chasing them.</summary>
    public async Task<IReadOnlyList<DeliveryFollowUpRow>> DeliveryFollowUpAsync(CancellationToken cancellationToken = default)
    {
        var today = _clock.Today;
        var orders = await (
            from po in _db.PurchaseOrders.AsNoTracking()
            join supplier in _db.Suppliers.AsNoTracking() on po.SupplierId equals supplier.Id
            where !po.IsDeleted && po.Status != "received" && po.Status != "cancelled"
            orderby po.ExpectedDate, po.Id
            select new
            {
                po.Id,
                po.PoNumber,
                Supplier = supplier.Name,
                po.OrderDate,
                po.ExpectedDate,
                po.Status,
                po.FollowUpOwner
            }).ToListAsync(cancellationToken);

        var openLines = await _db.PurchaseOrderLines.AsNoTracking()
            .Select(l => new { l.PoId, l.Qty, l.ReceivedQty, l.UnitPrice }).ToListAsync(cancellationToken);

        return orders.Select(po => new DeliveryFollowUpRow(po.PoNumber, po.Supplier, po.OrderDate, po.ExpectedDate,
                po.ExpectedDate is { } due && due < today ? today.DayNumber - due.DayNumber : 0,
                po.Status, string.IsNullOrWhiteSpace(po.FollowUpOwner) ? "—" : po.FollowUpOwner!,
                RoundingPolicy.Money(openLines.Where(l => l.PoId == po.Id)
                    .Sum(l => (l.Qty - l.ReceivedQty) * l.UnitPrice))))
            .OrderByDescending(r => r.DaysLate).ToList();
    }

    /// <summary>Supplier statement: every order and invoice on the account, plus the ageing of what is still owed.</summary>
    public async Task<SupplierStatement> SupplierStatementAsync(int supplierId, CancellationToken cancellationToken = default)
    {
        var supplier = await _db.Suppliers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == supplierId, cancellationToken);
        var today = _clock.Today;

        var orders = await _db.PurchaseOrders.AsNoTracking()
            .Where(p => p.SupplierId == supplierId && !p.IsDeleted)
            .Select(p => new { p.PoNumber, p.OrderDate, p.Total }).ToListAsync(cancellationToken);
        var bills = await _db.SupplierBills.AsNoTracking()
            .Where(b => b.SupplierId == supplierId)
            .Select(b => new { b.BillNumber, b.BillDate, b.Total, b.PaidAmount, b.DueDate }).ToListAsync(cancellationToken);
        var payments = await _db.Vouchers.AsNoTracking()
            .Where(v => v.PartyType == "supplier" && v.PartyId == supplierId && v.VoucherType == "payment")
            .Select(v => new { v.VoucherNumber, v.VoucherDate, v.Amount }).ToListAsync(cancellationToken);

        var rows = new List<SupplierStatementRow>();
        foreach (var order in orders)
            rows.Add(new SupplierStatementRow(order.OrderDate, order.PoNumber, "أمر شراء", 0m, 0m, 0m));
        foreach (var bill in bills)
            rows.Add(new SupplierStatementRow(bill.BillDate, bill.BillNumber, "فاتورة مورد", 0m, bill.Total, 0m));
        foreach (var payment in payments)
            rows.Add(new SupplierStatementRow(payment.VoucherDate, payment.VoucherNumber, "سداد", payment.Amount, 0m, 0m));

        var ordered = rows.OrderBy(r => r.Date).ToList();
        var running = 0m;
        var withBalance = new List<SupplierStatementRow>();
        foreach (var row in ordered)
        {
            running = RoundingPolicy.Money(running + row.Credit - row.Debit);
            withBalance.Add(row with { Balance = running });
        }

        var openBills = bills.Where(b => b.Total - b.PaidAmount > 0.0001m).ToList();
        var current = 0m;
        var days30 = 0m;
        var days60 = 0m;
        var days90 = 0m;
        foreach (var bill in openBills)
        {
            var open = RoundingPolicy.Money(bill.Total - bill.PaidAmount);
            var age = today.DayNumber - (bill.DueDate ?? bill.BillDate).DayNumber;
            if (age <= 0) current += open;
            else if (age <= 30) days30 += open;
            else if (age <= 60) days60 += open;
            else days90 += open;
        }

        var aging = new SupplierAging(RoundingPolicy.Money(current), RoundingPolicy.Money(days30),
            RoundingPolicy.Money(days60), RoundingPolicy.Money(days90),
            RoundingPolicy.Money(current + days30 + days60 + days90));

        return new SupplierStatement(supplierId, supplier?.Name ?? "—", withBalance, aging,
            supplier?.Balance ?? 0m);
    }

    /// <summary>Items classified as printing materials, with their minimum level and value.</summary>
    public async Task<IReadOnlyList<PrintingMaterialRow>> PrintingMaterialsAsync(string? kind,
        CancellationToken cancellationToken = default)
    {
        var items = await _db.Items.AsNoTracking()
            .Where(i => !i.IsDeleted && i.MaterialKind != null && i.MaterialKind != "")
            .Select(i => new { i.Id, i.Sku, i.Name, i.MaterialKind, i.MinQty, i.AvgCost }).ToListAsync(cancellationToken);
        var balances = await _db.StockBalances.AsNoTracking()
            .Select(b => new { b.ItemId, b.Qty }).ToListAsync(cancellationToken);

        var rows = items
            .Where(i => string.IsNullOrWhiteSpace(kind) || kind == "all" || i.MaterialKind == kind)
            .Select(i =>
            {
                var qty = RoundingPolicy.Quantity(balances.Where(b => b.ItemId == i.Id).Sum(b => b.Qty));
                return new PrintingMaterialRow(i.Id, i.Sku, i.Name, i.MaterialKind!, qty, i.MinQty, i.AvgCost,
                    RoundingPolicy.Money(qty * i.AvgCost));
            })
            .OrderBy(r => r.Kind).ThenBy(r => r.Name).ToList();

        return rows;
    }

    /// <summary>Orders that still expect goods, for the receiving screen.</summary>
    public async Task<IReadOnlyList<OpenPurchaseOrderRow>> OpenOrdersAsync(CancellationToken cancellationToken = default)
    {
        var orders = await (
            from po in _db.PurchaseOrders.AsNoTracking()
            join supplier in _db.Suppliers.AsNoTracking() on po.SupplierId equals supplier.Id
            where !po.IsDeleted && po.Status != "received" && po.Status != "cancelled"
            orderby po.ExpectedDate, po.Id
            select new
            {
                po.Id,
                po.PoNumber,
                Supplier = supplier.Name,
                po.OrderDate,
                po.ExpectedDate,
                po.Status
            }).ToListAsync(cancellationToken);

        var openLines = await _db.PurchaseOrderLines.AsNoTracking()
            .Select(l => new { l.PoId, l.Qty, l.ReceivedQty, l.UnitPrice }).ToListAsync(cancellationToken);

        return orders.Select(po => new OpenPurchaseOrderRow(po.Id, po.PoNumber, po.Supplier, po.OrderDate,
                po.ExpectedDate, po.Status,
                RoundingPolicy.Money(openLines.Where(l => l.PoId == po.Id)
                    .Sum(l => (l.Qty - l.ReceivedQty) * l.UnitPrice))))
            .ToList();
    }

    /// <summary>The open lines of one order, with what is still outstanding on each.</summary>
    public async Task<IReadOnlyList<OpenPurchaseOrderLine>> OpenLinesAsync(int poId,
        CancellationToken cancellationToken = default)
    {
        var lines = await (
            from line in _db.PurchaseOrderLines.AsNoTracking()
            join item in _db.Items.AsNoTracking() on line.ItemId equals item.Id
            where line.PoId == poId
            orderby line.Id
            select new
            {
                line.Id,
                item.Sku,
                item.Name,
                line.Qty,
                line.ReceivedQty,
                line.UnitPrice,
                line.VatRatePct
            }).ToListAsync(cancellationToken);

        return lines.Select(l => new OpenPurchaseOrderLine(l.Id, l.Sku, l.Name, l.Qty, l.ReceivedQty,
            l.UnitPrice, l.VatRatePct)).ToList();
    }

    /// <summary>Internal purchase requests, newest first.</summary>
    public async Task<IReadOnlyList<PurchaseRequestRow>> RequestsAsync(CancellationToken cancellationToken = default)
    {
        var requests = await _db.PurchaseRequests.AsNoTracking()
            .OrderByDescending(r => r.Id).Take(100)
            .Select(r => new
            {
                r.Id,
                r.RequestNumber,
                r.RequesterName,
                r.Department,
                r.RequestDate,
                r.Status,
                Lines = r.Lines.Count
            }).ToListAsync(cancellationToken);

        return requests.Select(r => new PurchaseRequestRow(r.Id, r.RequestNumber, r.RequesterName, r.Department,
            r.RequestDate, r.Status, r.Lines)).ToList();
    }
}
