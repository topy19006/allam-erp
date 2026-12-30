using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Services;

/// <summary>
/// بيبني الملخصات الشهرية من التفصيلي: صف واحد لكل شهر/قسم وكل شهر/صنف/مخزن.
/// التقارير التجميعية بتقرا منه بدل ما تلف على سطور الإنتاج والهالك والمخزون كل مرة.
///
/// التجميع في الذاكرة مش في SQL: المخطط بيخزّن الـdecimal كنص، وSUM جوه SQLite على النص
/// أبطأ من التجميع في الذاكرة (مقيس: departments ٤.٣ ← ٦.٥ ثانية لما اتجمّع في SQL).
/// إعادة البناء بتتم مرة واحدة (عند الترقية أو من النسخ الاحتياطي) فثوانيها مش مشكلة.
/// </summary>
public sealed class MonthlySummaryService
{
    private readonly AppDbContext _db;
    private readonly IClock _clock;

    public MonthlySummaryService(AppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task<MonthlySummaryRebuildResult> RebuildAsync(CancellationToken cancellationToken = default)
    {
        var now = _clock.UtcNow;

        var orders = await _db.ProductionOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && o.Status != "cancelled")
            .Select(o => new { o.OrderDate, o.Department, o.Qty, o.ActualCost, o.EstimatedCost, o.SalePrice })
            .ToListAsync(cancellationToken);

        var logs = await _db.ProductionLogs.AsNoTracking()
            .Join(_db.ProductionOrders.AsNoTracking(), l => l.ProductionOrderId, o => o.Id,
                (l, o) => new { l.WorkDate, o.Department, l.QtyGood, l.QtyDefect, l.Wage })
            .ToListAsync(cancellationToken);

        var waste = await _db.WasteLogs.AsNoTracking()
            .Join(_db.ProductionOrders.AsNoTracking(), w => w.ProductionOrderId, o => o.Id,
                (w, o) => new { w.WorkDate, o.Department, w.Qty, w.CostValue })
            .ToListAsync(cancellationToken);

        var departments = new Dictionary<(string Month, string Department), MonthlyDepartmentSummary>();

        MonthlyDepartmentSummary Row(string month, string department)
        {
            var key = (month, department ?? string.Empty);
            if (!departments.TryGetValue(key, out var row))
            {
                row = new MonthlyDepartmentSummary { Month = month, Department = department ?? string.Empty };
                departments[key] = row;
            }

            return row;
        }

        foreach (var order in orders)
        {
            var row = Row(Month(order.OrderDate), order.Department);
            row.Orders++;
            row.Qty += order.Qty;
            row.Cost += order.ActualCost > 0m ? order.ActualCost : order.EstimatedCost;
            row.Revenue += order.SalePrice * order.Qty;
        }

        foreach (var log in logs)
        {
            var row = Row(Month(log.WorkDate), log.Department);
            row.GoodQty += log.QtyGood;
            row.DefectQty += log.QtyDefect;
            row.Wage += log.Wage;
        }

        foreach (var item in waste)
        {
            var row = Row(Month(item.WorkDate), item.Department);
            row.WasteQty += item.Qty;
            row.WasteValue += item.CostValue;
        }

        // أوامر الطباعة: تكلفتها وإنتاجها وهالكها متسجلين عليها مش على أمر الإنتاج،
        // فلو الملخص ماحسبهمش القسم بيطلع هامش ١٠٠٪ وتكلفة صفر (زي ما كان في التقرير التفصيلي).
        var jobs = await _db.PrintingJobs.AsNoTracking()
            .Where(j => !j.IsDeleted)
            .Select(j => new { j.CreatedAt, j.Department, j.QtyPrinted, j.DefectQty, j.ActualCost })
            .ToListAsync(cancellationToken);

        foreach (var job in jobs)
        {
            var row = Row(Month(DateOnly.FromDateTime(job.CreatedAt)), job.Department);
            row.GoodQty += job.QtyPrinted;
            row.DefectQty += job.DefectQty;
            row.Cost += job.ActualCost;
        }

        var movements = await _db.StockMovements.AsNoTracking()
            .Select(m => new { m.CreatedAt, m.ItemId, m.WarehouseId, m.MovementType, m.Qty, m.TotalCost })
            .ToListAsync(cancellationToken);

        var flows = new Dictionary<(string Month, int ItemId, int WarehouseId), MonthlyItemFlowSummary>();
        foreach (var movement in movements)
        {
            var month = Month(DateOnly.FromDateTime(movement.CreatedAt));
            var key = (month, movement.ItemId, movement.WarehouseId);
            if (!flows.TryGetValue(key, out var row))
            {
                row = new MonthlyItemFlowSummary { Month = month, ItemId = movement.ItemId, WarehouseId = movement.WarehouseId };
                flows[key] = row;
            }

            if (movement.MovementType == "in")
            {
                row.PurchasedQty += Math.Abs(movement.Qty);
                row.PurchasedValue += movement.TotalCost;
            }
            else
            {
                row.ConsumedQty += Math.Abs(movement.Qty);
                row.ConsumedValue += movement.TotalCost;
            }
        }

        // ملخص العملاء: نفس فكرة الملخصات — إجمالي الفواتير والمحصّل والمرتجعات لكل شهر/عميل.
        var invoices = await _db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.Status != "cancelled")
            .Select(i => new { i.InvoiceDate, i.CustomerId, i.Total, i.BaseTotal })
            .ToListAsync(cancellationToken);

        // التحصيل من سندات القبض — نفس مصدر كشف الحساب.
        var receipts = await _db.Vouchers.AsNoTracking()
            .Where(v => v.PartyType == "customer" && v.PartyId != null
                        && v.VoucherType == "receipt" && v.Status != "cancelled")
            .Select(v => new { v.VoucherDate, v.PartyId, v.Amount, v.BaseAmount })
            .ToListAsync(cancellationToken);

        var creditNotes = await _db.CreditNotes.AsNoTracking()
            .Select(n => new { n.IssueDate, n.CustomerId, n.Total })
            .ToListAsync(cancellationToken);

        var balances = new Dictionary<(string Month, int CustomerId), MonthlyCustomerBalanceSummary>();
        MonthlyCustomerBalanceSummary BalanceRow(DateOnly date, int customerId)
        {
            var key = (Month(date), customerId);
            if (!balances.TryGetValue(key, out var row))
            {
                row = new MonthlyCustomerBalanceSummary { Month = key.Item1, CustomerId = customerId };
                balances[key] = row;
            }

            return row;
        }

        foreach (var invoice in invoices)
        {
            var row = BalanceRow(invoice.InvoiceDate, invoice.CustomerId);
            row.Invoiced += invoice.BaseTotal != 0m ? invoice.BaseTotal : invoice.Total;
            row.Documents++;
        }

        foreach (var receipt in receipts)
        {
            var amount = receipt.BaseAmount != 0m ? receipt.BaseAmount : receipt.Amount;
            BalanceRow(receipt.VoucherDate, receipt.PartyId!.Value).Collected += amount;
        }

        foreach (var note in creditNotes)
            BalanceRow(note.IssueDate, note.CustomerId).Credited += note.Total;

        foreach (var row in balances.Values) row.Remaining = row.Invoiced - row.Collected - row.Credited;

        await _db.MonthlyDepartmentSummaries.ExecuteDeleteAsync(cancellationToken);
        await _db.MonthlyItemFlowSummaries.ExecuteDeleteAsync(cancellationToken);
        await _db.MonthlyCustomerBalanceSummaries.ExecuteDeleteAsync(cancellationToken);

        foreach (var row in departments.Values) row.UpdatedAt = now;
        foreach (var row in flows.Values) row.UpdatedAt = now;
        foreach (var row in balances.Values) row.UpdatedAt = now;

        _db.MonthlyDepartmentSummaries.AddRange(departments.Values);
        _db.MonthlyItemFlowSummaries.AddRange(flows.Values);
        _db.MonthlyCustomerBalanceSummaries.AddRange(balances.Values);
        await _db.SaveChangesAsync(cancellationToken);

        return new MonthlySummaryRebuildResult(departments.Count, flows.Count, orders.Count, movements.Count,
            balances.Count);
    }

    private static string Month(DateOnly date) => date.ToString("yyyy-MM");
}

public sealed record MonthlySummaryRebuildResult(int DepartmentRows, int ItemFlowRows, int Orders, int Movements,
    int CustomerRows = 0);
