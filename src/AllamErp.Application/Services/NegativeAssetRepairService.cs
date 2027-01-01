using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>أصل طالع برصيد سالب في الميزانية: الرصيد، وقيمة المخزون اللي ممكن تتسجل كقيد افتتاحي.</summary>
public sealed record NegativeAssetFinding(int AccountId, string Code, string Name, decimal Balance, decimal SuggestedValue)
{
    public string Message => SuggestedValue > 0m
        ? $"حساب «{Name}» ({Code}) رصيده سالب {(Math.Abs(Balance)).ToString("N2", CultureInfo.InvariantCulture)} — غالبًا مخزون اتزرع قبل ما يتسجل له قيد افتتاحي. " +
          $"تقدر تسجل قيد مخزون افتتاحي بقيمة {(SuggestedValue).ToString("N2", CultureInfo.InvariantCulture)} بضغطة واحدة."
        : $"حساب «{Name}» ({Code}) رصيده سالب {(Math.Abs(Balance)).ToString("N2", CultureInfo.InvariantCulture)} — راجع قيوده.";
}

public sealed record NegativeAssetReport(IReadOnlyList<NegativeAssetFinding> Findings, decimal StockValue)
{
    public bool HasFindings => Findings.Count > 0;
    public string Summary => Findings.Count == 0
        ? "مفيش أصول بأرصدة سالبة."
        : string.Join(" | ", Findings.Select(f => f.Message));
}

/// <summary>
/// كشف الأصول اللي رصيدها سالب في الميزانية، وتصليح الحالة الشائعة (مخزون اتزرع من غير قيد افتتاحي)
/// **بضغطة من المستخدم** — مفيش أي تصليح تلقائي: القيود مش حاجة تتحرك لوحدها.
/// القيد بيتسجل مرة واحدة، وبيتسجل في سجل التدقيق.
/// </summary>
public sealed class NegativeAssetRepairService
{
    private const string OpeningStockReference = "opening-stock-repair";

    private readonly IAppDbContext _db;
    private readonly JournalPostingService _posting;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _user;
    private readonly IClock _clock;

    public NegativeAssetRepairService(IAppDbContext db, JournalPostingService posting, IAuditWriter audit,
        ICurrentUser user, IClock clock)
    {
        _db = db;
        _posting = posting;
        _audit = audit;
        _user = user;
        _clock = clock;
    }

    /// <summary>
    /// قيمة المخزون اللي بيترحّل بيها قيد المخزون الافتتاحي — بنفس رقم الشاشات بالحرف:
    /// كل الأرصدة (موجب وسالب) × (تكلفة المخزن لو متسجّلة، وإلا متوسط تكلفة الصنف).
    /// قبل كده كان بيستثني الأرصدة السالبة وياخد متوسط الصنف بس، فالدفاتر كانت بتختلف عن الشاشة.
    /// </summary>
    public async Task<decimal> StockValueAsync(CancellationToken cancellationToken = default)
    {
        var rows = await (
            from balance in _db.StockBalances
            join item in _db.Items on balance.ItemId equals item.Id
            select new { balance.Qty, ItemAvgCost = item.AvgCost, WarehouseAvgCost = balance.AvgCost })
            .ToListAsync(cancellationToken);

        return RoundingPolicy.Money(rows.Sum(r => r.Qty * (r.WarehouseAvgCost > 0m ? r.WarehouseAvgCost.Value : r.ItemAvgCost)));
    }

    /// <summary>الأصول السالبة في تاريخ، ومعاها القيمة المقترحة لقيد الافتتاح.</summary>
    public async Task<NegativeAssetReport> InspectAsync(DateOnly asOf, CancellationToken cancellationToken = default)
    {
        var balances = await (
            from line in _db.JournalLines.AsNoTracking()
            join entry in _db.JournalEntries.AsNoTracking() on line.JournalEntryId equals entry.Id
            join account in _db.Accounts.AsNoTracking() on line.AccountId equals account.Id
            where entry.IsPosted && entry.EntryDate <= asOf && !account.IsHeader && account.AccountType == "asset"
            group new { line.Debit, line.Credit } by new { account.Id, account.Code, account.Name }
            into g
            select new
            {
                g.Key.Id,
                g.Key.Code,
                g.Key.Name,
                Balance = g.Sum(x => x.Debit - x.Credit)
            }).ToListAsync(cancellationToken);

        var negatives = balances.Where(b => b.Balance < 0m).ToList();
        var stockValue = await StockValueAsync(cancellationToken);

        // القيمة المقترحة: قيمة المخزون الحالية، أو على الأقل اللي يغطي الرصيد السالب —
        // عشان القيد يطلّع الحساب من السالب فعلًا مش يقلّله بس.
        var findings = negatives
            .Select(n => new NegativeAssetFinding(n.Id, n.Code, n.Name, RoundingPolicy.Money(n.Balance),
                n.Code.StartsWith("13", StringComparison.Ordinal)
                    ? Math.Max(stockValue, Math.Abs(n.Balance))
                    : 0m))
            .OrderBy(f => f.Code)
            .ToList();

        return new NegativeAssetReport(findings, stockValue);
    }

    /// <summary>
    /// تسجيل قيد مخزون افتتاحي (مخزون مدين / أرصدة افتتاحية دائن) بقيمة المخزون الحالية.
    /// مرة واحدة بس: لو القيد اتعمل قبل كده بيرفض برسالة، وبيتسجل في سجل التدقيق.
    /// </summary>
    public async Task<Result<JournalEntry>> PostOpeningStockAsync(DateOnly date,
        CancellationToken cancellationToken = default)
    {
        if (!_user.HasPermission(Modules.Accounting, PermissionAction.Edit))
            return Result.Failure<JournalEntry>(new Error("repair.permission", "تسجيل قيد افتتاحي للمخزون للمدير أو المحاسب"));

        var already = await _db.JournalEntries.AsNoTracking()
            .AnyAsync(e => e.IsPosted && e.ReferenceType == OpeningStockReference, cancellationToken);
        if (already)
            return Result.Failure<JournalEntry>(new Error("repair.done",
                "قيد المخزون الافتتاحي اتسجل قبل كده — مش هيتكرر"));

        var report = await InspectAsync(date, cancellationToken);
        var stockValue = await StockValueAsync(cancellationToken);
        var value = Math.Max(stockValue, report.Findings.Where(f => f.SuggestedValue > 0m)
            .Select(f => f.SuggestedValue).DefaultIfEmpty(0m).Max());
        if (value <= 0m)
            return Result.Failure<JournalEntry>(new Error("repair.empty", "مفيش مخزون بقيمة موجبة يتسجل"));

        var inventoryId = await _posting.ResolveAccountIdAsync(AccountKeys.Inventory, cancellationToken);
        var openingId = await _posting.ResolveAccountIdAsync(AccountKeys.OpeningBalanceEquity, cancellationToken);
        if (inventoryId is not int inventory || openingId is not int opening)
            return Result.Failure<JournalEntry>(new Error("repair.mapping", "ربط حساب المخزون أو الأرصدة الافتتاحية مش مظبوط"));

        var posted = await _posting.PostAsync(new PostJournalRequest(date,
            new[]
            {
                new JournalLineRequest(inventory, value, 0m, null, "مخزون افتتاحي"),
                new JournalLineRequest(opening, 0m, value, null, "مخزون افتتاحي")
            },
            "system", "مخزون افتتاحي — تصليح رصيد المخزون السالب", OpeningStockReference, null,
            "مخزون افتتاحي"), cancellationToken);

        if (posted.IsFailure) return Result.Failure<JournalEntry>(posted.Error);

        await _audit.WriteAsync("accounting.openingStock.post", nameof(JournalEntry), posted.Value.Id.ToString(),
            newValueJson: $"value={(value).ToString("N2", CultureInfo.InvariantCulture)}", reason: "تصليح مخزون سالب بقيد افتتاحي", cancellationToken: cancellationToken);

        return Result.Success(posted.Value);
    }
}
