using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record CashCountRow(int Id, DateOnly Date, int CashBoxId, string CashBoxName, decimal BookBalance,
    decimal CountedBalance, decimal Difference, string Status, int? JournalEntryId);

/// <summary>
/// جرد الكاش: المعدود فعليًا مقابل الدفتري، وفرق الجرد بيتعمل بقيد مستقل على حساب
/// «فروق جرد الخزينة» ورصيد الخزنة بيتظبط على المعدود.
/// </summary>
public sealed class CashCountService
{
    private readonly IAppDbContext _db;
    private readonly JournalPostingService _posting;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public CashCountService(IAppDbContext db, JournalPostingService posting, IAuditWriter audit,
        ICurrentUser currentUser, IClock clock)
    {
        _db = db;
        _posting = posting;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<Result<CashCount>> CountAsync(int cashBoxId, DateOnly date, decimal countedBalance,
        string? notes, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Accounting, PermissionAction.Create))
            return Result.Failure<CashCount>(new Error("cashcount.permission", "لا تملك صلاحية جرد الخزنة"));
        if (countedBalance < 0m)
            return Result.Failure<CashCount>(new Error("cashcount.counted", "المبلغ المعدود لا يكون سالبًا"));

        var box = await _db.CashBoxes.FirstOrDefaultAsync(b => b.Id == cashBoxId, cancellationToken);
        if (box is null) return Result.Failure<CashCount>(new Error("cashcount.box", "الخزينة غير موجودة"));

        var book = RoundingPolicy.Money(box.Balance);
        var counted = RoundingPolicy.Money(countedBalance);
        var difference = RoundingPolicy.Money(counted - book);

        var cashAccountId = await _posting.ResolveAccountIdAsync(AccountKeys.Cash, cancellationToken);
        var varianceAccountId = await _posting.ResolveAccountIdAsync(AccountKeys.CashVariance, cancellationToken);
        if (cashAccountId is null || varianceAccountId is null)
            return Result.Failure<CashCount>(new Error("cashcount.mapping", "ربط حسابات جرد الخزينة غير مكتمل"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        var count = new CashCount
        {
            CashBoxId = cashBoxId,
            CountDate = date,
            BookBalance = book,
            CountedBalance = counted,
            Difference = difference,
            Status = "posted",
            Notes = notes,
            CreatedAt = _clock.UtcNow,
            CreatedByUserId = _currentUser.UserId
        };

        // الجرد بيتحفظ قبل الترحيل عشان القيد ياخد رقمه كمرجع — القيد المرحّل مايتعدلش بعد كده.
        _db.CashCounts.Add(count);
        await _db.SaveChangesAsync(cancellationToken);

        JournalEntry? entry = null;
        if (difference != 0m)
        {
            var amount = Math.Abs(difference);
            var lines = difference > 0m
                ? new[]
                {
                    new JournalLineRequest(cashAccountId.Value, amount, 0m, null, $"زيادة جرد {box.Name}"),
                    new JournalLineRequest(varianceAccountId.Value, 0m, amount, null, "فرق جرد خزينة")
                }
                : new[]
                {
                    new JournalLineRequest(varianceAccountId.Value, amount, 0m, null, "فرق جرد خزينة"),
                    new JournalLineRequest(cashAccountId.Value, 0m, amount, null, $"عجز جرد {box.Name}")
                };

            var posted = await _posting.PostAsync(new PostJournalRequest(date, lines, "cashcount",
                $"جرد خزينة {box.Name} - فرق {(difference).ToString("N2", CultureInfo.InvariantCulture)}",
                nameof(CashCount), count.Id, notes), cancellationToken);
            if (posted.IsFailure)
            {
                await transaction.RollbackAsync(cancellationToken);
                // الجرد رجع في القاعدة والكيان فاضل متتبَّع بالـId — بيتشال.
                EntityTracker.Detach(_db, count);
                return Result.Failure<CashCount>(posted.Error);
            }

            entry = posted.Value;
        }

        count.JournalEntryId = entry?.Id;
        box.Balance = counted;
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("cashcount.post", nameof(CashCount), count.Id.ToString(),
            newValueJson: $"book={book};counted={counted};diff={difference}", reason: notes,
            cancellationToken: cancellationToken);
        return Result.Success(count);
    }

    public async Task<List<CashCountRow>> ListAsync(DateOnly fromDate, DateOnly toDate, int? cashBoxId,
        CancellationToken cancellationToken = default)
    {
        var query = from count in _db.CashCounts.AsNoTracking()
            join box in _db.CashBoxes.AsNoTracking() on count.CashBoxId equals box.Id
            where count.CountDate >= fromDate && count.CountDate <= toDate
            select new
            {
                count.Id, count.CountDate, count.CashBoxId, box.Name, count.BookBalance, count.CountedBalance,
                count.Difference, count.Status, count.JournalEntryId
            };

        if (cashBoxId is { } id) query = query.Where(r => r.CashBoxId == id);

        var rows = await query.OrderByDescending(r => r.CountDate).ThenByDescending(r => r.Id)
            .Take(500).ToListAsync(cancellationToken);

        return rows.Select(r => new CashCountRow(r.Id, r.CountDate, r.CashBoxId, r.Name, r.BookBalance,
            r.CountedBalance, r.Difference, r.Status, r.JournalEntryId)).ToList();
    }
}
