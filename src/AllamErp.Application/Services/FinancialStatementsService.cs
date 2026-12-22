using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record BalanceSheetSection(string Title, IReadOnlyList<StatementRow> Rows, decimal Total);

public sealed record BalanceSheetResult(DateOnly AsOf, BalanceSheetSection Assets, BalanceSheetSection Liabilities,
    BalanceSheetSection Equity, decimal NetProfit, decimal TotalAssets, decimal TotalLiabilitiesAndEquity,
    bool IsBalanced);

public sealed record CashFlowMonth(string Month, string MonthTitle, decimal Operating, decimal Investing,
    decimal Financing, decimal Net, decimal Opening, decimal Closing);

public sealed record VatReportLine(string Description, decimal Base, decimal Vat, string Treatment);

public sealed record VatReport(DateOnly FromDate, DateOnly ToDate, decimal OutputVat, decimal InputVat,
    decimal Payable, int InvoiceCount, int BillCount, IReadOnlyList<VatReportLine> Lines);

public sealed record CostCenterRow(int Id, string Code, string Name, decimal Expenses, decimal Wages, decimal Total);

/// <summary>
/// التقارير المالية اللي مش موجودة في الشاشة القديمة: الميزانية في أي تاريخ، التدفق النقدي الشهري
/// مقسم تشغيل واستثمار وتمويل، تقرير الضريبة الشهري، وتكلفة كل مركز.
/// </summary>
public sealed class FinancialStatementsService
{
    private static readonly string[] MonthNames =
    {
        "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو",
        "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر"
    };

    private readonly IAppDbContext _db;
    private readonly AccountingService _accounting;
    private readonly IClock _clock;

    public FinancialStatementsService(IAppDbContext db, AccountingService accounting, IClock clock)
    {
        _db = db;
        _accounting = accounting;
        _clock = clock;
    }

    public async Task<BalanceSheetResult> BalanceSheetAsync(DateOnly asOf, CancellationToken cancellationToken = default)
    {
        var rows = await _accounting.BalanceSheetAsync(asOf, cancellationToken);
        var income = await _accounting.IncomeStatementAsync(new DateOnly(1900, 1, 1), asOf, cancellationToken);

        var assets = rows.Where(r => r.Code.StartsWith("1")).OrderBy(r => r.Code).ToList();
        var liabilities = rows.Where(r => r.Code.StartsWith("2")).OrderBy(r => r.Code).ToList();
        var equity = rows.Where(r => r.Code.StartsWith("3")).OrderBy(r => r.Code).ToList();

        // الإيراد بيطلع موجب في قائمة الدخل والمصروف كمان موجب، فالصافي = إيراد - مصروف.
        var revenue = RoundingPolicy.Money(income.Where(r => r.Code.StartsWith("4")).Sum(r => r.Amount));
        var expenses = RoundingPolicy.Money(income.Where(r => r.Code.StartsWith("5")).Sum(r => r.Amount));
        var netProfit = RoundingPolicy.Money(revenue - expenses);
        var totalAssets = RoundingPolicy.Money(assets.Sum(r => r.Amount));
        var totalLiabilities = RoundingPolicy.Money(liabilities.Sum(r => r.Amount));
        var totalEquity = RoundingPolicy.Money(equity.Sum(r => r.Amount) + netProfit);

        return new BalanceSheetResult(asOf,
            new BalanceSheetSection("الأصول", assets, totalAssets),
            new BalanceSheetSection("الخصوم", liabilities, totalLiabilities),
            new BalanceSheetSection("حقوق الملكية", equity, totalEquity),
            netProfit, totalAssets, RoundingPolicy.Money(totalLiabilities + totalEquity),
            Math.Abs(totalAssets - RoundingPolicy.Money(totalLiabilities + totalEquity)) < 0.01m);
    }

    /// <summary>
    /// التدفق النقدي: كل قيد ليه طرف في حساب نقدي بيتصنف حسب نوع الطرف التاني
    /// (إيراد/مصروف = تشغيل، أصل ثابت = استثمار، التزام/حقوق ملكية = تمويل).
    /// </summary>
    public async Task<List<CashFlowMonth>> CashFlowAsync(int year, CancellationToken cancellationToken = default)
    {
        var cashAccountIds = await CashAccountIdsAsync(cancellationToken);
        var accounts = await _db.Accounts.AsNoTracking()
            .Select(a => new { a.Id, a.AccountType, a.Code }).ToListAsync(cancellationToken);
        var types = accounts.ToDictionary(a => a.Id, a => a.AccountType);

        var from = new DateOnly(year, 1, 1);
        var to = new DateOnly(year, 12, 31);

        var entries = await _db.JournalEntries.AsNoTracking()
            .Where(e => e.IsPosted && e.EntryDate >= from && e.EntryDate <= to)
            .Select(e => new
            {
                e.Id,
                e.EntryDate,
                Lines = e.Lines.Select(l => new { l.AccountId, l.Debit, l.Credit })
            })
            .ToListAsync(cancellationToken);

        var opening = await CashBalanceAsync(cashAccountIds, from.AddDays(-1), cancellationToken);
        var rows = new List<CashFlowMonth>(12);
        var running = opening;

        for (var month = 1; month <= 12; month++)
        {
            decimal operating = 0m, investing = 0m, financing = 0m;

            foreach (var entry in entries.Where(e => e.EntryDate.Month == month))
            {
                var cashLines = entry.Lines.Where(l => cashAccountIds.Contains(l.AccountId)).ToList();
                if (cashLines.Count == 0) continue;

                var cashDelta = cashLines.Sum(l => l.Debit - l.Credit);
                var others = entry.Lines.Where(l => !cashAccountIds.Contains(l.AccountId)).ToList();

                var bucket = "operating";
                foreach (var line in others)
                {
                    if (!types.TryGetValue(line.AccountId, out var type)) continue;
                    if (type is "asset" && !IsCashCode(accounts.First(a => a.Id == line.AccountId).Code))
                        bucket = "investing";
                    else if (type is "liability" or "equity")
                        bucket = bucket == "investing" ? bucket : "financing";
                }

                switch (bucket)
                {
                    case "investing": investing += cashDelta; break;
                    case "financing": financing += cashDelta; break;
                    default: operating += cashDelta; break;
                }
            }

            operating = RoundingPolicy.Money(operating);
            investing = RoundingPolicy.Money(investing);
            financing = RoundingPolicy.Money(financing);
            var net = RoundingPolicy.Money(operating + investing + financing);
            var closing = RoundingPolicy.Money(running + net);

            rows.Add(new CashFlowMonth($"{year:D4}-{month:D2}", $"{MonthNames[month - 1]} {year}", operating,
                investing, financing, net, running, closing));
            running = closing;
        }

        return rows;
    }

    private static bool IsCashCode(string code) => code.StartsWith("11", StringComparison.Ordinal);

    private async Task<List<int>> CashAccountIdsAsync(CancellationToken cancellationToken)
    {
        var codes = await _db.CashBoxes.AsNoTracking().Select(b => b.AccountCode).ToListAsync(cancellationToken);
        var ids = await _db.Accounts.AsNoTracking()
            .Where(a => codes.Contains(a.Code) || a.Code.StartsWith("11"))
            .Select(a => a.Id).ToListAsync(cancellationToken);
        return ids.Distinct().ToList();
    }

    private async Task<decimal> CashBalanceAsync(List<int> accountIds, DateOnly asOf, CancellationToken cancellationToken)
    {
        if (accountIds.Count == 0) return 0m;
        var net = await (
            from line in _db.JournalLines
            join entry in _db.JournalEntries on line.JournalEntryId equals entry.Id
            where entry.IsPosted && entry.EntryDate <= asOf && accountIds.Contains(line.AccountId)
            select line.Debit - line.Credit).SumAsync(cancellationToken);
        return RoundingPolicy.Money(net);
    }

    /// <summary>تقرير الضريبة: ضريبة مخرجات ناقص مدخلات من الدفاتر، ومعه عدد الفواتير والمستندات.</summary>
    public async Task<VatReport> VatReportAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var (outputVat, inputVat, net) = await _accounting.VatReturnAsync(fromDate, toDate, cancellationToken);

        var invoices = await _db.Invoices.AsNoTracking()
            .Where(i => i.InvoiceDate >= fromDate && i.InvoiceDate <= toDate)
            .Select(i => new { i.Subtotal, i.VatAmount }).ToListAsync(cancellationToken);

        var bills = await _db.SupplierBills.AsNoTracking()
            .Where(b => b.BillDate >= fromDate && b.BillDate <= toDate)
            .Select(b => new { b.Subtotal, b.VatAmount }).ToListAsync(cancellationToken);

        var lines = new List<VatReportLine>
        {
            new("ضريبة المخرجات (مبيعات)", RoundingPolicy.Money(invoices.Sum(i => i.Subtotal)), outputVat, "output"),
            new("ضريبة المدخلات (مشتريات ومصروفات)", RoundingPolicy.Money(bills.Sum(b => b.Subtotal)), inputVat, "input"),
            new("الصافي المستحق للمصلحة", RoundingPolicy.Money(invoices.Sum(i => i.Subtotal) - bills.Sum(b => b.Subtotal)),
                net, "net")
        };

        return new VatReport(fromDate, toDate, outputVat, inputVat, net, invoices.Count, bills.Count, lines);
    }

    /// <summary>تكلفة كل مركز: بنود المصروفات والأجور المرحلة على المركز في الفترة.</summary>
    public async Task<List<CostCenterRow>> CostCenterReportAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var centers = await _db.CostCenters.AsNoTracking().OrderBy(c => c.Code).ToListAsync(cancellationToken);

        var lines = await (
            from line in _db.JournalLines
            join entry in _db.JournalEntries on line.JournalEntryId equals entry.Id
            join account in _db.Accounts on line.AccountId equals account.Id
            where entry.IsPosted && entry.EntryDate >= fromDate && entry.EntryDate <= toDate
                  && line.CostCenterId != null && account.AccountType == "expense"
            select new { CenterId = line.CostCenterId!.Value, account.Code, line.Debit, line.Credit })
            .ToListAsync(cancellationToken);

        var rows = new List<CostCenterRow>(centers.Count);
        foreach (var center in centers)
        {
            var centerLines = lines.Where(l => l.CenterId == center.Id).ToList();
            var expenses = RoundingPolicy.Money(centerLines.Where(l => !l.Code.StartsWith("512"))
                .Sum(l => l.Debit - l.Credit));
            var wages = RoundingPolicy.Money(centerLines.Where(l => l.Code.StartsWith("512"))
                .Sum(l => l.Debit - l.Credit));
            rows.Add(new CostCenterRow(center.Id, center.Code, center.NameAr, expenses, wages,
                RoundingPolicy.Money(expenses + wages)));
        }

        var unassigned = RoundingPolicy.Money(lines.Where(l => centers.All(c => c.Id != l.CenterId))
            .Sum(l => l.Debit - l.Credit));
        if (Math.Abs(unassigned) > 0.001m)
            rows.Add(new CostCenterRow(0, "-", "غير موزع", unassigned, 0m, unassigned));

        return rows;
    }

    public async Task<List<(DateOnly From, DateOnly To, string Title)>> AvailablePeriodsAsync(
        CancellationToken cancellationToken = default)
    {
        var periods = await _db.FiscalPeriods.AsNoTracking().OrderByDescending(p => p.StartDate).Take(24)
            .Select(p => new { p.StartDate, p.EndDate, p.NameAr }).ToListAsync(cancellationToken);
        var today = _clock.Today;
        var list = periods.Select(p => (p.StartDate, p.EndDate, $"{p.NameAr} {p.StartDate.Year}")).ToList();
        if (list.Count == 0) list.Add((new DateOnly(today.Year, today.Month, 1), today, "الشهر الحالي"));
        return list;
    }
}
