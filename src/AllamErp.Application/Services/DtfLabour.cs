using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// رقم عمالة أمر DTF ومصدره: الفعلي لو فيه أجر مسجّل على أمر الإنتاج المربوط،
/// والتقديري (من بنود تكلفة الأمر) لو مفيش. المصدر بيمشي مع الرقم عشان الشاشة تقول تقديري.
/// </summary>
public sealed record DtfLabourFigure(decimal Amount, string Source)
{
    public const string Actual = "actual";
    public const string Estimated = "estimated";
    public const string None = "none";

    public bool IsActual => Source == Actual;
}

/// <summary>
/// العمالة على أوامر DTF من مكان واحد. ربحية الأوامر وأرباح الأقسام بيقروا من هنا،
/// فمستحيل يبقى لنفس الأمر رقمين: أجر مسجّل → الفعلي في التقريرين، مفيش → التقديري ومعلّم.
/// </summary>
public static class DtfLabour
{
    public static async Task<IReadOnlyDictionary<int, DtfLabourFigure>> ByOrderAsync(IAppDbContext db,
        IReadOnlyList<(int OrderId, int? ProductionOrderId)> orders, DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var figures = new Dictionary<int, DtfLabourFigure>();
        if (orders.Count == 0) return figures;

        var orderIds = orders.Select(o => o.OrderId).Distinct().ToList();
        var estimatedByOrder = await db.DtfOrderCostLines.AsNoTracking()
            .Where(l => orderIds.Contains(l.OrderId) && l.Category == DtfCostCategory.Labour)
            .GroupBy(l => l.OrderId)
            .Select(g => new { OrderId = g.Key, Amount = g.Sum(x => x.Amount) })
            .ToDictionaryAsync(x => x.OrderId, x => x.Amount, cancellationToken);

        var linkedOrderIds = orders.Where(o => o.ProductionOrderId is not null)
            .Select(o => o.ProductionOrderId!.Value)
            .Distinct()
            .ToList();

        var wagesByProductionOrder = linkedOrderIds.Count == 0
            ? new Dictionary<int, decimal>()
            : await (
                from l in db.ProductionLogs
                where linkedOrderIds.Contains(l.ProductionOrderId)
                      && l.WorkDate >= fromDate && l.WorkDate <= toDate
                group l.Wage by l.ProductionOrderId into g
                select new { OrderId = g.Key, Wage = g.Sum() })
                .ToDictionaryAsync(x => x.OrderId, x => x.Wage, cancellationToken);

        foreach (var order in orders)
        {
            var actual = order.ProductionOrderId is int linked && wagesByProductionOrder.TryGetValue(linked, out var wage)
                ? wage
                : 0m;
            var estimated = estimatedByOrder.TryGetValue(order.OrderId, out var value) ? value : 0m;

            figures[order.OrderId] = actual > 0m
                ? new DtfLabourFigure(RoundingPolicy.Money(actual), DtfLabourFigure.Actual)
                : estimated > 0m
                    ? new DtfLabourFigure(RoundingPolicy.Money(estimated), DtfLabourFigure.Estimated)
                    : new DtfLabourFigure(0m, DtfLabourFigure.None);
        }

        return figures;
    }
}
