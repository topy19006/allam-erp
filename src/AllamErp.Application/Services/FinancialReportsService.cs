using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>حساب للاختيار في دفتر الأستاذ.</summary>
public sealed record LedgerAccountOption(int Id, string Code, string Name)
{
    public string Label => $"{Code} — {Name}";

    public override string ToString() => Label;
}

/// <summary>
/// تقارير الحسابات الرسمية: دفتر الأستاذ، ميزان المراجعة، قائمة الدخل، الميزانية العمومية،
/// أعمار الديون (عملاء وموردين)، وتقرير ضريبة القيمة المضافة الشهري.
/// قراءة فقط: مفيش أي ترحيل أو تعديل من هنا — كل الأرقام من القيود المرحّلة، وبنفس قواعد
/// <see cref="LedgerStatements"/> عشان كل تقرير يطلع نفس رقم التاني.
/// </summary>
public sealed class FinancialReportsService
{
    private readonly IAppDbContext _db;
    private readonly SalesService _sales;
    private readonly TaxReconciliationService _tax;

    public FinancialReportsService(IAppDbContext db, SalesService sales, TaxReconciliationService tax)
    {
        _db = db;
        _sales = sales;
        _tax = tax;
    }

    /// <summary>
    /// ميزان المراجعة للفترة: رصيد قبل الفترة، حركة الفترة مدين ودائن، والرصيد الختامي.
    /// القيود غير المرحّلة مش داخلة، والحسابات الإجمالية (عناوين الشجرة) مش بتظهر كسطور.
    /// </summary>
    public async Task<TrialBalance> TrialBalanceAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        // تجميع في القاعدة على رقم الحساب، وبعده خريطة الحسابات — بدل تحميل كل سطور الفترة.
        var aggregated = await LedgerAggregates.ByAccountAsync(_db, fromDate, toDate, cancellationToken);

        var accounts = await _db.Accounts.AsNoTracking().Where(a => !a.IsHeader)
            .Select(a => new { a.Id, a.Code, a.Name, a.AccountType })
            .ToDictionaryAsync(a => a.Id, cancellationToken);

        var rows = aggregated
            .Where(pair => accounts.ContainsKey(pair.Key))
            .Select(pair => new TrialAccountBalance(accounts[pair.Key].Code, accounts[pair.Key].Name,
                accounts[pair.Key].AccountType, pair.Value.Opening, pair.Value.Debit, pair.Value.Credit))
            .ToList();

        return LedgerStatements.BuildTrialBalance(rows);
    }


    /// <summary>دفتر أستاذ حساب واحد: الرصيد اللي داخل بيه + الحركة سطر بسطر + الرصيد الختامي.</summary>
    public async Task<LedgerStatement> LedgerAsync(int accountId, DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var account = await _db.Accounts.AsNoTracking()
            .Where(a => a.Id == accountId)
            .Select(a => new { a.Code, a.Name, a.NormalSide })
            .FirstOrDefaultAsync(cancellationToken);

        if (account is null)
            return LedgerStatements.BuildLedger(string.Empty, "—", "debit", fromDate, toDate, 0m,
                Array.Empty<LedgerMovement>());

        var raw = await (
            from line in _db.JournalLines.AsNoTracking()
            join entry in _db.JournalEntries.AsNoTracking() on line.JournalEntryId equals entry.Id
            where entry.IsPosted && line.AccountId == accountId && entry.EntryDate <= toDate
            // الترتيب بـId مش برقم القيد: رقم القيد نص، وترتيبه أبجدي — بعد ٩٩٩٩ قيد
            // في السنة بيبقى «JE-2027-10000» قبل «JE-2027-9999»، والسطور في نفس اليوم تطلع مقلوبة.
            orderby entry.EntryDate, entry.Id, line.Id
            select new
            {
                entry.EntryDate,
                entry.EntryNumber,
                LineDescription = line.Description,
                EntryDescription = entry.Description,
                line.Debit,
                line.Credit
            }).ToListAsync(cancellationToken);

        var opening = RoundingPolicy.Money(raw.Where(r => r.EntryDate < fromDate).Sum(r => r.Debit - r.Credit));
        var movements = raw
            .Where(r => r.EntryDate >= fromDate)
            .Select(r => new LedgerMovement(r.EntryDate, r.EntryNumber,
                r.LineDescription ?? r.EntryDescription, r.Debit, r.Credit))
            .ToList();

        return LedgerStatements.BuildLedger(account.Code, account.Name, account.NormalSide, fromDate, toDate,
            opening, movements);
    }

    /// <summary>قائمة الدخل (أرباح وخسائر) لحركة الفترة، من نفس سطور ميزان المراجعة.</summary>
    public async Task<IncomeStatementResult> IncomeStatementAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var balance = await TrialBalanceAsync(fromDate, toDate, cancellationToken);
        return LedgerStatements.BuildIncomeStatement(balance.Lines);
    }

    /// <summary>الميزانية العمومية في تاريخ، ونتيجة النشاط غير المقفلة جوّه حقوق الملكية.</summary>
    public async Task<BalanceSheetStatement> BalanceSheetAsync(DateOnly asOf,
        CancellationToken cancellationToken = default)
    {
        var balance = await TrialBalanceAsync(new DateOnly(1900, 1, 1), asOf, cancellationToken);
        return LedgerStatements.BuildBalanceSheet(asOf, balance.Lines);
    }

    /// <summary>أعمار الديون: «customer» للعملاء و«supplier» للموردين — نفس قاعدة كشف الطرف.</summary>
    public Task<AgingResult> AgingAsync(string kind, DateOnly asOf, CancellationToken cancellationToken = default) =>
        _sales.AgingAsync(kind, asOf, cancellationToken);

    /// <summary>تقرير ضريبة القيمة المضافة شهر بشهر: المستندات مقابل الدفاتر والفرق.</summary>
    public Task<AnnualTaxReview> MonthlyVatAsync(int year, CancellationToken cancellationToken = default) =>
        _tax.AnnualReviewAsync(year, cancellationToken);

    /// <summary>الحسابات اللي ينفع يتفتح لها دفتر أستاذ.</summary>
    public async Task<IReadOnlyList<LedgerAccountOption>> LedgerAccountsAsync(
        CancellationToken cancellationToken = default) =>
        await _db.Accounts.AsNoTracking()
            .Where(a => !a.IsHeader && a.IsActive)
            .OrderBy(a => a.Code)
            .Select(a => new LedgerAccountOption(a.Id, a.Code, a.Name))
            .ToListAsync(cancellationToken);
}
