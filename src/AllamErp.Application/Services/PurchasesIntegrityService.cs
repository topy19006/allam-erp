using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>اختلاف واحد في تكامل مستند مشتريات: الترويسة مقابل السطور.</summary>
public sealed record PurchaseIntegrityIssue(string Kind, int Id, string Number, decimal HeaderValue,
    decimal LinesValue, decimal Difference);

/// <summary>نتيجة فحص تكامل بيانات المشتريات.</summary>
public sealed record PurchaseIntegrityReport(
    int OrdersChecked, int OrdersMismatched, decimal OrdersDifference,
    int BillsChecked, int BillsMismatched, decimal BillsDifference,
    int ReturnsChecked, int ReturnsMismatched, decimal ReturnsExcessQty,
    IReadOnlyList<PurchaseIntegrityIssue> Samples)
{
    public decimal OrdersMismatchPct => OrdersChecked == 0 ? 0m : Math.Round(OrdersMismatched * 100m / OrdersChecked, 2);
    public decimal BillsMismatchPct => BillsChecked == 0 ? 0m : Math.Round(BillsMismatched * 100m / BillsChecked, 2);
    public decimal ReturnsMismatchPct => ReturnsChecked == 0 ? 0m : Math.Round(ReturnsMismatched * 100m / ReturnsChecked, 2);
    public bool IsClean => OrdersMismatched == 0 && BillsMismatched == 0 && ReturnsMismatched == 0;
}

/// <summary>
/// فحص تكامل بيانات المشتريات: ترويسة أمر الشراء لازم تساوي مجموع سطوره (صافي + ضريبة = إجمالي)،
/// وفاتورة المورد لازم تساوي سطورها، والمرتجع ما يزيدش عن المستلم المقبول على الاستلام الأصلي.
/// الفحص والإصلاح بيتشغلوا يدويًا (أداة/شاشة)، والإصلاح بيمشي لصالح السطور وبيتسجل في سجل التدقيق.
/// </summary>
public sealed partial class PurchasesIntegrityService
{
    private readonly IAppDbContext _db;
    private readonly IAuditWriter _audit;
    private readonly IClock _clock;

    public PurchasesIntegrityService(IAppDbContext db, IAuditWriter audit, IClock clock)
    {
        _db = db;
        _audit = audit;
        _clock = clock;
    }

    private const decimal Tolerance = 0.01m;

    public async Task<PurchaseIntegrityReport> CheckAsync(int sampleSize = 50, CancellationToken cancellationToken = default)
    {
        var issues = new List<PurchaseIntegrityIssue>();

        // ١) أوامر الشراء: الترويسة مقابل مجموع السطور.
        var lineTotals = await _db.PurchaseOrderLines.AsNoTracking()
            .GroupBy(l => l.PoId)
            .Select(g => new
            {
                PoId = g.Key,
                Subtotal = g.Sum(l => l.Qty * l.UnitPrice / 1m),
                Vat = g.Sum(l => l.Qty * l.UnitPrice * l.VatRatePct / 1m / 100m)
            })
            .ToDictionaryAsync(x => x.PoId, cancellationToken);

        var orders = await _db.PurchaseOrders.AsNoTracking()
            .Where(p => !p.IsDeleted)
            .Select(p => new { p.Id, p.PoNumber, p.Subtotal, p.VatAmount, p.Total })
            .ToListAsync(cancellationToken);

        var ordersMismatched = 0;
        var ordersDifference = 0m;
        foreach (var order in orders)
        {
            lineTotals.TryGetValue(order.Id, out var lines);
            var expectedSubtotal = RoundingPolicy.Money(lines?.Subtotal ?? 0m);
            var expectedVat = RoundingPolicy.Money(lines?.Vat ?? 0m);
            var expectedTotal = RoundingPolicy.Money(expectedSubtotal + expectedVat);
            var headerTotal = RoundingPolicy.Money(order.Total);

            if (Math.Abs(headerTotal - expectedTotal) <= Tolerance
                && Math.Abs(RoundingPolicy.Money(order.Subtotal) - expectedSubtotal) <= Tolerance
                && Math.Abs(RoundingPolicy.Money(order.VatAmount) - expectedVat) <= Tolerance)
            {
                continue;
            }

            ordersMismatched++;
            ordersDifference += Math.Abs(headerTotal - expectedTotal);
            if (issues.Count(i => i.Kind == "order") < sampleSize)
            {
                issues.Add(new PurchaseIntegrityIssue("order", order.Id, order.PoNumber, headerTotal,
                    expectedTotal, headerTotal - expectedTotal));
            }
        }

        // ٢) فواتير الموردين: الإجمالي = الصافي + الضريبة، ولو ليها سطور = مجموع السطور.
        var billLineTotals = await _db.SupplierBillLines.AsNoTracking()
            .GroupBy(l => l.BillId)
            .Select(g => new
            {
                BillId = g.Key,
                Value = g.Sum(l => l.Qty * l.UnitPrice * (1m + l.VatRatePct / 100m) / 1m)
            })
            .ToDictionaryAsync(x => x.BillId, x => x.Value, cancellationToken);

        var bills = await _db.SupplierBills.AsNoTracking()
            .Select(b => new { b.Id, b.BillNumber, b.Subtotal, b.VatAmount, b.Total })
            .ToListAsync(cancellationToken);

        var billsMismatched = 0;
        var billsDifference = 0m;
        foreach (var bill in bills)
        {
            var expected = billLineTotals.TryGetValue(bill.Id, out var linesValue)
                ? RoundingPolicy.Money(linesValue)
                : RoundingPolicy.Money(bill.Subtotal + bill.VatAmount);
            var header = RoundingPolicy.Money(bill.Total);
            if (Math.Abs(header - expected) <= Tolerance) continue;

            billsMismatched++;
            billsDifference += Math.Abs(header - expected);
            if (issues.Count(i => i.Kind == "bill") < sampleSize)
            {
                issues.Add(new PurchaseIntegrityIssue("bill", bill.Id, bill.BillNumber, header, expected, header - expected));
            }
        }

        // ٣) المرتجعات: الكمية المرتجعة ما تزيدش عن المستلم المقبول على الاستلام الأصلي.
        var accepted = await (
            from line in _db.GoodsReceiptLines.AsNoTracking()
            group line by new { line.ReceiptId, line.ItemId } into g
            select new { g.Key.ReceiptId, g.Key.ItemId, Accepted = g.Sum(l => l.AcceptedQty) })
            .ToDictionaryAsync(x => (x.ReceiptId, x.ItemId), x => x.Accepted, cancellationToken);

        var returns = await _db.SupplierReturns.AsNoTracking()
            .Select(r => new { r.Id, r.ReturnNumber, r.ReceiptId, r.ItemId, r.Qty })
            .ToListAsync(cancellationToken);

        var returnsMismatched = 0;
        var returnsExcess = 0m;
        foreach (var item in returns)
        {
            if (!accepted.TryGetValue((item.ReceiptId, item.ItemId), out var allowed)) continue;
            if (item.Qty <= allowed + 0.001m) continue;

            returnsMismatched++;
            returnsExcess += item.Qty - allowed;
            if (issues.Count(i => i.Kind == "return") < sampleSize)
            {
                issues.Add(new PurchaseIntegrityIssue("return", item.Id, item.ReturnNumber, item.Qty, allowed,
                    item.Qty - allowed));
            }
        }

        return new PurchaseIntegrityReport(orders.Count, ordersMismatched, RoundingPolicy.Round(ordersDifference, 2),
            bills.Count, billsMismatched, RoundingPolicy.Round(billsDifference, 2),
            returns.Count, returnsMismatched, RoundingPolicy.Round(returnsExcess, 2), issues);
    }

    /// <summary>
    /// إصلاح إجماليات فواتير المورد لصالح سطورها (ولو مالهاش سطور: الصافي + الضريبة)،
    /// وكل فاتورة بتتصلح بتتكتب في سجل التدقيق.
    /// </summary>
    public async Task<Result<int>> RepairBillsAsync(CancellationToken cancellationToken = default)
    {
        var lineTotals = await _db.SupplierBillLines.AsNoTracking()
            .GroupBy(l => l.BillId)
            .Select(g => new
            {
                BillId = g.Key,
                Value = g.Sum(l => l.Qty * l.UnitPrice * (1m + l.VatRatePct / 100m) / 1m)
            })
            .ToDictionaryAsync(x => x.BillId, x => x.Value, cancellationToken);

        var bills = await _db.SupplierBills.ToListAsync(cancellationToken);
        var repaired = 0;

        foreach (var bill in bills)
        {
            var expected = lineTotals.TryGetValue(bill.Id, out var linesValue)
                ? RoundingPolicy.Money(linesValue)
                : RoundingPolicy.Money(bill.Subtotal + bill.VatAmount);
            if (Math.Abs(RoundingPolicy.Money(bill.Total) - expected) <= Tolerance) continue;

            var before = $"total={bill.Total};subtotal={bill.Subtotal};vat={bill.VatAmount}";
            bill.Total = expected;
            bill.BaseTotal = expected;
            repaired++;

            await _audit.WriteAsync("supplier.bill.repair", "SupplierBill", bill.Id.ToString(),
                oldValueJson: before,
                newValueJson: $"total={expected}",
                reason: "إصلاح إجمالي فاتورة مورد لصالح سطورها",
                cancellationToken: cancellationToken);
        }

        if (repaired > 0) await _db.SaveChangesAsync(cancellationToken);
        return Result.Success(repaired);
    }

    /// <summary>
    /// إصلاح ترويسات أوامر الشراء لصالح مجموع السطور (الصافي والضريبة والإجمالي)،
    /// وكل أمر بيتصلح بيتكتب في سجل التدقيق بالقيم القديمة والجديدة.
    /// </summary>
    public async Task<Result<int>> RepairOrdersAsync(CancellationToken cancellationToken = default)
    {
        var lineTotals = await _db.PurchaseOrderLines.AsNoTracking()
            .GroupBy(l => l.PoId)
            .Select(g => new
            {
                PoId = g.Key,
                Subtotal = g.Sum(l => l.Qty * l.UnitPrice / 1m),
                Vat = g.Sum(l => l.Qty * l.UnitPrice * l.VatRatePct / 1m / 100m)
            })
            .ToDictionaryAsync(x => x.PoId, cancellationToken);

        var orders = await _db.PurchaseOrders.Where(p => !p.IsDeleted).ToListAsync(cancellationToken);
        var repaired = 0;

        foreach (var order in orders)
        {
            lineTotals.TryGetValue(order.Id, out var lines);
            var subtotal = RoundingPolicy.Money(lines?.Subtotal ?? 0m);
            var vat = RoundingPolicy.Money(lines?.Vat ?? 0m);
            var total = RoundingPolicy.Money(subtotal + vat);

            if (Math.Abs(order.Total - total) <= Tolerance
                && Math.Abs(order.Subtotal - subtotal) <= Tolerance
                && Math.Abs(order.VatAmount - vat) <= Tolerance)
            {
                continue;
            }

            var before = $"subtotal={order.Subtotal};vat={order.VatAmount};total={order.Total}";
            order.Subtotal = subtotal;
            order.VatAmount = vat;
            order.Total = total;
            repaired++;

            await _audit.WriteAsync("purchase.order.repair", "PurchaseOrder", order.Id.ToString(),
                oldValueJson: before,
                newValueJson: $"subtotal={subtotal};vat={vat};total={total}",
                reason: "إصلاح ترويسة أمر شراء لصالح مجموع السطور",
                cancellationToken: cancellationToken);
        }

        if (repaired > 0) await _db.SaveChangesAsync(cancellationToken);
        return Result.Success(repaired);
    }
}
