using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// عمالة شغلانة الطباعة من المصدر الواحد (<c>ProductionLogs</c>).
/// القاعدة: الشغلانة هي شغلانة الطباعة، فتكلفتها = سجلات <b>مرحلة الطباعة</b> بس على أمر الإنتاج
/// المربوط — إلا لو أمر الإنتاج ده اتعمل مخصوص للسلك عشان يحمل مراحله (قسم السلك)، ساعتها كل
/// سجلات الأمر تبقى للشغلانة. اللي مايتنسبش لشغلانة يفضل على الأمر نفسه، فمفيش سجل بيتحسب مرتين.
/// </summary>
public static class PrintingJobLabour
{
    public static async Task<Dictionary<int, (decimal Labour, int Rated, decimal LinkedOrderLabour)>> ByJobAsync(
        IAppDbContext db, IReadOnlyList<int> jobIds, CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<int, (decimal Labour, int Rated, decimal LinkedOrderLabour)>();
        if (jobIds.Count == 0) return result;

        var jobs = await db.PrintingJobs.AsNoTracking()
            .Where(j => jobIds.Contains(j.Id) && j.ProductionOrderId != null && !j.IsDeleted)
            .Select(j => new { j.Id, OrderId = j.ProductionOrderId!.Value })
            .ToListAsync(cancellationToken);
        if (jobs.Count == 0) return result;

        var orderIds = jobs.Select(j => j.OrderId).Distinct().ToList();

        var silkOrderIds = await db.ProductionOrders.AsNoTracking()
            .Where(o => orderIds.Contains(o.Id) && o.Department == Departments.Silk)
            .Select(o => o.Id)
            .ToListAsync(cancellationToken);

        var printingStageIds = await db.ProductionStages.AsNoTracking()
            .Where(s => s.Name == "طباعة")
            .Select(s => s.Id)
            .ToListAsync(cancellationToken);

        var logs = await db.ProductionLogs.AsNoTracking()
            .Where(l => orderIds.Contains(l.ProductionOrderId))
            .Select(l => new { l.ProductionOrderId, l.StageId, l.Wage, l.PieceRate })
            .ToListAsync(cancellationToken);

        foreach (var job in jobs)
        {
            var orderLogs = logs.Where(l => l.ProductionOrderId == job.OrderId).ToList();
            var printingLogs = orderLogs
                .Where(l => l.StageId is int stage && printingStageIds.Contains(stage)).ToList();
            var isSilk = silkOrderIds.Contains(job.OrderId);
            var mine = isSilk ? orderLogs : printingLogs;
            // «أجر الأمر المربوط» = اللي على الأمر من غير مرحلة الطباعة. للسلك بس، لأن أمر
            // الخياطة/الإنتاج أجوره مالهاش علاقة بالشغلانة (وإلا تتعدّد مرتين).
            var linkedOrderLabour = isSilk
                ? orderLogs.Sum(l => l.Wage) - printingLogs.Sum(l => l.Wage)
                : 0m;
            result[job.Id] = (mine.Sum(l => l.Wage), mine.Count(l => l.PieceRate > 0m),
                Math.Max(0m, linkedOrderLabour));
        }

        return result;
    }

    /// <summary>أجر الأمر اللي لسه على الأمر نفسه = كل سجلاته ناقص اللي اتنسب لشغلانة طباعة مربوطة.</summary>
    public static async Task<decimal> OrderOwnLabourAsync(IAppDbContext db, int orderId,
        CancellationToken cancellationToken = default)
    {
        var total = await db.ProductionLogs.Where(l => l.ProductionOrderId == orderId)
            .SumAsync(l => (decimal?)l.Wage, cancellationToken) ?? 0m;
        if (total == 0m) return 0m;

        var jobIds = await db.PrintingJobs.AsNoTracking()
            .Where(j => j.ProductionOrderId == orderId && !j.IsDeleted)
            .Select(j => j.Id)
            .ToListAsync(cancellationToken);
        if (jobIds.Count == 0) return total;

        var byJob = await ByJobAsync(db, jobIds, cancellationToken);
        var taken = byJob.Values.Sum(v => v.Labour);
        return Math.Max(0m, total - taken);
    }
}
