using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// سطر ميزان مراجعة: <paramref name="Debit"/> و<paramref name="Credit"/> حركة الفترة،
/// و<paramref name="Balance"/> حركة الفترة (مدين − دائن)، و<paramref name="Opening"/> رصيد ما قبل الفترة.
/// <see cref="Closing"/> هو الرصيد الحقيقي اللي بيتطابق مع الميزانية العمومية.
/// (قبل ٢٧ ديسمبر الشاشة كانت بتعرض حركة الفترة كأنها رصيد، فكانت تطلع أرقام مختلفة عن الميزانية.)
/// </summary>
public sealed record TrialBalanceRow(int AccountId, string Code, string Name, string AccountType,
    decimal Debit, decimal Credit, decimal Balance, decimal Opening = 0m)
{
    public decimal Closing => RoundingPolicy.Money(Opening + Balance);
}

public sealed record LedgerRow(DateOnly Date, string EntryNumber, string? Description, decimal Debit,
    decimal Credit, decimal RunningBalance);

public sealed record StatementRow(string Code, string Name, decimal Amount);

/// <summary>Cash (treasury) section and accrual (earned) section side by side, plus the non-cash stock variance.</summary>
public sealed record FinancialSummary(DateOnly FromDate, DateOnly ToDate, decimal CashIn, decimal CashOut,
    decimal NetCash, decimal AccrualRevenue, decimal AccrualExpense, decimal AccrualProfit,
    decimal StockCountVariance);

public sealed record AccountingBoard(IReadOnlyList<TrialBalanceRow> TrialRows, IncomeStatementFigures Figures,
    int PostedCount, int UnpostedCount, int AccountCount);

/// <summary>Accounting queries and period control. All entries are created by JournalPostingService.</summary>
public sealed class AccountingService
{
    private readonly IAppDbContext _db;
    private readonly JournalPostingService _posting;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;
    private readonly SensitiveActionService? _sensitive;

    private readonly IBackupGuard? _backups;

    public AccountingService(IAppDbContext db, JournalPostingService posting, IAuditWriter audit,
        ICurrentUser currentUser, IClock clock, SensitiveActionService? sensitive = null,
        IBackupGuard? backups = null)
    {
        _db = db;
        _posting = posting;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
        _sensitive = sensitive;
        _backups = backups;
    }

    public async Task<List<TrialBalanceRow>> TrialBalanceAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        // بنقرا لحد تاريخ النهاية (مش من بداية الفترة) عشان نحسب رصيد الافتتاح كمان:
        // الرصيد اللي بيتعرض لازم يساوي اللي في الميزانية العمومية، مش حركة الشهر بس.
        // التجميع في القاعدة على رقم الحساب (int) — نفس أرقام الميزان، من غير تحميل السطور في الذاكرة.
        var openingRows = await (
            from line in _db.JournalLines
            join entry in _db.JournalEntries on line.JournalEntryId equals entry.Id
            where entry.IsPosted && entry.EntryDate < fromDate
            group line by line.AccountId into g
            select new { AccountId = g.Key, Opening = g.Sum(x => x.Debit - x.Credit) })
            .ToListAsync(cancellationToken);

        var periodRows = await (
            from line in _db.JournalLines
            join entry in _db.JournalEntries on line.JournalEntryId equals entry.Id
            where entry.IsPosted && entry.EntryDate >= fromDate && entry.EntryDate <= toDate
            group line by line.AccountId into g
            select new { AccountId = g.Key, Debit = g.Sum(x => x.Debit), Credit = g.Sum(x => x.Credit) })
            .ToListAsync(cancellationToken);

        var accounts = await _db.Accounts.Where(a => !a.IsHeader)
            .Select(a => new { a.Id, a.Code, a.Name, a.AccountType })
            .ToDictionaryAsync(a => a.Id, cancellationToken);

        var totals = new Dictionary<int, (decimal Opening, decimal Debit, decimal Credit)>();
        foreach (var row in openingRows)
        {
            if (!accounts.ContainsKey(row.AccountId)) continue;
            totals[row.AccountId] = (row.Opening, 0m, 0m);
        }

        foreach (var row in periodRows)
        {
            if (!accounts.ContainsKey(row.AccountId)) continue;
            var current = totals.TryGetValue(row.AccountId, out var existing) ? existing : (0m, 0m, 0m);
            totals[row.AccountId] = (current.Item1, row.Debit, row.Credit);
        }

        return totals
            .Select(pair => new TrialBalanceRow(
                pair.Key, accounts[pair.Key].Code, accounts[pair.Key].Name, accounts[pair.Key].AccountType,
                Debit: pair.Value.Debit,
                Credit: pair.Value.Credit,
                Balance: pair.Value.Debit - pair.Value.Credit,
                Opening: pair.Value.Opening))
            .OrderBy(r => r.Code)
            .ToList();
    }


    /// <summary>Trial balance plus the income statement and the period ratios for one month.</summary>
    public async Task<AccountingBoard> BoardAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var rows = await TrialBalanceAsync(fromDate, toDate, cancellationToken);
        var days = Math.Max(1, toDate.DayNumber - fromDate.DayNumber + 1);
        var figures = FinancialStatements.Summarize(rows.Select(r => (r.Code, r.Debit, r.Credit)), days);

        var posted = await _db.JournalEntries
            .CountAsync(e => e.IsPosted && e.EntryDate >= fromDate && e.EntryDate <= toDate, cancellationToken);
        var unposted = await _db.JournalEntries
            .CountAsync(e => !e.IsPosted && e.EntryDate >= fromDate && e.EntryDate <= toDate, cancellationToken);

        return new AccountingBoard(rows, figures, posted, unposted, rows.Count);
    }

    public async Task<List<LedgerRow>> LedgerAsync(int accountId, DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var opening = await (
            from line in _db.JournalLines
            join entry in _db.JournalEntries on line.JournalEntryId equals entry.Id
            where entry.IsPosted && line.AccountId == accountId && entry.EntryDate < fromDate
            select line.Debit - line.Credit).SumAsync(cancellationToken);

        var movements = await (
            from line in _db.JournalLines
            join entry in _db.JournalEntries on line.JournalEntryId equals entry.Id
            where entry.IsPosted && line.AccountId == accountId && entry.EntryDate >= fromDate && entry.EntryDate <= toDate
            orderby entry.EntryDate, entry.EntryNumber
            select new { entry.EntryDate, entry.EntryNumber, LineDescription = line.Description, EntryDescription = entry.Description, line.Debit, line.Credit })
            .ToListAsync(cancellationToken);

        var running = opening;
        var result = new List<LedgerRow>(movements.Count);
        foreach (var movement in movements)
        {
            running += movement.Debit - movement.Credit;
            result.Add(new LedgerRow(movement.EntryDate, movement.EntryNumber,
                movement.LineDescription ?? movement.EntryDescription, movement.Debit, movement.Credit, running));
        }

        return result;
    }

    public async Task<List<StatementRow>> IncomeStatementAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var rows = await TrialBalanceAsync(fromDate, toDate, cancellationToken);

        return rows
            .Where(r => r.AccountType is "revenue" or "expense")
            .Select(r => new StatementRow(r.Code, r.Name,
                r.AccountType == "revenue" ? -r.Balance : r.Balance))
            .OrderBy(r => r.Code)
            .ToList();
    }

    public async Task<List<StatementRow>> BalanceSheetAsync(DateOnly asOf, CancellationToken cancellationToken = default)
    {
        var rows = await TrialBalanceAsync(new DateOnly(1900, 1, 1), asOf, cancellationToken);

        return rows
            .Where(r => r.AccountType is "asset" or "liability" or "equity")
            .Select(r => new StatementRow(r.Code, r.Name,
                r.AccountType == "asset" ? r.Balance : -r.Balance))
            .OrderBy(r => r.Code)
            .ToList();
    }

    /// <summary>VAT return is built from the ledger, never from invoices alone.</summary>
    public async Task<(decimal OutputVat, decimal InputVat, decimal Net)> VatReturnAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var outputId = await _posting.ResolveAccountIdAsync(AccountKeys.OutputVat, cancellationToken);
        var inputId = await _posting.ResolveAccountIdAsync(AccountKeys.InputVat, cancellationToken);
        if (outputId is null || inputId is null) return (0m, 0m, 0m);

        var output = await NetCreditAsync(outputId.Value, fromDate, toDate, cancellationToken);
        var input = await NetDebitAsync(inputId.Value, fromDate, toDate, cancellationToken);
        return (output, input, output - input);
    }

    private async Task<decimal> NetCreditAsync(int accountId, DateOnly fromDate, DateOnly toDate, CancellationToken ct)
    {
        var row = await (
            from line in _db.JournalLines
            join entry in _db.JournalEntries on line.JournalEntryId equals entry.Id
            where entry.IsPosted && line.AccountId == accountId && entry.EntryDate >= fromDate && entry.EntryDate <= toDate
            select line.Credit - line.Debit).SumAsync(ct);
        return RoundingPolicy.Money(row);
    }

    private async Task<decimal> NetDebitAsync(int accountId, DateOnly fromDate, DateOnly toDate, CancellationToken ct)
    {
        var row = await (
            from line in _db.JournalLines
            join entry in _db.JournalEntries on line.JournalEntryId equals entry.Id
            where entry.IsPosted && line.AccountId == accountId && entry.EntryDate >= fromDate && entry.EntryDate <= toDate
            select line.Debit - line.Credit).SumAsync(ct);
        return RoundingPolicy.Money(row);
    }

    /// <summary>Financial summary: treasury cash movement next to the accrual P&amp;L, never mixed.</summary>
    public async Task<FinancialSummary> FinancialSummaryAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var utcRange1 = LocalDayRange.StartUtc(fromDate);
        var utcRange2 = LocalDayRange.EndUtcInclusive(toDate);
        var cashIn = await _db.Vouchers.Where(v => v.VoucherType == "receipt"
                                                   && v.VoucherDate >= fromDate && v.VoucherDate <= toDate)
            .SumAsync(v => v.Amount, cancellationToken);
        var cashOut = await _db.Vouchers.Where(v => v.VoucherType == "payment"
                                                    && v.VoucherDate >= fromDate && v.VoucherDate <= toDate)
            .SumAsync(v => v.Amount, cancellationToken);

        var statements = await IncomeStatementAsync(fromDate, toDate, cancellationToken);
        var revenue = RoundingPolicy.Money(statements.Where(s => s.Code.StartsWith("4")).Sum(s => s.Amount));
        var expense = RoundingPolicy.Money(statements.Where(s => s.Code.StartsWith("5")).Sum(s => s.Amount));

        var variance = await _db.StockMovements
            .Where(m => m.MovementType == "adjustment"
                        && m.CreatedAt >= utcRange1
                        && m.CreatedAt <= utcRange2)
            .SumAsync(m => m.TotalCost, cancellationToken);

        return new FinancialSummary(fromDate, toDate, RoundingPolicy.Money(cashIn), RoundingPolicy.Money(cashOut),
            RoundingPolicy.Money(cashIn - cashOut), revenue, expense, RoundingPolicy.Money(revenue - expense),
            RoundingPolicy.Money(variance));
    }

    /// <summary>أقصى عمر مقبول لنسخة الاحتياطي قبل إقفال الفترة.</summary>
    public const int BackupGuardHours = 24;

    /// <summary>إقفال الفترة: صلاحية تعديل على الإعدادات + تأكيد كلمة السر (بند ١٢).</summary>
    public async Task<Result> ClosePeriodAsync(int periodId, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Accounting, PermissionAction.Edit))
            return Result.Failure(new Error("period.permission", "إقفال الفترة محتاج صلاحية تعديل على الحسابات"));

        if (_sensitive is not null)
        {
            var gate = _sensitive.Require(SensitiveActionService.PeriodClose);
            if (gate.IsFailure) return gate;
        }

        var period = await _db.FiscalPeriods.FirstOrDefaultAsync(p => p.Id == periodId, cancellationToken);
        if (period is null) return Result.Failure(new Error("period.missing", "الفترة غير موجودة"));
        if (period.Status == FiscalStatus.Closed || period.Status == FiscalStatus.Locked)
            return Result.Failure(new Error("period.alreadyClosed", "الفترة مغلقة بالفعل"));

        // بند ٥٦: إقفال الشهر ممنوع من غير نسخة احتياطية حديثة ناجحة.
        if (_backups is not null && !await _backups.HasFreshBackupAsync(BackupGuardHours, cancellationToken))
        {
            var last = await _backups.LastSuccessAtAsync(cancellationToken);
            return Result.Failure(new Error("period.noBackup",
                last is null
                    ? "مفيش نسخة احتياطية ناجحة لسه — اعمل نسخة من شاشة الأدوات قبل إقفال الشهر"
                    : $"آخر نسخة احتياطية كانت من أكتر من {BackupGuardHours} ساعة ({last:dd/MM/yyyy HH:mm}) — اعمل نسخة قبل الإقفال"));
        }

        period.Status = FiscalStatus.Closed;
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("period.close", nameof(FiscalPeriod), period.Id.ToString(),
            reason: $"إغلاق الفترة {period.PeriodNo}", cancellationToken: cancellationToken);
        return Result.Success();
    }

    /// <summary>Reopening is a manager action and always needs a written reason.</summary>
    public async Task<Result> ReopenPeriodAsync(int periodId, string reason, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return Result.Failure(new Error("period.reason", "سبب إعادة الفتح مطلوب"));

        if (!_currentUser.HasPermission(Modules.Settings, PermissionAction.Edit))
            return Result.Failure(new Error("period.permission", "إعادة فتح الفترة للمدير فقط"));

        if (_sensitive is not null)
        {
            var gate = _sensitive.Require(SensitiveActionService.PeriodClose);
            if (gate.IsFailure) return gate;
        }

        var period = await _db.FiscalPeriods.FirstOrDefaultAsync(p => p.Id == periodId, cancellationToken);
        if (period is null) return Result.Failure(new Error("period.missing", "الفترة غير موجودة"));
        if (period.Status == FiscalStatus.Locked)
            return Result.Failure(new Error("period.locked", "الفترة مقفلة ولا يمكن إعادة فتحها"));
        if (period.Status == FiscalStatus.Open)
            return Result.Failure(new Error("period.open", "الفترة مفتوحة بالفعل"));

        // سنة مقفولة اتقفلت بقيد إقفال حوّل الإيراد والمصروف للأرباح المحتجزة.
        // فتح فترة جواها كان بيسمح بترحيل حركة في سنة مقفولة من غير ما قيد الإقفال يتعدّل،
        // والأرقام بتضيع في الهدوء — لازم إقفال السنة نفسه يتعالج الأول.
        var fiscalYear = await _db.FiscalYears.AsNoTracking()
            .FirstOrDefaultAsync(y => y.Id == period.FiscalYearId, cancellationToken);
        if (fiscalYear is not null && fiscalYear.Status == FiscalStatus.Closed)
            return Result.Failure(new Error("period.yearClosed",
                $"السنة المالية {fiscalYear.YearCode} مقفلة — مينفعش تفتح فترة جواها. الإقفال لازم يتراجع الأول"));

        var previous = period.Status;
        period.Status = FiscalStatus.Open;
        period.ReopenReason = reason;
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("period.reopen", nameof(FiscalPeriod), period.Id.ToString(),
            oldValueJson: previous, newValueJson: FiscalStatus.Open, reason: reason,
            cancellationToken: cancellationToken);
        return Result.Success();
    }

    public async Task<Result<JournalEntry>> PostOpeningBalancesAsync(DateOnly date,
        IReadOnlyList<JournalLineRequest> lines, CancellationToken cancellationToken = default)
    {
        // ترحيل أرصدة افتتاحية بيكتب قيد في دفتر اليومية: صلاحية تعديل حسابات، مش بس عرض.
        if (!_currentUser.HasPermission(Modules.Accounting, PermissionAction.Edit))
            return Result.Failure<JournalEntry>(new Error("opening.permission",
                "ترحيل الأرصدة الافتتاحية محتاج صلاحية تعديل على الحسابات"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);
        var result = await _posting.PostAsync(new PostJournalRequest(date, lines, "opening", "أرصدة افتتاحية"),
            cancellationToken);
        if (result.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return result;
        }

        await transaction.CommitAsync(cancellationToken);
        await _audit.WriteAsync("opening.post", nameof(JournalEntry), result.Value.Id.ToString(),
            reason: "ترحيل أرصدة افتتاحية", cancellationToken: cancellationToken);
        return result;
    }
}
