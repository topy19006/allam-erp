using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// تكلفة خامات أوامر الطباعة — من المصدرين اللي بيسجّلوا صرف فعلي، مش من جداول أوامر الإنتاج:
/// <list type="number">
/// <item>صرف شاشة السلك سكرين: <c>PrintingMaterialIssues</c> / <c>PrintingMaterialIssueLines</c>،
/// والإرجاع بيتخصم.</item>
/// <item>صرف المخزن العام على أمر طباعة: <c>MaterialIssues</c> اللي عليها <c>PrintingJobId</c>.</item>
/// </list>
/// قبل كده شاشات الربحية كانت بتقرا الجدول التاني بس، فتكلفة الحبر اللي اتصرف من شاشة السلك
/// كانت بتطلع صفر — أمر طباعة اتكلف ٥٤٠٠ كان بيطلع تكلفته ٣٠ وهامشه ٩٩٫٨٪.
/// </summary>
public static class PrintingMaterialCost
{
    /// <summary>تكلفة خامات كل أمر طباعة، بحد أدنى صفر (الإرجاع ما ينزلش التكلفة تحت الصفر).</summary>
    public static async Task<Dictionary<int, decimal>> ByJobAsync(IAppDbContext db, IReadOnlyList<int> jobIds,
        CancellationToken cancellationToken = default)
    {
        if (jobIds.Count == 0) return new Dictionary<int, decimal>();

        var totals = new Dictionary<int, decimal>();

        // ١) صرف شاشة السلك: kind = issue / return.
        var printingIssues = await db.PrintingMaterialIssues.AsNoTracking()
            .Where(issue => jobIds.Contains(issue.JobId))
            .Select(issue => new { issue.JobId, issue.Kind, issue.TotalCost })
            .ToListAsync(cancellationToken);

        foreach (var issue in printingIssues)
        {
            var signed = string.Equals(issue.Kind, "return", StringComparison.OrdinalIgnoreCase)
                ? -issue.TotalCost
                : issue.TotalCost;
            totals[issue.JobId] = totals.GetValueOrDefault(issue.JobId) + signed;
        }

        // ٢) صرف المخزن العام على أمر طباعة. السند الملغي مستثنى: إلغاء السند بيرجّع الكمية
        // للمخزن ويعكس القيد (Inventory مدين / COGS دائن)، فالخامة ما خرجتش يبقى مش تكلفة.
        var inventoryIssues = await (
            from line in db.MaterialIssueLines.AsNoTracking()
            join issue in db.MaterialIssues.AsNoTracking() on line.IssueId equals issue.Id
            where issue.PrintingJobId != null && jobIds.Contains(issue.PrintingJobId.Value)
                  && issue.Status != "cancelled"
            select new { JobId = issue.PrintingJobId!.Value, line.TotalCost })
            .ToListAsync(cancellationToken);

        foreach (var line in inventoryIssues)
            totals[line.JobId] = totals.GetValueOrDefault(line.JobId) + line.TotalCost;

        return totals.ToDictionary(pair => pair.Key, pair => RoundingPolicy.Money(Math.Max(0m, pair.Value)));
    }

    /// <summary>تكلفة خامات أمر طباعة واحد.</summary>
    public static async Task<decimal> ForJobAsync(IAppDbContext db, int jobId,
        CancellationToken cancellationToken = default)
    {
        var totals = await ByJobAsync(db, new[] { jobId }, cancellationToken);
        return totals.GetValueOrDefault(jobId);
    }
}
