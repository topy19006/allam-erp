using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record BalanceSheetSection(string Title, IReadOnlyList<StatementRow> Rows, decimal Total);

public sealed record BalanceSheetResult(DateOnly AsOf, BalanceSheetSection Assets, BalanceSheetSection Liabilities,
    BalanceSheetSection Equity, decimal NetProfit, decimal TotalAssets, decimal TotalLiabilitiesAndEquity,
    bool IsBalanced)
{
    /// <summary>الفرق بين الأصول والطرف الآخر (خصوم + حقوق ملكية). صفر يعني متوازنة.</summary>
    public decimal Difference => RoundingPolicy.Money(TotalAssets - TotalLiabilitiesAndEquity);

    /// <summary>البنود اللي بتفسّر الفرق أو إشارتها غلط — باسم الحساب ورصيده.</summary>
    public IReadOnlyList<BalanceSheetIssue> Issues { get; init; } = Array.Empty<BalanceSheetIssue>();

    /// <summary>لافتة عربية جاهزة للعرض: بتسمّي الفرق والبند المسؤول. فاضية لما كل حاجة سليمة.</summary>
    public string IntegrityMessage { get; init; } = string.Empty;
}

/// <summary>
/// بند مش سليم في الميزانية: حساب مستبعد من الإجماليات، أو نوع مش معروف، أو رصيد على عكس طبيعته.
/// </summary>
public sealed record BalanceSheetIssue(string Code, string Name, decimal Amount, string Message);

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

    /// <summary>
    /// الميزانية في تاريخ. التصنيف بيتعمل من <c>AccountType</c> بتاع الحساب نفسه — مش من أول رقم في الكود،
    /// لأن أي حساب جديد المستخدم بيدخله بكود مش على الترتيب (٦١٠٠ مصروف مثلًا) كان بيتشال من الإجمالي
    /// والبند يفضل معروض، فتطلع الميزانية مش متوازنة من غير ما حد يعرف السبب.
    /// وكل بند بره الإجماليات (حساب رئيسي عليه قيود، نوع مش معروف، رصيد على عكس طبيعته) بيتسمّى في <see cref="BalanceSheetResult.Issues"/>.
    /// </summary>
    public async Task<BalanceSheetResult> BalanceSheetAsync(DateOnly asOf, CancellationToken cancellationToken = default)
    {
        // تجميع في القاعدة على رقم الحساب (بدل تحميل كل سطور القيود في الذاكرة)،
        // وبعده خريطة الحسابات — نفس الأرقام ونفس تصنيف الأنواع.
        var aggregates = await LedgerAggregates.ByAccountAsync(_db, null, asOf, cancellationToken);
        var accounts = await _db.Accounts.AsNoTracking()
            .Select(a => new { a.Id, a.Code, a.Name, a.AccountType, a.IsHeader, a.NormalSide })
            .ToListAsync(cancellationToken);

        var issues = new List<BalanceSheetIssue>();

        // ١) الدفاتر نفسها: مجموع المدين لازم يساوي مجموع الدائن. لو اختلفوا، المشكلة في القيود مش في العرض.
        var ledgerDebit = RoundingPolicy.Money(aggregates.Values.Sum(a => a.Debit));
        var ledgerCredit = RoundingPolicy.Money(aggregates.Values.Sum(a => a.Credit));
        var ledgerGap = RoundingPolicy.Money(ledgerDebit - ledgerCredit);

        var balances = accounts
            .Where(a => aggregates.ContainsKey(a.Id))
            .Select(a => new
            {
                a.Code,
                a.Name,
                a.AccountType,
                a.IsHeader,
                a.NormalSide,
                Closing = RoundingPolicy.Money(aggregates[a.Id].Closing)
            })
            .OrderBy(r => r.Code, StringComparer.Ordinal)
            .ToList();

        var known = new[] { "asset", "liability", "equity", "revenue", "expense" };

        // ٢) الحسابات اللي بره الميزانية: رئيسية عليها قيود، أو نوعها مش معروف. دول اللي بيفسّروا أي فرق.
        var excluded = balances
            .Where(r => r.IsHeader || !known.Contains(r.AccountType))
            .Where(r => r.Closing != 0m)
            .ToList();

        foreach (var row in excluded.Where(r => r.IsHeader))
            issues.Add(new BalanceSheetIssue(row.Code, row.Name, row.Closing,
                $"{row.Code} {row.Name}: قيود على حساب رئيسي — الحساب مش داخل في الإجمالي، فرصيده بيفرّق الميزانية"));

        foreach (var row in excluded.Where(r => !r.IsHeader))
            issues.Add(new BalanceSheetIssue(row.Code, row.Name, row.Closing,
                $"{row.Code} {row.Name}: نوع الحساب «{row.AccountType}» مش من الأنواع المعروفة — رصيده بره الميزانية"));

        // ٣) البنود الداخلة — كلها بالنوع، ومفيش استبعاد بكود الحساب.
        var included = balances.Where(r => !r.IsHeader && known.Contains(r.AccountType)).ToList();

        static decimal AmountOf(string type, decimal closing) => type == "asset" ? closing : -closing;

        var assets = included.Where(r => r.AccountType == "asset")
            .Select(r => new StatementRow(r.Code, r.Name, RoundingPolicy.Money(AmountOf(r.AccountType, r.Closing)))).ToList();
        var liabilities = included.Where(r => r.AccountType == "liability")
            .Select(r => new StatementRow(r.Code, r.Name, RoundingPolicy.Money(AmountOf(r.AccountType, r.Closing)))).ToList();
        var equity = included.Where(r => r.AccountType == "equity")
            .Select(r => new StatementRow(r.Code, r.Name, RoundingPolicy.Money(AmountOf(r.AccountType, r.Closing)))).ToList();

        // ٤) بنود بإشارة غلط: رصيد على عكس الطبيعة (خزينة دائنة، مخزون سالب، مورد مدين).
        foreach (var row in included)
        {
            if (row.AccountType is not ("asset" or "liability" or "equity")) continue;
            var amount = AmountOf(row.AccountType, row.Closing);
            if (amount >= 0m) continue;
            var side = row.NormalSide == "credit" ? "دائن" : "مدين";
            issues.Add(new BalanceSheetIssue(row.Code, row.Name, RoundingPolicy.Money(amount),
                $"{row.Code} {row.Name}: رصيده عكس طبيعته ({side}) بمقدار {(Math.Abs(amount)).ToString("N2", CultureInfo.InvariantCulture)} — البند ده محتاج مراجعة"));
        }

        var revenue = RoundingPolicy.Money(included.Where(r => r.AccountType == "revenue").Sum(r => -r.Closing));
        var expenses = RoundingPolicy.Money(included.Where(r => r.AccountType == "expense").Sum(r => r.Closing));
        var netProfit = RoundingPolicy.Money(revenue - expenses);
        var totalAssets = RoundingPolicy.Money(assets.Sum(r => r.Amount));
        var totalLiabilities = RoundingPolicy.Money(liabilities.Sum(r => r.Amount));
        var totalEquity = RoundingPolicy.Money(equity.Sum(r => r.Amount) + netProfit);
        var totalRight = RoundingPolicy.Money(totalLiabilities + totalEquity);
        var difference = RoundingPolicy.Money(totalAssets - totalRight);
        var isBalanced = Math.Abs(difference) < 0.01m && Math.Abs(ledgerGap) < 0.01m;

        // ٥) لافتة واحدة بتقول الفرق ومين مسؤول عنه — مش إجمالي غلط من غير تفسير.
        var message = string.Empty;
        if (!isBalanced)
        {
            var suspects = excluded
                .OrderByDescending(r => Math.Abs(r.Closing))
                .Take(3)
                .Select(r => $"{r.Code} {r.Name} ({(r.Closing).ToString("N2", CultureInfo.InvariantCulture)})")
                .ToList();
            var why = suspects.Count > 0
                ? "البند المسؤول: " + string.Join(" · ", suspects)
                : ledgerGap != 0m
                    ? $"الدفاتر نفسها مش متوازنة: مدين {(ledgerDebit).ToString("N2", CultureInfo.InvariantCulture)} مقابل دائن {(ledgerCredit).ToString("N2", CultureInfo.InvariantCulture)} (فرق {(ledgerGap).ToString("N2", CultureInfo.InvariantCulture)})"
                    : "مفيش بند واحد مسؤول — راجع القيود اليدوية";
            message = $"الميزانية مش متوازنة — الفرق {(Math.Abs(difference)).ToString("N2", CultureInfo.InvariantCulture)} — {why}";
        }
        else if (issues.Count > 0)
        {
            var names = string.Join(" · ", issues.Take(3).Select(i => $"{i.Code} {i.Name}"));
            var more = issues.Count > 3 ? $" وغيرها {issues.Count - 3}" : string.Empty;
            message = $"الميزانية متوازنة، لكن فيها {issues.Count} بند بإشارة غلط أو مستبعد: {names}{more}";
        }

        return new BalanceSheetResult(asOf,
            new BalanceSheetSection("الأصول", assets, totalAssets),
            new BalanceSheetSection("الخصوم", liabilities, totalLiabilities),
            new BalanceSheetSection("حقوق الملكية", equity, totalEquity),
            netProfit, totalAssets, totalRight, isBalanced)
        {
            Issues = issues,
            IntegrityMessage = message
        };
    }

    private const string Operating = "operating";
    private const string Investing = "investing";
    private const string Financing = "financing";

    /// <summary>
    /// حسابات الدورة التشغيلية ورأس المال العامل: حركتها تشغيل مهما كان نوعها الخام.
    /// «عملاء» أصل، لكن التحصيل تشغيل مش استثمار؛ و«موردون» التزام، لكن السداد تشغيل مش تمويل.
    /// </summary>
    private static readonly HashSet<string> OperatingKeys = new(StringComparer.Ordinal)
    {
        AccountKeys.AccountsReceivable, AccountKeys.AccountsPayable, AccountKeys.Inventory,
        AccountKeys.InputVat, AccountKeys.OutputVat, AccountKeys.CustomerAdvances,
        AccountKeys.LoansReceivable, AccountKeys.SalariesPayable, AccountKeys.SocialInsurancePayable,
        AccountKeys.IncomeTaxPayable, AccountKeys.WithholdingTax, AccountKeys.CommissionsPayable,
        AccountKeys.EndOfServiceProvision, AccountKeys.SalesRevenue, AccountKeys.PrintingRevenue,
        AccountKeys.OtherRevenue, AccountKeys.CostOfGoodsSold, AccountKeys.DirectWages,
        AccountKeys.OperatingExpenses, AccountKeys.SalariesExpense, AccountKeys.DepreciationExpense,
        AccountKeys.SocialInsuranceExpense, AccountKeys.EndOfServiceExpense, AccountKeys.CommissionsExpense,
        AccountKeys.ScrapExpense, AccountKeys.DiscountsAllowed, AccountKeys.BankFees,
        AccountKeys.CashVariance, AccountKeys.RoundingDifference, AccountKeys.FxDifference,
        AccountKeys.BankAdjustments, AccountKeys.InterDepartment
    };

    /// <summary>أصول طويلة الأجل: شراؤها استثمار مش تشغيل.</summary>
    private static readonly HashSet<string> InvestingKeys = new(StringComparer.Ordinal)
    {
        AccountKeys.FixedAssets, AccountKeys.AccumulatedDepreciation
    };

    /// <summary>رأس المال وحقوق الملكية: حركتها تمويل.</summary>
    private static readonly HashSet<string> FinancingKeys = new(StringComparer.Ordinal)
    {
        AccountKeys.RetainedEarnings, AccountKeys.OpeningBalanceEquity
    };

    /// <summary>
    /// تصنيف الطرف التاني بدور الحساب في الدورة، مش بنوعه الخام. التصنيف بالنوع كان بيحوّل
    /// كل تحصيل عميل لـ«استثمار» (لأن العملاء أصل) وكل سداد مورد لـ«تمويل» (لأن الموردين التزام)،
    /// فالتشغيل يطلع صفر وهو مش صفر. الحساب اللي من غير ربط بيرجع لنوعه الخام زي الأول.
    /// </summary>
    private static string CashFlowBucket(string? mappingKey, string accountType)
    {
        if (mappingKey is not null)
        {
            if (InvestingKeys.Contains(mappingKey)) return Investing;
            if (FinancingKeys.Contains(mappingKey)) return Financing;
            if (OperatingKeys.Contains(mappingKey)) return Operating;
        }

        return accountType switch
        {
            "revenue" or "expense" => Operating,
            "asset" => Investing,
            "liability" or "equity" => Financing,
            _ => Operating
        };
    }

    /// <summary>
    /// التدفق النقدي: كل قيد ليه طرف في حساب نقدي بيتصنف بدور الطرف التاني في الدورة
    /// (رأس مال عامل وإيراد ومصروف = تشغيل، أصل ثابت = استثمار، حقوق ملكية = تمويل).
    /// </summary>
    public async Task<List<CashFlowMonth>> CashFlowAsync(int year, CancellationToken cancellationToken = default)
    {
        var cashAccountIds = await CashAccountIdsAsync(cancellationToken);
        var accounts = await _db.Accounts.AsNoTracking()
            .Select(a => new { a.Id, a.AccountType, a.Code }).ToListAsync(cancellationToken);
        // الدور من دليل الحسابات (MappingKey → AccountCode)، مش من نوع الحساب الخام.
        var keyByCode = (await _db.AccountMappings.AsNoTracking()
                .Select(m => new { m.MappingKey, m.AccountCode }).ToListAsync(cancellationToken))
            .GroupBy(m => m.AccountCode, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().MappingKey, StringComparer.Ordinal);
        var buckets = accounts.ToDictionary(a => a.Id,
            a => CashFlowBucket(keyByCode.GetValueOrDefault(a.Code), a.AccountType));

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
                var roles = entry.Lines
                    .Where(l => !cashAccountIds.Contains(l.AccountId))
                    .Select(l => buckets.GetValueOrDefault(l.AccountId, Operating))
                    .ToList();

                // قيد واحد ممكن يلمس أكتر من دور (شراء أصل بضريبة مدخلات، سداد قرض بفايدة).
                // الاستثمار بياخد الأولوية، وبعده التمويل، والباقي تشغيل — القيد بيتحسب مرة واحدة.
                var bucket = roles.Contains(Investing) ? Investing
                    : roles.Contains(Financing) ? Financing
                    : Operating;

                switch (bucket)
                {
                    case Investing: investing += cashDelta; break;
                    case Financing: financing += cashDelta; break;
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

        // فاتورة ملغية مش مبيعات ومش ضريبة: القاعدة الموحدة بتستثنيها.
        var invoices = await _db.Invoices.ActiveInvoices().AsNoTracking()
            .Where(i => i.InvoiceDate >= fromDate && i.InvoiceDate <= toDate)
            .Select(i => new { i.Subtotal, i.VatAmount, i.BaseTotal, i.FxRate }).ToListAsync(cancellationToken);

        var bills = await _db.SupplierBills.AsNoTracking()
            .Where(b => b.BillDate >= fromDate && b.BillDate <= toDate)
            .Select(b => new { b.Subtotal, b.VatAmount, b.BaseTotal, b.FxRate }).ToListAsync(cancellationToken);

        // الأساس بالعملة الأساسية: الضريبة (outputVat/inputVat) جاية من الدفاتر بالجنيه،
        // فجمع الأساس بعملة المستند كان بيطلّع تقرير ض.ق.م أساسه وضريبته على مقياسين مختلفين.
        var invoiceBase = RoundingPolicy.Money(invoices
            .Sum(i => CurrencyService.BaseOf(i.BaseTotal, i.Subtotal, i.FxRate)));
        var billBase = RoundingPolicy.Money(bills
            .Sum(b => CurrencyService.BaseOf(b.BaseTotal, b.Subtotal, b.FxRate)));

        var lines = new List<VatReportLine>
        {
            new("ضريبة المخرجات (مبيعات)", invoiceBase, outputVat, "output"),
            new("ضريبة المدخلات (مشتريات ومصروفات)", billBase, inputVat, "input"),
            new("الصافي المستحق للمصلحة", RoundingPolicy.Money(invoiceBase - billBase), net, "net")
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
