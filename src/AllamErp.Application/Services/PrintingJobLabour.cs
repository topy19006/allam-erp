using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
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
            .Select(j => new { j.Id, OrderId = j.ProductionOrderId!.Value, j.QtyRequired })
            .ToListAsync(cancellationToken);
        if (jobs.Count == 0) return result;

        var orderIds = jobs.Select(j => j.OrderId).Distinct().ToList();

        // اللي بيشارك أمر الإنتاج لازم يتقري كله، مش اللي اتطلب بس: شاشة الإغلاق والشغلانة
        // الفردية بتسأل على أمر واحد، ولو حسبنا التوزيع على الأمر الواحد بس كل أمر هياخد الأجر
        // كامل تاني (٢٠٠ + ١٠٠ على أجر ٣٠٠ = ٦٠٠). التوزيع بيتحسب على كل أوامر الأمر، والنتيجة
        // بتترجع للأوامر المطلوبة (وغيرها مفيش ضرر — القارئ بيدوّر على اللي طلبه).
        var sharing = await db.PrintingJobs.AsNoTracking()
            .Where(j => j.ProductionOrderId != null && orderIds.Contains(j.ProductionOrderId!.Value) && !j.IsDeleted)
            .Select(j => new { j.Id, OrderId = j.ProductionOrderId!.Value, j.QtyRequired })
            .ToListAsync(cancellationToken);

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

        // العمالة بتتوزّع على أوامر الطباعة اللي بتشارك نفس أمر الإنتاج. قبل كده كل أمر كان
        // بياخد كامل أجر المرحلة، فأمرين على أمر إنتاج واحد بأجر ٣٠٠ كانوا بيطلّعوا ٦٠٠ —
        // تكلفة مضاعفة والهامش بيطلع أقل من الحقيقة. المجموع لازم يفضل أجر المرحلة نفسه.
        foreach (var orderId in orderIds)
        {
            var sharedJobs = sharing.Where(j => j.OrderId == orderId).ToList();
            if (sharedJobs.Count == 0) continue;

            var orderLogs = logs.Where(l => l.ProductionOrderId == orderId).ToList();
            var printingLogs = orderLogs
                .Where(l => l.StageId is int stage && printingStageIds.Contains(stage)).ToList();
            var isSilk = silkOrderIds.Contains(orderId);
            var mine = isSilk ? orderLogs : printingLogs;
            var total = mine.Sum(l => l.Wage);
            var rated = mine.Count(l => l.PieceRate > 0m);
            // «أجر الأمر المربوط» = اللي على الأمر من غير مرحلة الطباعة. للسلك بس، لأن أمر
            // الخياطة/الإنتاج أجوره مالهاش علاقة بالشغلانة (وإلا تتعدّد مرتين).
            var linkedOrderLabour = isSilk
                ? Math.Max(0m, orderLogs.Sum(l => l.Wage) - printingLogs.Sum(l => l.Wage))
                : 0m;

            var shares = Split(total, sharedJobs.Select(j => (decimal)j.QtyRequired).ToList());
            for (var i = 0; i < sharedJobs.Count; i++)
                result[sharedJobs[i].Id] = (shares[i], rated, linkedOrderLabour);
        }

        return result;
    }

    /// <summary>
    /// توزيع أجر واحد على أوامر بتشارك نفس أمر الإنتاج: بالكمية لو الكميات مختلفة، بالتساوي لو
    /// زي (أو مش محددة). آخر نصيب بياخد فرق التقريب عشان مجموع الأنصبة يساوي الأجر بالقرش.
    /// </summary>
    public static List<decimal> Split(decimal total, IReadOnlyList<decimal> quantities)
    {
        var count = quantities.Count;
        if (count == 0) return new List<decimal>();
        if (count == 1) return new List<decimal> { RoundingPolicy.Money(total) };

        var weights = quantities.Select(q => q > 0m ? q : 0m).ToList();
        var sum = weights.Sum();
        var equal = sum <= 0m || weights.Distinct().Count() == 1;

        var exact = new List<decimal>(count);
        for (var i = 0; i < count; i++)
            exact.Add(equal ? total / count : total * weights[i] / sum);

        var rounded = exact.Select(RoundingPolicy.Money).ToList();
        var diff = RoundingPolicy.Money(total) - rounded.Sum();
        if (diff != 0m)
        {
            var biggest = 0;
            for (var i = 1; i < count; i++)
                if (exact[i] > exact[biggest]) biggest = i;
            rounded[biggest] = RoundingPolicy.Money(rounded[biggest] + diff);
        }

        return rounded;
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
