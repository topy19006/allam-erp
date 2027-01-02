using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// مكوّنات تكلفة أمر الإنتاج بصيغة الإغلاق: خامات مرحّلة + أجور + هالك + طباعة مربوطة + مكن + سبليميشن.
/// </summary>
public sealed record ProductionCostFigures(decimal Materials, decimal Wages, decimal Waste,
    decimal Printing, decimal Machine, decimal Sublimation)
{
    public decimal Total => RoundingPolicy.Money(Materials + Wages + Waste + Printing + Machine + Sublimation);
}

/// <summary>
/// صيغة تكلفة الأمر في مكان واحد. <see cref="ProductionService.CloseOrderAsync"/> بيثبّت الرقم ده،
/// وكشف «الأوامر المقفولة اللي اتغيّرت تكلفتها بعد الإغلاق» بيقارن بيه. قبل كده كانت الصيغة جوه
/// الإغلاق بس، وأي مقارنة تانية كانت هتقارن بتعريف مختلف وتطلع فروق وهمية (مكن وسبليميشن).
/// </summary>
public static class ProductionCostFiguresCalculator
{
    /// <summary>تكلفة أوامر كتير في استعلامات مجمّعة — نفس الأرقام اللي أمر واحد بيطلعها.</summary>
    public static async Task<Dictionary<int, ProductionCostFigures>> ForOrdersAsync(IAppDbContext db,
        IReadOnlyList<ProductionOrder> orders, CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<int, ProductionCostFigures>(orders.Count);
        if (orders.Count == 0) return result;

        var ids = orders.Select(o => o.Id).ToList();

        var materials = await (from line in db.MaterialIssueLines
                               join issue in db.MaterialIssues on line.IssueId equals issue.Id
                               where ids.Contains(issue.ProductionOrderId) && issue.Status == "posted"
                               group line.TotalCost by issue.ProductionOrderId into g
                               select new { OrderId = g.Key, Cost = g.Sum() })
            .ToDictionaryAsync(x => x.OrderId, x => x.Cost, cancellationToken);

        var wages = await db.ProductionLogs.Where(l => ids.Contains(l.ProductionOrderId))
            .GroupBy(l => l.ProductionOrderId)
            .Select(g => new { OrderId = g.Key, Wage = g.Sum(l => l.Wage) })
            .ToDictionaryAsync(x => x.OrderId, x => x.Wage, cancellationToken);

        var waste = await db.WasteLogs.Where(w => w.ProductionOrderId != null
                                                  && ids.Contains(w.ProductionOrderId.Value))
            .GroupBy(w => w.ProductionOrderId!.Value)
            .Select(g => new { OrderId = g.Key, Cost = g.Sum(w => w.CostValue) })
            .ToDictionaryAsync(x => x.OrderId, x => x.Cost, cancellationToken);

        // الطباعة المربوطة: بنود تكلفة الشغلانة + خامات الطباعة — نفس تعريف الإغلاق بالحرف.
        var jobs = await db.PrintingJobs.AsNoTracking()
            .Where(j => !j.IsDeleted && j.ProductionOrderId != null
                        && ids.Contains(j.ProductionOrderId.Value))
            .Select(j => new { j.Id, OrderId = j.ProductionOrderId!.Value })
            .ToListAsync(cancellationToken);

        var printingByOrder = new Dictionary<int, decimal>();
        if (jobs.Count > 0)
        {
            var jobIds = jobs.Select(j => j.Id).ToList();
            var costLines = await db.PrintingCostLines.Where(c => jobIds.Contains(c.JobId))
                .GroupBy(c => c.JobId)
                .Select(g => new { JobId = g.Key, Amount = g.Sum(c => c.Amount) })
                .ToDictionaryAsync(x => x.JobId, x => x.Amount, cancellationToken);
            var jobMaterials = await PrintingMaterialCost.ByJobAsync(db, jobIds, cancellationToken);

            foreach (var job in jobs)
            {
                var cost = RoundingPolicy.Money(costLines.GetValueOrDefault(job.Id)
                                                + jobMaterials.GetValueOrDefault(job.Id));
                printingByOrder[job.OrderId] = printingByOrder.GetValueOrDefault(job.OrderId) + cost;
            }
        }

        var sublimation = await db.SublimationOrders
            .Where(o => o.ProductionOrderId != null && !o.IsDeleted
                        && ids.Contains(o.ProductionOrderId.Value)
                        && o.Status != SublimationStatus.Cancelled)
            .GroupBy(o => o.ProductionOrderId!.Value)
            .Select(g => new { OrderId = g.Key, Cost = g.Sum(o => o.TotalCost) })
            .ToDictionaryAsync(x => x.OrderId, x => x.Cost, cancellationToken);

        foreach (var order in orders)
        {
            var machineRate = order.MachineOwned ? order.MachineDepreciationPerUnit : order.MachineOutsourcePerUnit;
            result[order.Id] = new ProductionCostFigures(
                RoundingPolicy.Money(materials.GetValueOrDefault(order.Id)),
                RoundingPolicy.Money(wages.GetValueOrDefault(order.Id)),
                RoundingPolicy.Money(waste.GetValueOrDefault(order.Id)),
                RoundingPolicy.Money(printingByOrder.GetValueOrDefault(order.Id)),
                RoundingPolicy.Money(machineRate * order.Qty),
                RoundingPolicy.Money(sublimation.GetValueOrDefault(order.Id)));
        }

        return result;
    }

    public static async Task<ProductionCostFigures> ForOrderAsync(IAppDbContext db, ProductionOrder order,
        CancellationToken cancellationToken = default) =>
        (await ForOrdersAsync(db, new[] { order }, cancellationToken))[order.Id];
}
