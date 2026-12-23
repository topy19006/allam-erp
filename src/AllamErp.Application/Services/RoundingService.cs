using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record RoundingRow(DateOnly Date, string SourceType, int? SourceId, decimal Amount, bool Posted,
    int? JournalEntryId);

/// <summary>
/// فروق التقريب: أي فرق بين المبلغ بالقرش والمبلغ النظري بيتسجل هنا بدل ما يفضل مبعثر على
/// أرصدة العملاء، وبيترحّل قيد واحد مجمّع كل فترة على حساب «فروق تقريب».
/// </summary>
public sealed class RoundingService
{
    private readonly IAppDbContext _db;
    private readonly JournalPostingService _posting;
    private readonly IAuditWriter _audit;
    private readonly IClock _clock;

    public RoundingService(IAppDbContext db, JournalPostingService posting, IAuditWriter audit, IClock clock)
    {
        _db = db;
        _posting = posting;
        _audit = audit;
        _clock = clock;
    }

    /// <summary>تسجيل فرق تقريب. موجب = زيادة اتقبضت، سالب = ناقص.</summary>
    public async Task RecordAsync(DateOnly date, string sourceType, int? sourceId, decimal amount,
        bool posted = false, int? journalEntryId = null, CancellationToken cancellationToken = default)
    {
        var value = RoundingPolicy.Money(amount);
        if (value == 0m) return;

        _db.RoundingEntries.Add(new RoundingEntry
        {
            EntryDate = date,
            SourceType = sourceType,
            SourceId = sourceId,
            Amount = value,
            Posted = posted,
            JournalEntryId = journalEntryId,
            At = _clock.UtcNow
        });
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task<decimal> TotalAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var total = await _db.RoundingEntries.AsNoTracking()
            .Where(r => r.EntryDate >= fromDate && r.EntryDate <= toDate)
            .SumAsync(r => r.Amount, cancellationToken);
        return RoundingPolicy.Money(total);
    }

    public async Task<List<RoundingRow>> ListAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var rows = await _db.RoundingEntries.AsNoTracking()
            .Where(r => r.EntryDate >= fromDate && r.EntryDate <= toDate)
            .OrderBy(r => r.EntryDate).ThenBy(r => r.Id)
            .ToListAsync(cancellationToken);
        return rows.Select(r => new RoundingRow(r.EntryDate, r.SourceType, r.SourceId, r.Amount, r.Posted,
            r.JournalEntryId)).ToList();
    }

    /// <summary>
    /// ترحيل الفروق المتراكمة في شهر واحد بقيد واحد على حساب فروق التقريب، ومقابله الخزينة.
    /// </summary>
    public async Task<Result<JournalEntry?>> PostPendingAsync(string month,
        CancellationToken cancellationToken = default)
    {
        if (!DateTime.TryParseExact(month + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var parsed))
            return Result.Failure<JournalEntry?>(new Error("rounding.month", "صيغة الشهر غير صحيحة (yyyy-MM)"));

        var start = DateOnly.FromDateTime(parsed);
        var end = start.AddMonths(1).AddDays(-1);

        var pending = await _db.RoundingEntries
            .Where(r => !r.Posted && r.EntryDate >= start && r.EntryDate <= end)
            .ToListAsync(cancellationToken);

        if (pending.Count == 0) return Result.Success<JournalEntry?>(null);

        var total = RoundingPolicy.Money(pending.Sum(p => p.Amount));
        if (total == 0m)
        {
            foreach (var entry in pending) entry.Posted = true;
            await _db.SaveChangesAsync(cancellationToken);
            return Result.Success<JournalEntry?>(null);
        }

        var cashId = await _posting.ResolveAccountIdAsync(AccountKeys.Cash, cancellationToken);
        var roundingId = await _posting.ResolveAccountIdAsync(AccountKeys.RoundingDifference, cancellationToken);
        if (cashId is null || roundingId is null)
            return Result.Failure<JournalEntry?>(new Error("rounding.mapping", "ربط حسابات فروق التقريب غير مكتمل"));

        var amount = Math.Abs(total);
        var lines = total > 0m
            ? new[]
            {
                new JournalLineRequest(cashId.Value, amount, 0m, null, $"فروق تقريب {month}"),
                new JournalLineRequest(roundingId.Value, 0m, amount, null, "فروق تقريب متراكمة")
            }
            : new[]
            {
                new JournalLineRequest(roundingId.Value, amount, 0m, null, $"فروق تقريب {month}"),
                new JournalLineRequest(cashId.Value, 0m, amount, null, "فروق تقريب متراكمة")
            };

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);
        var posted = await _posting.PostAsync(new PostJournalRequest(end, lines, "system",
            $"ترحيل فروق تقريب شهر {month}", nameof(RoundingEntry)), cancellationToken);
        if (posted.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<JournalEntry?>(posted.Error);
        }

        foreach (var entry in pending)
        {
            entry.Posted = true;
            entry.JournalEntryId = posted.Value.Id;
        }

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await _audit.WriteAsync("rounding.post", nameof(RoundingEntry), month,
            newValueJson: total.ToString(System.Globalization.CultureInfo.InvariantCulture),
            cancellationToken: cancellationToken);

        return Result.Success<JournalEntry?>(posted.Value);
    }
}
