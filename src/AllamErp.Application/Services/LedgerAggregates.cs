using AllamErp.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// تجميع حركة الحسابات على مستوى القاعدة (GROUP BY على رقم الحساب) بدل تحميل سطور القيود
/// في الذاكرة. الجمع بيفضل decimal بالظبط زي ما EF بيعمله — أي تقريب لقروش غيّر أرقام
/// اختبارات مطابقة الأستاذ، فمفيش تقريب هنا خالص.
/// </summary>
internal static class LedgerAggregates
{
    public readonly record struct Amounts(decimal Opening, decimal Debit, decimal Credit)
    {
        public decimal Closing => Opening + Debit - Credit;
    }

    /// <summary>حركة كل حساب من <paramref name="fromDate"/> (أو من البداية لو null) لحد <paramref name="toDate"/>.</summary>
    public static async Task<Dictionary<int, Amounts>> ByAccountAsync(IAppDbContext db, DateOnly? fromDate,
        DateOnly toDate, CancellationToken cancellationToken)
    {
        var startDate = fromDate ?? new DateOnly(1900, 1, 1);
        var openingRows = await (
            from line in db.JournalLines.AsNoTracking()
            join entry in db.JournalEntries.AsNoTracking() on line.JournalEntryId equals entry.Id
            where entry.IsPosted && entry.EntryDate < startDate
            group line by line.AccountId into g
            select new { AccountId = g.Key, Amount = g.Sum(x => x.Debit - x.Credit) })
            .ToListAsync(cancellationToken);

        var periodRows = await (
            from line in db.JournalLines.AsNoTracking()
            join entry in db.JournalEntries.AsNoTracking() on line.JournalEntryId equals entry.Id
            where entry.IsPosted && entry.EntryDate >= startDate && entry.EntryDate <= toDate
            group line by line.AccountId into g
            select new { AccountId = g.Key, Debit = g.Sum(x => x.Debit), Credit = g.Sum(x => x.Credit) })
            .ToListAsync(cancellationToken);

        var totals = new Dictionary<int, Amounts>();
        foreach (var row in openingRows) totals[row.AccountId] = new Amounts(row.Amount, 0m, 0m);
        foreach (var row in periodRows)
        {
            var current = totals.TryGetValue(row.AccountId, out var existing) ? existing : default;
            totals[row.AccountId] = new Amounts(current.Opening, row.Debit, row.Credit);
        }

        return totals;
    }
}
