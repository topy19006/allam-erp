using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// مكوّنات تكلفة أمر التشغيل: خامات مصروفة + عمالة مسجّلة + هالك + حصة شغلانات الطباعة المربوطة.
/// <see cref="Total"/> هو اللي بيتقارن بـ<c>ActualCost</c> وقت الإغلاق، وهو اللي بيبني عليه
/// <see cref="AllamErp.Domain.Calculators.ProfitMath.ForOrder"/> ربح الأمر المفتوح.
/// </summary>
public sealed record OrderCostComponents(decimal Materials, decimal Labor, decimal Waste, decimal Linked,
    bool Incomplete)
{
    public decimal Total => Materials + Labor + Waste + Linked;

    public static OrderCostComponents Empty { get; } = new(0m, 0m, 0m, 0m, false);
}

/// <summary>
/// المصدر الواحد لمكوّنات تكلفة الأمر. الكارت (ربح أمر التشغيل) والتقرير (ربح أوامر التشغيل)
/// لازم يقراوا من هنا — قبل كده الكارت كان بيجمع خياطة + طباعة والتقرير بيجمع خامات + عمالة +
/// هالك + حصة الشغلانة، فأمر مفتوح واحد كان بيطلع رقمين.
/// </summary>
public static class OrderCostComponentsQuery
{
    public static async Task<IReadOnlyDictionary<int, OrderCostComponents>> ComputeAsync(IAppDbContext db,
        IReadOnlyList<int> orderIds, CancellationToken cancellationToken = default)
    {
        if (orderIds.Count == 0) return new Dictionary<int, OrderCostComponents>();

        var materials = await (
            from m in db.MaterialIssues
            join l in db.MaterialIssueLines on m.Id equals l.IssueId
            where orderIds.Contains(m.ProductionOrderId)
            group l.TotalCost by m.ProductionOrderId into g
            select new { OrderId = g.Key, Cost = g.Sum() }).ToDictionaryAsync(x => x.OrderId, x => x.Cost,
            cancellationToken);

        var labor = await (
            from l in db.ProductionLogs
            where orderIds.Contains(l.ProductionOrderId)
            group l.Wage by l.ProductionOrderId into g
            select new { OrderId = g.Key, Wage = g.Sum() }).ToDictionaryAsync(x => x.OrderId, x => x.Wage,
            cancellationToken);

        var waste = await db.WasteLogs
            .Where(w => w.ProductionOrderId != null && orderIds.Contains(w.ProductionOrderId.Value))
            .GroupBy(w => w.ProductionOrderId)
            .Select(g => new { OrderId = g.Key, Cost = g.Sum(x => x.CostValue) })
            .ToDictionaryAsync(x => x.OrderId ?? 0, x => x.Cost, cancellationToken);

        var jobIds = await db.PrintingJobs.AsNoTracking()
            .Where(j => !j.IsDeleted && j.ProductionOrderId != null && orderIds.Contains(j.ProductionOrderId.Value))
            .Select(j => new { j.Id, OrderId = j.ProductionOrderId!.Value })
            .ToListAsync(cancellationToken);
        var jobCosts = await new PrintingJobCostService(db)
            .ComputeAsync(jobIds.Select(j => j.Id).ToList(), cancellationToken);

        var result = new Dictionary<int, OrderCostComponents>();
        foreach (var orderId in orderIds)
        {
            var materialsCost = RoundingPolicy.Money(materials.TryGetValue(orderId, out var material) ? material : 0m);
            var laborCost = RoundingPolicy.Money(labor.TryGetValue(orderId, out var wage) ? wage : 0m);
            var wasteCost = RoundingPolicy.Money(waste.TryGetValue(orderId, out var lost) ? lost : 0m);

            var linked = jobIds.Where(j => j.OrderId == orderId && jobCosts.ContainsKey(j.Id))
                .Select(j => j.Id).ToList();
            // العمالة اللي اتنسبت لشغلانة طباعة بتتحسب في حصتها — فبتتشال من أجر الأمر نفسه
            // عشان مفيش سجل يتعدّد مرتين.
            var jobLabour = RoundingPolicy.Money(linked.Sum(id =>
                jobCosts[id].Labour - jobCosts[id].LinkedOrderLabour));
            laborCost = Math.Max(0m, laborCost - jobLabour);
            var linkedCost = RoundingPolicy.Money(linked.Sum(id => PrintingJobCostService.OrderShare(jobCosts[id])));
            var incomplete = linked.Any(id => !jobCosts[id].MaterialsActual || !jobCosts[id].LaborRecorded);

            result[orderId] = new OrderCostComponents(materialsCost, laborCost, wasteCost, linkedCost, incomplete);
        }

        return result;
    }
}
