using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Domain.Common;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// تكلفة أمر الطباعة بتعريف واحد، في مكان واحد:
/// خامات فعلية (صرف − إرجاع) + عمالة المراحل + هالك + ماكينة + باقي بنود التكلفة.
/// لو مفيش صرف فعلي، الخامات بترجع للتقديري وبيرتفع علم <see cref="MaterialsActual"/> = false
/// عشان الشاشة تقول إن الرقم تقديري مش فعلي.
/// كل شاشة بتعرض ربحية أمر سلك بتقرا من هنا — ممنوع حساب تكلفة تاني في أي مكان.
/// </summary>
public sealed record PrintingJobCost(int JobId, decimal Materials, decimal Machine, decimal Labour,
    decimal Waste, decimal Other, decimal Total, bool MaterialsActual, bool LaborRecorded,
    decimal LinkedOrderLabour);

public sealed class PrintingJobCostService
{
    private readonly IAppDbContext _db;

    public PrintingJobCostService(IAppDbContext db) => _db = db;

    /// <summary>
    /// حصة الشغلانة جوه تكلفة أمر الإنتاج المربوط بيها = التعريف الواحد ناقص أجور مراحل أمر
    /// الإنتاج، لأن الأجور دي بتتحسب على جانب الأمر نفسه (SewingCost). القاعدة دي هي اللي
    /// بتمنع الأجر يتحسب مرتين: ٦٤٠ في شاشة الشغلانة، ٣٤٠ حصتها جوه الأمر.
    /// </summary>
    public static decimal OrderShare(PrintingJobCost cost) => cost.Total - cost.LinkedOrderLabour;

    private static readonly string[] MachineCategories = { "electricity", "machine", "rent", "depreciation" };

    private static readonly string[] MaterialCategories =
        { "ink", "screen", "film", "emulsion", "sensitizer", "blocker", "benzine", "solvent", "blanks" };

    public async Task<IReadOnlyDictionary<int, PrintingJobCost>> ComputeAsync(IReadOnlyCollection<int> jobIds,
        CancellationToken cancellationToken = default)
    {
        var ids = jobIds.Distinct().ToList();
        if (ids.Count == 0) return new Dictionary<int, PrintingJobCost>();

        // الخامات من المصدر الوحيد بتاعها (PrintingMaterialCost): صرف شاشة السلك والإرجاع،
        // وصرف المخزن العام المربوط بأمر الطباعة، من غير السندات الملغية.
        var actualByJob = await PrintingMaterialCost.ByJobAsync(_db, ids, cancellationToken);

        var costLines = await _db.PrintingCostLines.AsNoTracking()
            .Where(c => ids.Contains(c.JobId))
            .Select(c => new { c.JobId, c.Category, c.Amount })
            .ToListAsync(cancellationToken);

        var wages = await _db.PrintingStageLogs.AsNoTracking()
            .Where(l => ids.Contains(l.JobId))
            .GroupBy(l => l.JobId)
            .Select(g => new { JobId = g.Key, Wage = g.Sum(x => x.Wage), Rated = g.Count(x => x.PieceRate > 0m) })
            .ToListAsync(cancellationToken);

        // عمالة مراحل أمر الإنتاج المربوط (السلك بقى له أمر إنتاج بأربع مراحل) — نفس التعريف.
        var linked = await _db.PrintingJobs.AsNoTracking()
            .Where(j => ids.Contains(j.Id) && j.ProductionOrderId != null)
            .Select(j => new { j.Id, OrderId = j.ProductionOrderId!.Value })
            .ToListAsync(cancellationToken);
        var linkedOrderIds = linked.Select(x => x.OrderId).Distinct().ToList();

        // أجور مراحل أمر الإنتاج بتتحسب على الشغلانة بس لما الأمر يكون أمر إنتاج السلك اللي
        // اتعمل مخصوص عشان يحمل مراحلها. أمر خياطة/إنتاج تاني مربوط بشغلانة طباعة أجوره
        // بتتحسب على الأمر نفسه في SewingCost — لو زوّدناها هنا كمان، الأجر بيتحسب مرتين
        // (عيب حقيقي: شغلانة تكلفتها ٩٥٠٠ كانت بتطلع ١٣٥٠٠ لأن أجور الخياطة ٤٠٠٠ دخلت فيها).
        var silkOrderIds = await _db.ProductionOrders.AsNoTracking()
            .Where(o => linkedOrderIds.Contains(o.Id) && o.Department == Departments.Silk)
            .Select(o => o.Id)
            .ToListAsync(cancellationToken);

        var orderWages = await _db.ProductionLogs.AsNoTracking()
            .Where(l => silkOrderIds.Contains(l.ProductionOrderId))
            .GroupBy(l => l.ProductionOrderId)
            .Select(g => new { OrderId = g.Key, Wage = g.Sum(x => x.Wage), Rated = g.Count(x => x.PieceRate > 0m) })
            .ToListAsync(cancellationToken);

        var waste = await _db.PrintingQualityIssues.AsNoTracking()
            .Where(q => ids.Contains(q.JobId))
            .GroupBy(q => q.JobId)
            .Select(g => new { JobId = g.Key, Cost = g.Sum(x => x.Cost + x.ReprintCost) })
            .ToListAsync(cancellationToken);

        var result = new Dictionary<int, PrintingJobCost>(ids.Count);
        foreach (var id in ids)
        {
            var actual = actualByJob.GetValueOrDefault(id);

            var lines = costLines.Where(x => x.JobId == id).ToList();
            var estimatedMaterials = lines.Where(x => MaterialCategories.Contains(x.Category)).Sum(x => x.Amount);
            var machine = lines.Where(x => MachineCategories.Contains(x.Category)).Sum(x => x.Amount);
            var other = lines.Where(x => !MaterialCategories.Contains(x.Category)
                                         && !MachineCategories.Contains(x.Category)).Sum(x => x.Amount);

            var materialsActual = actual > 0m;
            var materials = materialsActual ? actual : estimatedMaterials;
            var wageRow = wages.FirstOrDefault(x => x.JobId == id);
            var linkedOrderId = linked.FirstOrDefault(x => x.Id == id)?.OrderId;
            var orderWageRow = linkedOrderId is int oid
                ? orderWages.FirstOrDefault(x => x.OrderId == oid)
                : null;
            var orderLabour = orderWageRow?.Wage ?? 0m;
            var labour = (wageRow?.Wage ?? 0m) + orderLabour;
            var laborRecorded = wageRow is { Rated: > 0 } || orderWageRow is { Rated: > 0 };
            var wasteCost = waste.FirstOrDefault(x => x.JobId == id)?.Cost ?? 0m;

            result[id] = new PrintingJobCost(id,
                RoundingPolicy.Money(materials), RoundingPolicy.Money(machine), RoundingPolicy.Money(labour),
                RoundingPolicy.Money(wasteCost), RoundingPolicy.Money(other),
                RoundingPolicy.Money(materials + machine + labour + wasteCost + other),
                materialsActual, laborRecorded, RoundingPolicy.Money(orderLabour));
        }

        return result;
    }
}
