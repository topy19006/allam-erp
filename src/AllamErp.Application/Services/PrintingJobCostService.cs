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


        // عمالة الشغلانة من المصدر الواحد (ProductionLogs) بقاعدة واحدة في PrintingJobLabour:
        // مرحلة الطباعة بس على أمر الإنتاج المربوط، إلا لو الأمر أمر سلك مخصوص للشغلانة.
        var labourByJob = await PrintingJobLabour.ByJobAsync(_db, ids, cancellationToken);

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
            // العمالة من سجلات أمر الإنتاج المربوط بس — ده المصدر اللي المسير بيقرا منه
            // واللي السلك بيكتب فيه. جدول PrintingStageLogs مالوش كاتب من الشاشة،
            // وقراءته كانت بتخلي أي أجر قديم يتعدّد أو يضيع.
            var jobLabour = labourByJob.TryGetValue(id, out var jl) ? jl : (Labour: 0m, Rated: 0, LinkedOrderLabour: 0m);
            var orderLabour = jobLabour.LinkedOrderLabour;
            var labour = jobLabour.Labour;
            var laborRecorded = jobLabour.Rated > 0;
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
