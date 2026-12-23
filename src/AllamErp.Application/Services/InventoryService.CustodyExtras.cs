using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>عهدة متأخرة: مين معاه إيه وبقالها كام يوم.</summary>
public sealed record CustodyOverdueRow(int CustodyId, string CustodyNumber, string CustodianName, DateOnly IssueDate,
    DateOnly? DueDate, int DaysLate, decimal OpenValue);

/// <summary>عمر العهدة لكل عامل: القيمة المفتوحة وأقدم عهدة.</summary>
public sealed record CustodyAgeRow(string CustodianName, int OpenCount, decimal OpenValue, int OldestDays,
    int OverdueCount);

/// <summary>
/// متابعة عهدة الورشة (بند ١٠٧): تنبيه للمتأخر، ومنع صرف جديد للي عنده عهدة متأخرة،
/// وتقرير عمر العهدة لكل عامل.
/// </summary>
public sealed partial class InventoryService
{
    private async Task<int> CustodyOverdueDaysAsync(CancellationToken cancellationToken) =>
        (int)await _settings.GetDecimalAsync("Stock.CustodyOverdueDays", 14m, cancellationToken);

    /// <summary>العهد المتأخرة: فاتت مدة الرجوع (أو تاريخ الاستحقاق) ولسه فيها كميات.</summary>
    public async Task<IReadOnlyList<CustodyOverdueRow>> OverdueCustodiesAsync(CancellationToken cancellationToken = default)
    {
        var today = _clock.Today;
        var graceDays = await CustodyOverdueDaysAsync(cancellationToken);

        var custodies = await _db.WorkshopCustodies.AsNoTracking().Include(c => c.Lines)
            .Where(c => c.Status == "open")
            .ToListAsync(cancellationToken);

        var rows = new List<CustodyOverdueRow>();
        foreach (var custody in custodies)
        {
            var openValue = RoundingPolicy.Money(custody.Lines
                .Sum(l => Math.Max(0m, l.Qty - l.ReturnedQty - l.ConsumedQty) * l.UnitCost));
            if (openValue <= 0m) continue;

            var due = custody.DueDate ?? custody.IssueDate.AddDays(graceDays);
            if (due >= today) continue;

            rows.Add(new CustodyOverdueRow(custody.Id, custody.CustodyNumber, custody.CustodianName,
                custody.IssueDate, custody.DueDate, today.DayNumber - due.DayNumber, openValue));
        }

        return rows.OrderByDescending(row => row.DaysLate).ToList();
    }

    /// <summary>منع صرف عهدة جديدة للي عنده عهدة متأخرة.</summary>
    public async Task<Result> EnsureCustodianClearAsync(string custodianName, CancellationToken cancellationToken = default)
    {
        var blockOverdue = await _settings.GetBoolAsync("Stock.BlockCustodyWhenOverdue", true, cancellationToken);
        if (!blockOverdue || string.IsNullOrWhiteSpace(custodianName)) return Result.Success();

        var overdue = await OverdueCustodiesAsync(cancellationToken);
        var match = overdue.FirstOrDefault(row =>
            string.Equals(row.CustodianName.Trim(), custodianName.Trim(), StringComparison.OrdinalIgnoreCase));
        if (match is null) return Result.Success();

        return Result.Failure(new Error("custody.overdue",
            $"عند {match.CustodianName} عهدة متأخرة {match.DaysLate} يوم بقيمة {match.OpenValue} — لازم ترجع أو تتسوّى قبل صرف عهدة جديدة"));
    }

    /// <summary>تقرير عمر العهدة لكل عامل.</summary>
    public async Task<IReadOnlyList<CustodyAgeRow>> CustodyAgeReportAsync(CancellationToken cancellationToken = default)
    {
        var today = _clock.Today;
        var graceDays = await CustodyOverdueDaysAsync(cancellationToken);

        var custodies = await _db.WorkshopCustodies.AsNoTracking().Include(c => c.Lines)
            .Where(c => c.Status == "open")
            .ToListAsync(cancellationToken);

        return custodies
            .GroupBy(c => c.CustodianName)
            .Select(group =>
            {
                var openValue = RoundingPolicy.Money(group.Sum(c => c.Lines
                    .Sum(l => Math.Max(0m, l.Qty - l.ReturnedQty - l.ConsumedQty) * l.UnitCost)));
                var oldest = group.Max(c => today.DayNumber - c.IssueDate.DayNumber);
                var overdue = group.Count(c => (c.DueDate ?? c.IssueDate.AddDays(graceDays)) < today);
                return new CustodyAgeRow(group.Key, group.Count(), openValue, oldest, overdue);
            })
            .Where(row => row.OpenValue > 0m)
            .OrderByDescending(row => row.OldestDays)
            .ToList();
    }
}
