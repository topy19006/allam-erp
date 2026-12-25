using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record OrderProfit(int OrderId, string OrderNumber, decimal Revenue, decimal SewingCost,
    decimal LinkedPrintingCost, decimal TotalCost, decimal Profit, decimal MarginPct,
    string CostBasis = "actual");

public sealed record StandaloneFinancial(decimal Revenue, decimal Cost, int JobCount);

public sealed record PrintingProfit(int JobId, string JobNumber, bool LinkedToOrder, decimal Revenue,
    decimal Cost, decimal Profit);

public sealed record DepartmentSummary(DateOnly FromDate, DateOnly ToDate, decimal SewingRevenue,
    decimal PrintingRevenue, decimal InvoicedRevenue, decimal SewingCost, decimal PrintingCost,
    decimal Profit, IReadOnlyList<OrderProfit> Orders, IReadOnlyList<PrintingProfit> Jobs);

/// <summary>
/// Profitability with the no-double-counting rule (FIN-02):
/// a printing job linked to a sewing order has its cost counted once, inside that order,
/// and its revenue is represented by the order price, never added again at department level.
/// A printing job that is not linked is counted once, as its own printing revenue and cost.
/// </summary>
public sealed class ProfitabilityService
{
    private readonly IAppDbContext _db;

    public ProfitabilityService(IAppDbContext db) => _db = db;

    public async Task<OrderProfit?> OrderProfitAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var order = await _db.ProductionOrders.AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        if (order is null) return null;

        var sewing = await SewingCostAsync(orderId, cancellationToken);
        var sewingCost = sewing.Cost;
        var linkedPrintingCost = await LinkedPrintingCostAsync(orderId, cancellationToken);
        var delivered = await _db.DeliveryNotes.Where(d => d.ProductionOrderId == orderId)
            .SumAsync(d => d.Qty, cancellationToken);
        var billedQty = delivered > 0 ? delivered : order.Qty;
        var revenue = RoundingPolicy.Money(billedQty * order.SalePrice);
        var totalCost = RoundingPolicy.Money(sewingCost + linkedPrintingCost);
        var profit = RoundingPolicy.Money(revenue - totalCost);
        var margin = revenue > 0m ? RoundingPolicy.Percent(profit / revenue * 100m) : 0m;

        return new OrderProfit(order.Id, order.OrderNumber, revenue, sewingCost, linkedPrintingCost,
            totalCost, profit, margin, sewing.Basis);
    }

    public async Task<PrintingProfit?> JobProfitAsync(int jobId, CancellationToken cancellationToken = default)
    {
        var job = await _db.PrintingJobs.AsNoTracking().Include(j => j.CostLines)
            .FirstOrDefaultAsync(j => j.Id == jobId, cancellationToken);
        if (job is null) return null;

        var revenue = PrintingCostingService.AmountDue(job.SalePricePerPiece, job.QtyRequired, job.QtyPrinted);
        var costLines = job.CostLines.Sum(c => c.Amount);
        var materials = await _db.MaterialIssueLines
            .Where(l => _db.MaterialIssues.Any(m => m.Id == l.IssueId && m.PrintingJobId == jobId))
            .SumAsync(l => l.TotalCost, cancellationToken);
        var wages = await _db.PrintingStageLogs.Where(s => s.JobId == jobId).SumAsync(s => s.Wage, cancellationToken);
        var cost = RoundingPolicy.Money(costLines + materials + wages);

        return new PrintingProfit(job.Id, job.JobNumber, job.ProductionOrderId is not null, revenue, cost,
            RoundingPolicy.Money(revenue - cost));
    }

    /// <summary>
    /// إيراد وتكلفة أوامر الطباعة المستقلة اللي تدخل التقرير المالي — بقاعدة FIN-02 بالحرف.
    /// </summary>
    public async Task<StandaloneFinancial> StandaloneFinancialAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var jobs = await _db.PrintingJobs.AsNoTracking()
            .Where(j => j.CreatedAt >= fromDate.ToDateTime(TimeOnly.MinValue)
                        && j.CreatedAt <= toDate.ToDateTime(TimeOnly.MaxValue))
            .Select(j => new
            {
                Linked = j.ProductionOrderId != null,
                j.Status,
                j.IsSettled,
                j.IsDeleted,
                j.QtyRequired,
                j.QtyPrinted,
                j.SalePricePerPiece,
                j.CostPerPiece
            })
            .ToListAsync(cancellationToken);

        var counted = jobs.Where(j => SilkFinancialRule.Counts(j.Linked, j.Status, j.IsSettled, j.IsDeleted)).ToList();

        var revenue = RoundingPolicy.Money(counted.Sum(j =>
            SilkFinancialRule.Revenue(j.SalePricePerPiece, j.QtyRequired, j.QtyPrinted)));
        var cost = RoundingPolicy.Money(counted.Sum(j =>
            SilkFinancialRule.Cost(j.CostPerPiece, j.QtyRequired, j.QtyPrinted)));

        return new StandaloneFinancial(revenue, cost, counted.Count);
    }

    /// <summary>Department summary for a period. Linked printing jobs never add revenue or cost twice.</summary>
    public async Task<DepartmentSummary> SummaryAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var orders = await _db.ProductionOrders.AsNoTracking()
            .Where(o => o.OrderDate >= fromDate && o.OrderDate <= toDate && !o.IsDeleted)
            .ToListAsync(cancellationToken);

        var orderProfits = new List<OrderProfit>();
        foreach (var order in orders)
        {
            var orderProfit = await OrderProfitAsync(order.Id, cancellationToken);
            if (orderProfit is not null) orderProfits.Add(orderProfit);
        }

        var jobs = await _db.PrintingJobs.AsNoTracking()
            .Where(j => !j.IsDeleted && j.CreatedAt >= fromDate.ToDateTime(TimeOnly.MinValue)
                        && j.CreatedAt <= toDate.ToDateTime(TimeOnly.MaxValue))
            .ToListAsync(cancellationToken);

        var jobProfits = new List<PrintingProfit>();
        foreach (var job in jobs)
        {
            var jobProfit = await JobProfitAsync(job.Id, cancellationToken);
            if (jobProfit is not null) jobProfits.Add(jobProfit);
        }

        var sewingRevenue = RoundingPolicy.Money(orderProfits.Sum(o => o.Revenue));
        var printingRevenue = RoundingPolicy.Money(jobProfits.Where(j => !j.LinkedToOrder).Sum(j => j.Revenue));
        var sewingCost = RoundingPolicy.Money(orderProfits.Sum(o => o.TotalCost));
        var printingCost = RoundingPolicy.Money(jobProfits.Where(j => !j.LinkedToOrder).Sum(j => j.Cost));

        var invoiced = await _db.Invoices.AsNoTracking()
            .Where(i => i.InvoiceDate >= fromDate && i.InvoiceDate <= toDate && !i.IsDeleted
                        && i.Status != "cancelled")
            .SumAsync(i => i.Total, cancellationToken);

        var profit = RoundingPolicy.Money(sewingRevenue + printingRevenue - sewingCost - printingCost);

        return new DepartmentSummary(fromDate, toDate, sewingRevenue, printingRevenue,
            RoundingPolicy.Money(invoiced), sewingCost, printingCost, profit, orderProfits, jobProfits);
    }

    /// <summary>
    /// تكلفة أمر الخياطة ومصدرها: الفعلي من الحركات (صرف · أجور مسجّلة · هالك)، ولو مفيش أي حركة
    /// بنرجع للتكلفة التقديرية اللي محرك القسم حسبها وقت الأمر — عشان الأمر اللي لسه ماتنفذش
    /// مايطلعش بربح ١٠٠٪ في تقرير «مين بيكسب ومين بيخسر».
    /// </summary>
    private async Task<(decimal Cost, string Basis)> SewingCostAsync(int orderId,
        CancellationToken cancellationToken)
    {
        var materials = await _db.MaterialIssueLines
            .Where(l => _db.MaterialIssues.Any(m => m.Id == l.IssueId && m.ProductionOrderId == orderId))
            .SumAsync(l => l.TotalCost, cancellationToken);

        var wages = await _db.ProductionLogs.Where(l => l.ProductionOrderId == orderId)
            .SumAsync(l => l.Wage, cancellationToken);

        var waste = await _db.WasteLogs.Where(w => w.ProductionOrderId == orderId)
            .SumAsync(w => w.CostValue, cancellationToken);

        var actual = RoundingPolicy.Money(materials + wages + waste);
        if (actual > 0m) return (actual, "actual");

        var estimated = await _db.ProductionOrders.AsNoTracking()
            .Where(o => o.Id == orderId).Select(o => o.EstimatedCost).FirstOrDefaultAsync(cancellationToken);
        return estimated > 0m ? (RoundingPolicy.Money(estimated), "estimated") : (actual, "actual");
    }

    private async Task<decimal> LinkedPrintingCostAsync(int orderId, CancellationToken cancellationToken)
    {
        var jobIds = await _db.PrintingJobs.Where(j => j.ProductionOrderId == orderId && !j.IsDeleted)
            .Select(j => j.Id).ToListAsync(cancellationToken);
        if (jobIds.Count == 0) return 0m;

        var costLines = await _db.PrintingCostLines.Where(c => jobIds.Contains(c.JobId))
            .SumAsync(c => c.Amount, cancellationToken);
        var materials = await _db.MaterialIssueLines
            .Where(l => _db.MaterialIssues.Any(m => m.Id == l.IssueId && m.PrintingJobId != null
                                                    && jobIds.Contains(m.PrintingJobId.Value)))
            .SumAsync(l => l.TotalCost, cancellationToken);
        var wages = await _db.PrintingStageLogs.Where(s => jobIds.Contains(s.JobId))
            .SumAsync(s => s.Wage, cancellationToken);

        return RoundingPolicy.Money(costLines + materials + wages);
    }
}
