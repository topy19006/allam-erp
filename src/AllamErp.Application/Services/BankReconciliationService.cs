using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record ReconciliationRow(int Id, string AccountCode, string AccountName, DateOnly StatementDate,
    decimal StatementClosing, decimal LedgerBalance, decimal Difference, string Status, int Lines, int Cleared);

public sealed record StatementLineRow(int Id, DateOnly Date, string? Reference, string? Description, decimal Amount,
    bool IsCleared, int? MatchedJournalEntryId, string? MatchedEntry);

public sealed record StatementLineInput(DateOnly Date, string? Reference, string? Description, decimal Amount);

/// <summary>
/// التسوية البنكية: إدخال حركات البنك، والبرنامج بيقترح المطابقة بالقيمة والتاريخ،
/// والفرق بيترحل قيد تسوية على مصاريف بنكية.
/// </summary>
public sealed class BankReconciliationService
{
    private readonly IAppDbContext _db;
    private readonly JournalPostingService _posting;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public BankReconciliationService(IAppDbContext db, JournalPostingService posting, IAuditWriter audit,
        ICurrentUser currentUser, IClock clock)
    {
        _db = db;
        _posting = posting;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<List<ReconciliationRow>> ListAsync(CancellationToken cancellationToken = default)
    {
        var items = await _db.BankReconciliations.AsNoTracking()
            .OrderByDescending(r => r.StatementDate).ThenByDescending(r => r.Id).ToListAsync(cancellationToken);
        var accounts = await _db.Accounts.AsNoTracking().Select(a => new { a.Code, a.Name }).ToListAsync(cancellationToken);

        var rows = new List<ReconciliationRow>(items.Count);
        foreach (var item in items)
        {
            var lines = await _db.BankStatementLines.AsNoTracking()
                .Where(l => l.ReconciliationId == item.Id).ToListAsync(cancellationToken);

            rows.Add(new ReconciliationRow(item.Id, item.BankAccountCode,
                accounts.FirstOrDefault(a => a.Code == item.BankAccountCode)?.Name ?? item.BankAccountCode,
                item.StatementDate, RoundingPolicy.Money(item.StatementClosing),
                RoundingPolicy.Money(item.LedgerBalance), RoundingPolicy.Money(item.Difference), item.Status,
                lines.Count, lines.Count(l => l.IsCleared)));
        }

        return rows;
    }

    public async Task<Result<BankReconciliation>> CreateAsync(string accountCode, DateOnly statementDate,
        decimal statementClosing, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Accounting, PermissionAction.Edit))
            return Result.Failure<BankReconciliation>(new Error("recon.permission", "تسوية البنك محتاجة صلاحية تعديل على الحسابات"));

        var account = await _db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Code == accountCode, cancellationToken);
        if (account is null)
            return Result.Failure<BankReconciliation>(new Error("recon.account", "حساب البنك غير موجود"));

        var ledger = await LedgerBalanceAsync(account.Id, statementDate, cancellationToken);
        var reconciliation = new BankReconciliation
        {
            BankAccountCode = accountCode,
            StatementDate = statementDate,
            StatementClosing = statementClosing,
            LedgerBalance = ledger,
            Difference = RoundingPolicy.Money(statementClosing - ledger),
            Status = "draft",
            CreatedAt = _clock.UtcNow,
            CreatedByUserId = _currentUser.UserId
        };

        _db.BankReconciliations.Add(reconciliation);
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("recon.create", nameof(BankReconciliation), reconciliation.Id.ToString(),
            newValueJson: $"{accountCode};{statementDate:yyyy-MM-dd};{statementClosing}",
            cancellationToken: cancellationToken);
        return Result.Success(reconciliation);
    }

    private async Task<decimal> LedgerBalanceAsync(int accountId, DateOnly asOf, CancellationToken cancellationToken)
    {
        var net = await (
            from line in _db.JournalLines
            join entry in _db.JournalEntries on line.JournalEntryId equals entry.Id
            where entry.IsPosted && line.AccountId == accountId && entry.EntryDate <= asOf
            select line.Debit - line.Credit).SumAsync(cancellationToken);
        return RoundingPolicy.Money(net);
    }

    public async Task<List<StatementLineRow>> LinesAsync(int reconciliationId, CancellationToken cancellationToken = default)
    {
        var lines = await _db.BankStatementLines.AsNoTracking()
            .Where(l => l.ReconciliationId == reconciliationId)
            .OrderBy(l => l.TxDate).ThenBy(l => l.Id).ToListAsync(cancellationToken);

        var entryIds = lines.Where(l => l.MatchedJournalEntryId != null)
            .Select(l => l.MatchedJournalEntryId!.Value).Distinct().ToList();
        var entries = await _db.JournalEntries.AsNoTracking().Where(e => entryIds.Contains(e.Id))
            .Select(e => new { e.Id, e.EntryNumber }).ToListAsync(cancellationToken);

        return lines.Select(line => new StatementLineRow(line.Id, line.TxDate, line.Reference, line.Description,
            RoundingPolicy.Money(line.Amount), line.IsCleared, line.MatchedJournalEntryId,
            entries.FirstOrDefault(e => e.Id == line.MatchedJournalEntryId)?.EntryNumber)).ToList();
    }

    public async Task<Result<int>> ImportLinesAsync(int reconciliationId, IReadOnlyList<StatementLineInput> lines,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Accounting, PermissionAction.Edit))
            return Result.Failure<int>(new Error("recon.permission", "استيراد حركة البنك محتاج صلاحية تعديل على الحسابات"));

        var reconciliation = await _db.BankReconciliations
            .FirstOrDefaultAsync(r => r.Id == reconciliationId, cancellationToken);
        if (reconciliation is null)
            return Result.Failure<int>(new Error("recon.missing", "التسوية غير موجودة"));
        if (lines.Count == 0)
            return Result.Failure<int>(new Error("recon.empty", "مفيش حركات بنك لإضافتها"));

        foreach (var line in lines)
        {
            _db.BankStatementLines.Add(new BankStatementLine
            {
                ReconciliationId = reconciliationId,
                TxDate = line.Date,
                Reference = line.Reference,
                Description = line.Description,
                Amount = line.Amount
            });
        }

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("recon.import", nameof(BankStatementLine), reconciliationId.ToString(),
            newValueJson: lines.Count.ToString(), cancellationToken: cancellationToken);
        return Result.Success(lines.Count);
    }

    /// <summary>المطابقة المقترحة: نفس المبلغ (بالقيمة المطلقة) وفي حدود ٥ أيام من تاريخ الحركة.</summary>
    public async Task<Result<int>> AutoMatchAsync(int reconciliationId, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Accounting, PermissionAction.Edit))
            return Result.Failure<int>(new Error("recon.permission", "المطابقة التلقائية محتاجة صلاحية تعديل على الحسابات"));

        var reconciliation = await _db.BankReconciliations
            .FirstOrDefaultAsync(r => r.Id == reconciliationId, cancellationToken);
        if (reconciliation is null) return Result.Failure<int>(new Error("recon.missing", "التسوية غير موجودة"));

        var account = await _db.Accounts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Code == reconciliation.BankAccountCode, cancellationToken);
        if (account is null) return Result.Failure<int>(new Error("recon.account", "حساب البنك غير موجود"));

        var lines = await _db.BankStatementLines
            .Where(l => l.ReconciliationId == reconciliationId && !l.IsCleared)
            .OrderBy(l => l.TxDate).ToListAsync(cancellationToken);

        var usedEntries = await _db.BankStatementLines.AsNoTracking()
            .Where(l => l.ReconciliationId == reconciliationId && l.MatchedJournalEntryId != null)
            .Select(l => l.MatchedJournalEntryId!.Value).ToListAsync(cancellationToken);

        var ledger = await (
            from line in _db.JournalLines
            join entry in _db.JournalEntries on line.JournalEntryId equals entry.Id
            where entry.IsPosted && line.AccountId == account.Id
                  && entry.EntryDate >= reconciliation.StatementDate.AddDays(-30)
                  && entry.EntryDate <= reconciliation.StatementDate.AddDays(5)
            select new { entry.Id, entry.EntryNumber, entry.EntryDate, line.Debit, line.Credit }).ToListAsync(cancellationToken);

        var matched = 0;
        foreach (var line in lines)
        {
            var candidate = ledger
                .Where(e => !usedEntries.Contains(e.Id))
                .Select(e => new { Entry = e, Net = e.Debit - e.Credit })
                .Where(x => Math.Abs(Math.Abs(x.Net) - Math.Abs(line.Amount)) < 0.01m)
                .Where(x => Math.Abs(x.Entry.EntryDate.DayNumber - line.TxDate.DayNumber) <= 5)
                .OrderBy(x => Math.Abs(x.Entry.EntryDate.DayNumber - line.TxDate.DayNumber))
                .FirstOrDefault();

            if (candidate is null) continue;

            line.MatchedJournalEntryId = candidate.Entry.Id;
            line.IsCleared = true;
            line.MatchType = "auto";
            usedEntries.Add(candidate.Entry.Id);
            matched++;
        }

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("recon.match", nameof(BankReconciliation), reconciliationId.ToString(),
            newValueJson: matched.ToString(), cancellationToken: cancellationToken);
        return Result.Success(matched);
    }

    public async Task<Result> ToggleMatchAsync(int statementLineId, int? journalEntryId,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Accounting, PermissionAction.Edit))
            return Result.Failure(new Error("recon.permission", "تعديل المطابقة محتاج صلاحية تعديل على الحسابات"));

        var line = await _db.BankStatementLines.FirstOrDefaultAsync(l => l.Id == statementLineId, cancellationToken);
        if (line is null) return Result.Failure(new Error("recon.line", "حركة البنك غير موجودة"));

        line.MatchedJournalEntryId = journalEntryId;
        line.IsCleared = journalEntryId is not null;
        line.MatchType = journalEntryId is null ? null : "manual";
        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    /// <summary>ترحيل الفرق: مصاريف بنكية إن البنك أقل من الدفاتر، أو العكس لو البنك أعلى.</summary>
    public async Task<Result<JournalEntry>> PostDifferenceAsync(int reconciliationId, DateOnly date,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Accounting, PermissionAction.Edit))
            return Result.Failure<JournalEntry>(new Error("recon.permission", "ترحيل فرق التسوية محتاج صلاحية تعديل على الحسابات"));

        var reconciliation = await _db.BankReconciliations
            .FirstOrDefaultAsync(r => r.Id == reconciliationId, cancellationToken);
        if (reconciliation is null) return Result.Failure<JournalEntry>(new Error("recon.missing", "التسوية غير موجودة"));

        var difference = RoundingPolicy.Money(reconciliation.StatementClosing - reconciliation.LedgerBalance);
        if (difference == 0m)
            return Result.Failure<JournalEntry>(new Error("recon.noDifference", "مفيش فرق يستاهل الترحيل"));

        var bankAccount = await _db.Accounts.FirstOrDefaultAsync(a => a.Code == reconciliation.BankAccountCode, cancellationToken);
        // الفرق السالب مصاريف/عمولات بنكية، والموجب فروق تسوية لصالحنا على حساب مستقل.
        var feesAccountId = difference < 0m
            ? await _posting.ResolveAccountIdAsync(AccountKeys.BankFees, cancellationToken)
            : await _posting.ResolveAccountIdAsync(AccountKeys.BankAdjustments, cancellationToken);
        if (bankAccount is null || feesAccountId is null)
            return Result.Failure<JournalEntry>(new Error("recon.mapping", "ربط حسابات التسوية البنكية غير مكتمل"));

        var amount = Math.Abs(difference);
        var lines = difference < 0m
            ? new[]
            {
                new JournalLineRequest(feesAccountId.Value, amount, 0m, null, "مصاريف/فروق بنكية"),
                new JournalLineRequest(bankAccount.Id, 0m, amount, null, "تسوية بنكية")
            }
            : new[]
            {
                new JournalLineRequest(bankAccount.Id, amount, 0m, null, "تسوية بنكية"),
                new JournalLineRequest(feesAccountId.Value, 0m, amount, null, "فروق بنكية لصالحنا")
            };

        var posted = await _posting.PostAsync(new PostJournalRequest(date, lines, "reconciliation",
            $"تسوية بنكية {reconciliation.BankAccountCode} - {reconciliation.StatementDate:yyyy-MM-dd}",
            nameof(BankReconciliation), reconciliation.Id), cancellationToken);

        if (posted.IsFailure) return posted;

        reconciliation.LedgerBalance = reconciliation.StatementClosing;
        reconciliation.Difference = 0m;
        reconciliation.Status = "adjusted";
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("recon.adjust", nameof(BankReconciliation), reconciliation.Id.ToString(),
            newValueJson: difference.ToString(System.Globalization.CultureInfo.InvariantCulture),
            cancellationToken: cancellationToken);
        return posted;
    }

    /// <summary>
    /// إقفال المطابقة: بيرحّل فرق التسوية آليًا بقيد مربوط بكشف البنك (عمولة أو فرق تقريب)،
    /// وبعدها بيقفل. مفيش إقفال بفرق مفتوح في الهوا.
    /// </summary>
    public async Task<Result> CloseAsync(int reconciliationId, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Accounting, PermissionAction.Edit))
            return Result.Failure(new Error("recon.permission", "إقفال التسوية محتاج صلاحية تعديل على الحسابات"));

        var reconciliation = await _db.BankReconciliations
            .FirstOrDefaultAsync(r => r.Id == reconciliationId, cancellationToken);
        if (reconciliation is null) return Result.Failure(new Error("recon.missing", "التسوية غير موجودة"));

        var open = await _db.BankStatementLines
            .CountAsync(l => l.ReconciliationId == reconciliationId && !l.IsCleared, cancellationToken);
        if (open > 0)
            return Result.Failure(new Error("recon.open", $"فيه {open} حركة لسه غير مطابقة"));

        var remaining = RoundingPolicy.Money(reconciliation.StatementClosing - reconciliation.LedgerBalance);
        if (remaining != 0m)
        {
            var posted = await PostDifferenceAsync(reconciliationId, reconciliation.StatementDate, cancellationToken);
            if (posted.IsFailure) return Result.Failure(posted.Error);
        }

        reconciliation.Status = "closed";
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("recon.close", nameof(BankReconciliation), reconciliation.Id.ToString(),
            cancellationToken: cancellationToken);
        return Result.Success();
    }
}
