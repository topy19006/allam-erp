using AllamErp.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// «المكافأة دي اتدفعت في مسير» سؤال واحد بيتسأل من مكانين: المسير (مايدفعهاش تاني) والمخالصة
/// (ماتحسبهاش تاني). العلامة هي <see cref="AllamErp.Domain.Entities.EmployeeAdjustment.PayrollRunId"/>،
/// وبس بتتحسب **مدفوعة** لو المسير اللي دفعها لسه مرحّل: لو قيده اتعكس، الفلوس رجعت والموظف لسه
/// مستحق، فالمكافأة ترجع تتحسب. عشان كده الدالة دي مش بتقرا العلامة لوحدها.
/// </summary>
public static class PayrollPaidAdjustments
{
    /// <summary>أرقام المسيرات اللي قيدها لسه مرحّل (مش معكوس).</summary>
    public static async Task<HashSet<int>> PostedRunIdsAsync(IAppDbContext db,
        CancellationToken cancellationToken = default)
    {
        var runs = await db.PayrollRuns.AsNoTracking()
            .Where(r => r.JournalEntryId != null)
            .Select(r => new { r.Id, EntryId = r.JournalEntryId!.Value })
            .ToListAsync(cancellationToken);
        if (runs.Count == 0) return new HashSet<int>();

        var reversedEntryIds = await db.JournalEntries.AsNoTracking()
            .Where(e => e.ReversedEntryId != null)
            .Select(e => e.ReversedEntryId!.Value)
            .ToListAsync(cancellationToken);
        var reversed = reversedEntryIds.ToHashSet();

        return runs.Where(r => !reversed.Contains(r.EntryId)).Select(r => r.Id).ToHashSet();
    }

    /// <summary>المكافأة اتدفعت خلاص في مسير قيده لسه مرحّل؟</summary>
    public static bool IsPaid(AllamErp.Domain.Entities.EmployeeAdjustment adjustment, HashSet<int> postedRunIds) =>
        adjustment.PayrollRunId is int runId && postedRunIds.Contains(runId);
}
