using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting.Paper;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Reporting;

/// <summary>
/// بيبني أقسام أي تقرير في الفهرس من نفس الداتا اللي في القاعدة — عشان التصدير الموحد
/// والتقارير المجدولة وحزمة الشهر كلهم يطلعوا من نفس المصدر.
///
/// ٢٨/١٢: الأقسام اللي كانت بترجع «لا توجد بيانات» لتسعة تقارير من الفهرس (كشف حساب، إنتاج،
/// تكلفة، أعمار المخزون، دفتر الأستاذ، قائمة الدخل، الميزانية، أعمار الديون، الضريبة) بقت
/// بتتبني فعلاً من قاعدة البيانات، وكل الأرقام مجمّعة في SQL مش في الذاكرة.
/// </summary>
public sealed partial class ReportBuilder
{
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    private readonly AppDbContext _db;
    private readonly IClock _clock;
    private readonly ReportsAnalyticsService _analytics;

    public ReportBuilder(AppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
        _analytics = new ReportsAnalyticsService(db, clock);
    }

    // عزل اتجاه (LRE…PDF) حوالين الرقم قبل ما يدخل جملة عربية: العلامات المحايدة
    // (السالب، النسبة، الشرطة، الشرطة المائلة في التاريخ) بتتقفّل في مكان غلط من غير عزل —
    // «-55.8%» تظهر «%55.8-» و«12/03/2027» تنقلب. نفس المعزّل المستخدم في ReportExporter
    // وAllamPaper عشان السلوك يبقى واحد في PDF وExcel والورق.
    internal static string Money(decimal value) => AllamPaper.Ltr(value.ToString("N2", Culture));
    internal static string Qty(decimal value) => AllamPaper.Ltr(value.ToString("N2", Culture));
    internal static string Count(int value) => AllamPaper.Ltr(value.ToString("N0", Culture));
    internal static string Count(long value) => AllamPaper.Ltr(value.ToString("N0", Culture));
    internal static string Date(DateOnly value) => AllamPaper.Ltr(value.ToString("dd/MM/yyyy", Culture));
    internal static string Date(DateTime value) => AllamPaper.Ltr(value.ToString("dd/MM/yyyy", Culture));
    /// <summary>
    /// نسبة مئوية للعرض. القسمة على تكلفة ≈ صفر بتطلع أرقام زي −29,289.1٪ و−25,538.9٪ —
    /// رقم مستحيل بيضرب مصداقية التقرير قدام العميل، فبيكتب مكانه «—».
    /// </summary>
    internal static string Pct(decimal value) =>
        Math.Abs(value) > 999m ? "—" : AllamPaper.Ltr(value.ToString("0.0", Culture) + "٪");

    /// <summary>نسبة مش معروفة (هامش تكلفته مش مسجّلة) بتتطبع «—» مش ٠٪.</summary>
    internal static string Pct(decimal? value) => value is { } pct ? Pct(pct) : "—";

    /// <summary>«—» لما الرقم مجهول — نفس قاعدة Pct: صفر مش بديل للمجهول.</summary>
    internal static string Money(decimal? value) => value is { } amount ? Money(amount) : "—";

    /// <summary>أقسام التقرير كاملة — للتصدير والطباعة.</summary>
    public Task<IReadOnlyList<ExportSection>> BuildAsync(string reportKey, DateOnly from, DateOnly to,
        CancellationToken cancellationToken = default) =>
        BuildAsync(reportKey, from, to, null, cancellationToken);

    /// <summary>
    /// نفس الأقسام لكن الشاشة بتطلب أول <paramref name="rowLimit"/> صف بس: الاستعلام بيسحب صفحة
    /// واحدة والعدّ لوحده، بدل ما الشاشة تحمّل ١٥٥ ألف فاتورة عشان تعرض ٥٠٠.
    /// </summary>
    public async Task<IReadOnlyList<ExportSection>> BuildAsync(string reportKey, DateOnly from, DateOnly to,
        int? rowLimit, CancellationToken cancellationToken = default)
    {
        switch (reportKey)
        {
            case "sales": return await SalesAsync(from, to, rowLimit, cancellationToken);
            case "profit": return await ProfitAsync(from, to, cancellationToken);
            case "statement": return await StatementsAsync(from, to, cancellationToken);
            case "quality": return await QualityAsync(from, to, cancellationToken);
            case "production": return await ProductionAsync(from, to, cancellationToken);
            case "cost": return await CostAsync(from, to, cancellationToken);
            case "productivity": return await ProductivityAsync(from, to, cancellationToken);
            case "waste": return await WasteAsync(from, to, cancellationToken);
            case "stock": return await StockAsync(from, to, cancellationToken);
            case "idle": return await IdleAsync(cancellationToken);
            case "aging": return await StockAgingAsync(cancellationToken);
            case "purchases": return await PurchasesAsync(from, to, cancellationToken);
            case "payroll": return await PayrollAsync(from, to, cancellationToken);
            case "trial": return await TrialAsync(from, to, cancellationToken);
            case "ledger": return await LedgerAsync(from, to, cancellationToken);
            case "income": return await IncomeAsync(from, to, cancellationToken);
            case "balance-sheet": return await BalanceSheetAsync(to, cancellationToken);
            case "receivables-aging": return await ReceivablesAgingAsync(to, cancellationToken);
            case "tax-summary": return await TaxSummaryAsync(from, to, cancellationToken);
            case "compare": return await CompareAsync(from, to, cancellationToken);
            case "jobs": return await JobsAsync(from, to, cancellationToken);
            case "owner": return await OwnerAsync(cancellationToken);
            case "cash": return await CashAsync(cancellationToken);
            case "supplierAging": return await SupplierAgingAsync(cancellationToken);
            case "orderCost": return await OrderCostAsync(from, to, cancellationToken);
            case "onTime": return await OnTimeAsync(from, to, cancellationToken);
            case "materialUse": return await MaterialUseAsync(from, to, cancellationToken);
            case "plan": return await PlanAsync(from, to, cancellationToken);
            case "departments": return await DepartmentsAsync(from, to, cancellationToken);
            case "topItems": return await TopItemsAsync(from, to, cancellationToken);
            case "lostSales": return await LostSalesAsync(from, to, cancellationToken);
            case "purchaseUse": return await PurchaseUseAsync(from, to, cancellationToken);
            case "yearOverYear": return await YearOverYearAsync(cancellationToken);
            case "dailyOps": return await DailyOpsAsync(cancellationToken);
            case "management": return (await BuildManagementAsync(from, to, cancellationToken)).Sections;
            default: return new[] { ExportSection.Empty("التقرير") };
        }
    }

    /// <summary>
    /// التقرير الإداري الشهري (بند ١٦٦) — نفس الأقسام اللي بتطلع في الـPDF، بس من الفهرس:
    /// ملخص الشهر وأداء الأقسام والالتزام بالتسليم والتكلفة الفعلية والشراء مقابل الاستهلاك.
    /// الأرقام بترجع كمان عشان الشاشة تعرضها من نفس الحساب بدل ما تتحسب مرتين.
    /// </summary>
    public sealed record ManagementMonthlyReport(IReadOnlyList<ExportSection> Sections, decimal Sales,
        decimal Collected, int ProducedQty, decimal WasteValue, decimal StockValue, decimal Payroll,
        decimal GrossProfit);

    public async Task<ManagementMonthlyReport> BuildManagementAsync(DateOnly from, DateOnly to,
        CancellationToken cancellationToken = default)
    {
        // أرقام الشهر الأربعة بس — مش لوحة المالك كاملة (١٠ تجميعات وأوامر متأخرة).
        var kpis = await Insights.ManagementKpisAsync(from, to, cancellationToken);
        var departments = await DepartmentsAsync(from, to, cancellationToken);
        var onTime = await OnTimeAsync(from, to, cancellationToken);
        var costs = await OrderCostAsync(from, to, cancellationToken);
        var purchases = await PurchaseUseAsync(from, to, cancellationToken);

        var produced = await _db.ProductionLogs.Where(l => l.WorkDate >= from && l.WorkDate <= to)
            .SumAsync(l => (int?)l.QtyGood, cancellationToken) ?? 0;
        var wasteValue = await _db.WasteLogs.Where(w => w.WorkDate >= from && w.WorkDate <= to)
            .SumAsync(w => (decimal?)w.CostValue, cancellationToken) ?? 0m;
        // الراتب لازم يكون لشهر التقرير نفسه، مش آخر مسير متسجل مهما كان شهره.
        var payrollMonth = $"{from:yyyy}-{from:MM}";
        var payroll = await _db.PayrollRuns.Where(r => r.Status != "cancelled" && r.Month == payrollMonth)
            .OrderByDescending(r => r.CreatedAt).Select(r => r.TotalNet).FirstOrDefaultAsync(cancellationToken);

        var sales = kpis.Sales;
        var collected = kpis.Collections;
        var stock = kpis.Stock;
        var profit = kpis.Profit;

        var sections = new List<ExportSection>
        {
            new("ملخص الشهر", new[] { new ExportColumn("البند", 2f), new ExportColumn("القيمة", 1f, true) },
                new[]
                {
                    // «بدون ضريبة» مكتوبة عشان الرقم مايتقريش غلط: الضريبة بتتحصّل للمصلحة مش إيراد.
                    new[] { "المبيعات (بدون ضريبة)", Money(sales) },
                    new[] { "التحصيل", Money(collected) },
                    new[] { "الربح الإجمالي", Money(profit) },
                    new[] { "القطع المنتجة", Count(produced) },
                    new[] { "قيمة الهالك", Money(wasteValue) },
                    new[] { "قيمة المخزون", Money(stock) },
                    new[] { "آخر مسير رواتب", Money(payroll) }
                }, Array.Empty<string>())
        };

        sections.AddRange(departments);
        sections.AddRange(onTime);
        sections.Add(Head(costs, "أعلى 10 أوامر في فرق التكلفة", 10));
        sections.Add(Head(purchases, "شراء مقابل استهلاك (أعلى 10 فروق)", 10));

        return new ManagementMonthlyReport(sections, sales, collected, produced, wasteValue, stock, payroll, profit);
    }

    /// <summary>أول ١٠ صفوف من تقرير كامل — بنفس أعمدة التقرير الأصلي.</summary>
    private static ExportSection Head(IReadOnlyList<ExportSection> sections, string title, int take)
    {
        var source = sections.FirstOrDefault();
        if (source is null) return ExportSection.Empty(title);
        return new ExportSection(title, source.Columns, source.Rows.Take(take).ToList(), source.Summary);
    }

    /// <summary>سطر واحد يوضّح إن القسم فاضي لسبب، بدل جدول بعنوان ومفيش تحته ولا صف.</summary>
    private static IReadOnlyList<IReadOnlyList<string>> OrEmpty(IReadOnlyList<IReadOnlyList<string>> rows, int columns,
        string message = "لا توجد حركة في الفترة") =>
        rows.Count > 0
            ? rows
            : new[] { (IReadOnlyList<string>)Enumerable.Range(0, columns)
                .Select(i => i == 1 ? message : "—").ToArray() };

    private static ExportSection Section(string title, (string Title, float Width, bool Numeric)[] columns,
        IReadOnlyList<IReadOnlyList<string>> rows, params string[] summary)
    {
        // مفيش قسم بيطلع بعنوان وجدول فاضي: لو مفيش بيانات بنكتب سطر واحد بيقول كده.
        var safeRows = rows.Count > 0
            ? rows
            : new[]
            {
                (IReadOnlyList<string>)Enumerable.Range(0, columns.Length)
                    .Select(i => i == 1 ? "لا توجد بيانات في الفترة" : "—").ToArray()
            };
        return new ExportSection(title, columns.Select(c => new ExportColumn(c.Title, c.Width, c.Numeric)).ToArray(),
            safeRows, summary);
    }

    private async Task<IReadOnlyList<ExportSection>> SalesAsync(DateOnly from, DateOnly to, int? rowLimit,
        CancellationToken ct)
    {
        var period = _db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.InvoiceDate >= from && i.InvoiceDate <= to);
        var invoiceCount = await period.CountAsync(ct);
        var invoiceQuery = period.OrderBy(i => i.InvoiceDate)
            .Select(i => new { i.InvoiceNumber, i.InvoiceDate, i.CustomerId, i.Total, i.PaidAmount, i.BaseTotal, i.FxRate });
        var invoices = await (rowLimit is { } limit ? invoiceQuery.Take(limit) : invoiceQuery).ToListAsync(ct);
        var customers = await _db.Customers.AsNoTracking()
            .ToDictionaryAsync(c => c.Id, c => c.Name, ct);

        var rows = invoices.OrderBy(i => i.InvoiceDate).Select(i => (IReadOnlyList<string>)new[]
        {
            Date(i.InvoiceDate),
            i.InvoiceNumber,
            customers.TryGetValue(i.CustomerId, out var name) ? name : "عميل",
            Money(i.Total),
            Money(i.PaidAmount),
            Money(i.Total - i.PaidAmount)
        }).ToList();

        var aging = await AgingRowsAsync(to, ct);
        return new[]
        {
            Section("فواتير الفترة",
                new[] { ("التاريخ", 1f, false), ("الفاتورة", 1.2f, false), ("العميل", 2f, false), ("الإجمالي", 1.2f, true), ("المدفوع", 1.2f, true), ("المتبقي", 1.2f, true) },
                rows,
                rowLimit is { } shown && invoiceCount > shown
                    ? $"عرض أول {Count(shown)} من {Count(invoiceCount)} فاتورة — الباقي في التصدير"
                    : $"{Count(invoiceCount)} فاتورة",
                $"الإجمالي {Money(invoices.Sum(i => AllamErp.Domain.Calculators.MoneySums.BaseOf(i.BaseTotal, i.Total, i.FxRate)))}",
                $"المتبقي {Money(invoices.Sum(i => AllamErp.Domain.Calculators.MoneySums.ToBase(i.Total - i.PaidAmount, i.FxRate)))}"),
            Section("أعمار الديون لكل عميل",
                new[] { ("العميل", 2.2f, false), ("جاري", 1f, true), ("1-30", 1f, true), ("31-60", 1f, true), ("61-90", 1f, true), ("أكثر من 90", 1.1f, true), ("الإجمالي", 1.2f, true) },
                aging.Rows,
                $"المتأخر {Money(aging.Overdue)} من {Money(aging.Total)}")
        };
    }

    /// <summary>الأساس كلمة مش رقم: «فعلي» مش زي «تقديري» ومش زي «غير مسجّل».</summary>
    private static string BasisWord(string costBasis) => costBasis switch
    {
        "unrecorded" => "غير مسجّل",
        "estimated" => "تقديري",
        _ => "فعلي"
    };

    /// <summary>اللي لسه ما اتسلّمش — إيراد متوقع مش بيع.</summary>
    private static string UndeliveredLine(ProfitabilityReport report) =>
        $"لسه ما اتسلّمش {Money(report.Rows.Sum(r => r.Undelivered))}";

    /// <summary>تكلفة اتسجلت بعد إغلاق الأمر: الفرق اللي كان بيطلع رقمين متعارضين.</summary>
    private static string AfterCloseLine(ProfitabilityReport report)
    {
        var after = report.Rows.Sum(r => r.CostAfterClose);
        return after > 0m ? $"تكلفة اتسجلت بعد الإغلاق: +{Money(after)}" : string.Empty;
    }

    private sealed record AgingTable(IReadOnlyList<IReadOnlyList<string>> Rows, decimal Total, decimal Overdue);

    /// <summary>أعمار ديون العملاء: كل فاتورة غير مسددة بالكامل بتتحسب على شريحة تأخرها.</summary>
    private async Task<AgingTable> AgingRowsAsync(DateOnly asOf, CancellationToken ct)
    {
        // أعمار الديون بتتجمّع في SQL لكل عميل: قبل كده كان بيحمّل كل الفواتير المفتوحة
        // (١٥٠ ألف على ١٠٠×) ويجمّعها في الذاكرة — وده كان أكبر جزء من زمن تقرير المبيعات.
        var d30 = asOf.AddDays(-30);
        var d60 = asOf.AddDays(-60);
        var d90 = asOf.AddDays(-90);
        var openQuery = _db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.InvoiceDate <= asOf && i.Total > i.PaidAmount);

        var withDue = await openQuery
            .Where(i => i.DueDate != null)
            .GroupBy(i => i.CustomerId)
            .Select(g => new
            {
                CustomerId = g.Key,
                // بالعملة الأساسية: الأعمار والتقارير بالجنيه، وفاتورة بعملة أجنبية لازم تتحول بسعرها.
                // التعبير مكتوب بعمليات بسيطة عشان يترجم لـSQL (نداء دالة جوه تجميع مش بيترجم)،
                // وده نفس النمط المستخدم في SalesService ملخص المبيعات.
                Current = g.Sum(i => (i.DueDate >= asOf ? i.Total - i.PaidAmount : 0m)
                    * (i.FxRate <= 0m ? 1m : i.FxRate) / 1m),
                D30 = g.Sum(i => (i.DueDate < asOf && i.DueDate >= d30 ? i.Total - i.PaidAmount : 0m)
                    * (i.FxRate <= 0m ? 1m : i.FxRate) / 1m),
                D60 = g.Sum(i => (i.DueDate < d30 && i.DueDate >= d60 ? i.Total - i.PaidAmount : 0m)
                    * (i.FxRate <= 0m ? 1m : i.FxRate) / 1m),
                D90 = g.Sum(i => (i.DueDate < d60 && i.DueDate >= d90 ? i.Total - i.PaidAmount : 0m)
                    * (i.FxRate <= 0m ? 1m : i.FxRate) / 1m),
                Over = g.Sum(i => (i.DueDate < d90 ? i.Total - i.PaidAmount : 0m)
                    * (i.FxRate <= 0m ? 1m : i.FxRate) / 1m)
            })
            .ToListAsync(ct);

        // الفواتير اللي مالهاش تاريخ استحقاق (قليلة): استحقاقها = تاريخ الفاتورة + ٣٠ يوم.
        var withoutDue = await openQuery.Where(i => i.DueDate == null)
            .Select(i => new { i.CustomerId, i.InvoiceDate, Outstanding = i.Total - i.PaidAmount, i.FxRate })
            .ToListAsync(ct);

        var customers = await _db.Customers.AsNoTracking()
            .ToDictionaryAsync(c => c.Id, c => c.Name, ct);

        var buckets = withDue
            .Select(x => (CustomerId: x.CustomerId, Current: x.Current, D30: x.D30, D60: x.D60, D90: x.D90, Over: x.Over))
            .Concat(withoutDue.GroupBy(i => i.CustomerId).Select(g =>
            {
                decimal current = 0m, b30 = 0m, b60 = 0m, b90 = 0m, over = 0m;
                foreach (var invoice in g)
                {
                    var outstanding = AllamErp.Domain.Calculators.MoneySums.ToBase(invoice.Outstanding, invoice.FxRate);
                    var late = asOf.DayNumber - invoice.InvoiceDate.AddDays(30).DayNumber;
                    if (late <= 0) current += outstanding;
                    else if (late <= 30) b30 += outstanding;
                    else if (late <= 60) b60 += outstanding;
                    else if (late <= 90) b90 += outstanding;
                    else over += outstanding;
                }

                return (CustomerId: g.Key, Current: current, D30: b30, D60: b60, D90: b90, Over: over);
            }))
            .GroupBy(x => x.CustomerId)
            .Select(g =>
            {
                var current = g.Sum(x => x.Current);
                var d30 = g.Sum(x => x.D30);
                var d60 = g.Sum(x => x.D60);
                var d90 = g.Sum(x => x.D90);
                var over = g.Sum(x => x.Over);
                var total = current + d30 + d60 + d90 + over;
                var row = (IReadOnlyList<string>)new[]
                {
                    customers.TryGetValue(g.Key, out var name) ? name : $"عميل #{g.Key}",
                    Money(current), Money(d30), Money(d60), Money(d90), Money(over), Money(total)
                };
                return (Row: row, Total: total, Overdue: d30 + d60 + d90 + over);
            })
            .OrderByDescending(x => x.Total)
            .ToList();

        return new AgingTable(buckets.Select(x => x.Row).ToList(), buckets.Sum(x => x.Total),
            buckets.Sum(x => x.Overdue));
    }

    private async Task<IReadOnlyList<ExportSection>> ProfitAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var report = await _analytics.ProfitabilityAsync(from, to, ct);
        var rows = report.Rows.Select(r => (IReadOnlyList<string>)new[]
        {
            r.OrderNumber, r.Customer, r.Qty.ToString("N0", Culture), Money(r.Revenue), Money(r.Materials),
            Money(r.Labor), Money(r.Waste),
            r.CostBasis == "unrecorded" ? "غير مسجّلة" : Money(r.Cost),
            r.InProgress ? "—" : Money(r.Profit),
            r.InProgress || r.CostBasis == "unrecorded" ? "—" : Pct(r.MarginPct),
            r.InProgress ? "—" : Money(r.ProfitPerPiece),
            r.InProgress ? "قيد التنفيذ" : BasisWord(r.CostBasis), Money(r.Undelivered)
        }).ToList();

        var unrecorded = report.Rows.Count(r => r.CostBasis == "unrecorded");
        var footers = unrecorded > 0
            ? new[]
            {
                $"الإيراد {Money(report.Revenue)}", $"التكلفة {Money(report.Cost)}", $"الربح {Money(report.Profit)}",
                $"النسبة مش محسوبة — {unrecorded} أمر بتكلفة غير مسجّلة",
                UndeliveredLine(report), AfterCloseLine(report)
            }
            : new[]
            {
                $"الإيراد {Money(report.Revenue)}", $"التكلفة {Money(report.Cost)}", $"الربح {Money(report.Profit)}",
                UndeliveredLine(report), AfterCloseLine(report)
            };

        return new[]
        {
            Section("ربح أوامر التشغيل",
                new[] { ("الأمر", 1.2f, false), ("العميل", 1.8f, false), ("الكمية", 0.8f, true), ("الإيراد", 1f, true), ("خامات", 1f, true), ("عمالة", 1f, true), ("هالك", 0.9f, true), ("التكلفة", 1f, true), ("الربح", 1f, true), ("النسبة", 0.8f, true), ("ربح القطعة", 1f, true), ("الأساس", 1.1f, false), ("لسه ما اتسلّمش", 1.1f, true) },
                rows,
                footers)
        };
    }

    /// <summary>كشف حساب مختصر لكل عميل: رصيد افتتاحي، فواتير الفترة، تحصيلات، مرتجعات، والرصيد.</summary>
    private async Task<IReadOnlyList<ExportSection>> StatementsAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var customers = await _db.Customers.AsNoTracking()
            .Where(c => !c.IsDeleted)
            .Select(c => new { c.Id, c.Code, c.Name, c.Phone, c.OpeningBalance })
            .ToListAsync(ct);

        var invoices = await _db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.InvoiceDate >= from && i.InvoiceDate <= to)
            .GroupBy(i => i.CustomerId)
            .Select(g => new
            {
                CustomerId = g.Key,
                Total = g.Sum(x => x.BaseTotal > 0m
                    ? x.BaseTotal
                    : x.Total * (x.FxRate <= 0m ? 1m : x.FxRate) / 1m)
            })
            .ToDictionaryAsync(x => x.CustomerId, x => x.Total, ct);

        var prior = await _db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.InvoiceDate < from)
            .GroupBy(i => i.CustomerId)
            .Select(g => new
            {
                CustomerId = g.Key,
                Total = g.Sum(x => x.BaseTotal > 0m
                    ? x.BaseTotal
                    : x.Total * (x.FxRate <= 0m ? 1m : x.FxRate) / 1m)
            })
            .ToDictionaryAsync(x => x.CustomerId, x => x.Total, ct);

        var receipts = await _db.Vouchers.AsNoTracking()
            .Where(v => v.PartyType == "customer" && v.VoucherType == "receipt" && v.Status != "cancelled"
                        && v.VoucherDate >= from && v.VoucherDate <= to && v.PartyId != null)
            .GroupBy(v => v.PartyId)
            .Select(g => new { PartyId = g.Key, Amount = g.Sum(x => x.Amount * (x.FxRate <= 0m ? 1m : x.FxRate) / 1m) })
            .ToDictionaryAsync(x => x.PartyId ?? 0, x => x.Amount, ct);

        var priorReceipts = await _db.Vouchers.AsNoTracking()
            .Where(v => v.PartyType == "customer" && v.VoucherType == "receipt" && v.Status != "cancelled"
                        && v.VoucherDate < from && v.PartyId != null)
            .GroupBy(v => v.PartyId)
            .Select(g => new { PartyId = g.Key, Amount = g.Sum(x => x.Amount * (x.FxRate <= 0m ? 1m : x.FxRate) / 1m) })
            .ToDictionaryAsync(x => x.PartyId ?? 0, x => x.Amount, ct);

        // الإشعار الدائن مالهوش عملة: بياخد سعر صرف فاتورته (join مع الفواتير).
        // طريقة الدوال مش query syntax: `from` و`to` أسماء بارامترات هنا، وجوّه query expression
        // الكلمة `from` محجوزة (CS1525).
        var credits = await _db.CreditNotes.AsNoTracking()
            .Join(_db.Invoices.AsNoTracking(), n => n.InvoiceId, i => i.Id, (n, i) => new { n, i })
            .Where(x => x.n.Status != "cancelled" && x.n.IssueDate >= from && x.n.IssueDate <= to)
            .GroupBy(x => x.n.CustomerId)
            .Select(g => new
            {
                CustomerId = g.Key,
                Total = g.Sum(x => x.n.Total * (x.i.FxRate <= 0m ? 1m : x.i.FxRate) / 1m)
            })
            .ToDictionaryAsync(x => x.CustomerId, x => x.Total, ct);

        var priorCredits = await _db.CreditNotes.AsNoTracking()
            .Join(_db.Invoices.AsNoTracking(), n => n.InvoiceId, i => i.Id, (n, i) => new { n, i })
            .Where(x => x.n.Status != "cancelled" && x.n.IssueDate < from)
            .GroupBy(x => x.n.CustomerId)
            .Select(g => new
            {
                CustomerId = g.Key,
                Total = g.Sum(x => x.n.Total * (x.i.FxRate <= 0m ? 1m : x.i.FxRate) / 1m)
            })
            .ToDictionaryAsync(x => x.CustomerId, x => x.Total, ct);

        var rows = new List<IReadOnlyList<string>>();
        decimal totalOpening = 0m, totalInvoiced = 0m, totalPaid = 0m, totalReturned = 0m, totalClosing = 0m;
        foreach (var customer in customers)
        {
            var opening = customer.OpeningBalance
                          + (prior.TryGetValue(customer.Id, out var p) ? p : 0m)
                          - (priorReceipts.TryGetValue(customer.Id, out var pr) ? pr : 0m)
                          - (priorCredits.TryGetValue(customer.Id, out var pc) ? pc : 0m);
            var invoiced = invoices.TryGetValue(customer.Id, out var inv) ? inv : 0m;
            var paid = receipts.TryGetValue(customer.Id, out var rc) ? rc : 0m;
            var returned = credits.TryGetValue(customer.Id, out var cr) ? cr : 0m;
            var closing = opening + invoiced - paid - returned;
            if (opening == 0m && invoiced == 0m && paid == 0m && returned == 0m && closing == 0m) continue;

            totalOpening += opening;
            totalInvoiced += invoiced;
            totalPaid += paid;
            totalReturned += returned;
            totalClosing += closing;
            rows.Add(new[]
            {
                customer.Code, customer.Name, string.IsNullOrWhiteSpace(customer.Phone) ? "—" : customer.Phone!,
                Money(opening), Money(invoiced), Money(paid), Money(returned), Money(closing)
            });
        }

        return new[]
        {
            Section("كشف حساب مختصر لكل عميل",
                new[] { ("الكود", 0.9f, false), ("العميل", 2.2f, false), ("الهاتف", 1.2f, false), ("رصيد سابق", 1.1f, true), ("فواتير الفترة", 1.2f, true), ("تحصيلات", 1.1f, true), ("مرتجعات", 1f, true), ("الرصيد", 1.2f, true) },
                rows.OrderByDescending(r => decimal.Parse(r[7].Replace(",", string.Empty), Culture)).ToList(),
                $"{Count(rows.Count)} عميل", $"مديونية آخر الفترة {Money(totalClosing)}",
                $"فواتير {Money(totalInvoiced)} — تحصيل {Money(totalPaid)} — مرتجع {Money(totalReturned)}")
        };
    }

    private async Task<IReadOnlyList<ExportSection>> QualityAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var report = await _analytics.QualityAsync(from, to, ct);
        var issues = report.Issues.Select(i => (IReadOnlyList<string>)new[]
        {
            Date(i.Date), i.Customer, i.Design, i.IssueType, i.Qty.ToString("N0", Culture), Money(i.Cost), i.Reason
        }).ToList();
        var customers = report.Customers.Select(c => (IReadOnlyList<string>)new[]
        {
            c.Customer, Count(c.Issues), c.Qty.ToString("N0", Culture), Money(c.Cost), Money(c.Invoiced),
            Money(c.Returned), Pct(c.ReturnRate)
        }).ToList();

        return new[]
        {
            Section("المشاكل والمرتجعات",
                new[] { ("التاريخ", 1f, false), ("العميل", 1.8f, false), ("التصميم", 1.6f, false), ("النوع", 1.2f, false), ("الكمية", 0.8f, true), ("التكلفة", 1f, true), ("السبب", 2f, false) },
                issues,
                $"{Count(report.TotalIssues)} مشكلة", $"{Count(report.TotalQty)} قطعة", $"التكلفة {Money(report.TotalCost)}"),
            Section("الجودة لكل عميل",
                new[] { ("العميل", 2.2f, false), ("مشاكل", 0.8f, true), ("قطع", 0.8f, true), ("تكلفة", 1.1f, true), ("مفوتر", 1.2f, true), ("مرتجع", 1.1f, true), ("نسبة المرتجع", 1f, true) },
                customers,
                $"المعدل {report.DefectsPer1000.ToString("0.00", Culture)} لكل 1000 قطعة")
        };
    }

    private async Task<IReadOnlyList<ExportSection>> ProductionAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        // «from» كلمة محجوزة جوه صيغة الاستعلام، فبنستخدم أسماء محلية.
        var start = from;
        var end = to;
        var byStage = await (
            from l in _db.ProductionLogs.AsNoTracking()
            join s in _db.ProductionStages.AsNoTracking() on l.StageId equals (int?)s.Id into stages
            from s in stages.DefaultIfEmpty()
            where l.WorkDate >= start && l.WorkDate <= end
            group l by new { Stage = s == null ? null : s.Name } into g
            select new
            {
                Stage = g.Key.Stage,
                Good = g.Sum(x => x.QtyGood),
                Defect = g.Sum(x => x.QtyDefect),
                Rework = g.Sum(x => x.QtyRework),
                Wage = g.Sum(x => x.Wage),
                Records = g.Count()
            }).ToListAsync(ct);

        var stageRows = byStage
            .Select(r =>
            {
                var total = r.Good + r.Defect;
                var defectPct = total > 0 ? Math.Round((decimal)r.Defect / total * 100m, 1) : 0m;
                return (IReadOnlyList<string>)new[]
                {
                    r.Stage ?? "بدون مرحلة", Count(r.Good), Count(r.Defect), Count(r.Rework),
                    r.Records.ToString("N0", Culture), defectPct.ToString("0.0", Culture) + "٪", Money(r.Wage)
                };
            })
            .OrderByDescending(r => r[1])
            .ToList();

        var orders = await _db.ProductionOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && o.OrderDate >= from && o.OrderDate <= to)
            .GroupBy(o => o.Status)
            .Select(g => new
            {
                Status = g.Key,
                Orders = g.Count(),
                Qty = g.Sum(x => x.Qty),
                Delivered = g.Sum(x => x.DeliveredQty)
            })
            .ToListAsync(ct);

        var statusRows = orders.Select(o => (IReadOnlyList<string>)new[]
        {
            o.Status, Count(o.Orders), Count(o.Qty), Count(o.Delivered),
            o.Qty > 0 ? Math.Round((decimal)o.Delivered / o.Qty * 100m, 1).ToString("0.0", Culture) + "٪" : "0٪"
        }).OrderByDescending(r => r[2]).ToList();

        return new[]
        {
            Section("الإنتاج لكل مرحلة",
                new[] { ("المرحلة", 1.8f, false), ("سليم", 1f, true), ("تالف", 0.9f, true), ("إعادة تشغيل", 1f, true), ("سجلات", 0.9f, true), ("نسبة التالف", 1f, true), ("أجر", 1.1f, true) },
                stageRows,
                $"إجمالي سليم {Count(byStage.Sum(r => r.Good))}", $"إجمالي تالف {Count(byStage.Sum(r => r.Defect))}"),
            Section("أوامر الإنتاج حسب الحالة",
                new[] { ("الحالة", 1.6f, false), ("أوامر", 0.9f, true), ("مطلوب", 1f, true), ("مسلّم", 1f, true), ("نسبة التسليم", 1.1f, true) },
                statusRows,
                $"{Count(orders.Sum(o => o.Orders))} أمر في الفترة")
        };
    }

    private async Task<IReadOnlyList<ExportSection>> CostAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var report = await _analytics.ProfitabilityAsync(from, to, ct);
        var rows = report.Rows
            .OrderByDescending(r => r.Cost)
            .Take(500)
            .Select(r => (IReadOnlyList<string>)new[]
            {
                r.OrderNumber, r.Customer, r.Qty.ToString("N0", Culture), Money(r.Materials), Money(r.Labor),
                Money(r.Waste),
                r.CostBasis == "unrecorded" ? "غير مسجّلة" : Money(r.Cost),
                r.CostBasis == "unrecorded" ? "—" : Money(r.CostPerPiece),
                Money(r.Revenue), Money(r.Profit),
                r.CostBasis == "unrecorded" ? "—" : Pct(r.MarginPct)
            }).ToList();

        return new[]
        {
            Section("تكلفة التشغيل لكل أمر",
                new[] { ("الأمر", 1.2f, false), ("العميل", 1.8f, false), ("الكمية", 0.8f, true), ("خامات", 1f, true), ("عمالة", 1f, true), ("هالك", 0.9f, true), ("التكلفة", 1f, true), ("تكلفة القطعة", 1.1f, true), ("الإيراد", 1.1f, true), ("الربح", 1f, true), ("النسبة", 0.8f, true) },
                rows,
                $"إجمالي التكلفة {Money(report.Cost)} على {Count(report.Rows.Count)} أمر",
                $"تكلفة القطعة للمتوسط {(report.Rows.Sum(r => r.Qty) > 0 ? Money(report.Cost / Math.Max(1, report.Rows.Sum(r => r.Qty))) : "0")}")
        };
    }

    private async Task<IReadOnlyList<ExportSection>> ProductivityAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var report = await _analytics.ProductivityAsync(from, to, ct);
        var stages = report.Stages.Select(s => (IReadOnlyList<string>)new[]
        {
            s.Stage, s.Qty.ToString("N0", Culture), s.Defect.ToString("N0", Culture),
            s.PerDay.ToString("0.0", Culture), s.PrevPerDay.ToString("0.0", Culture), Pct(s.DeltaPct)
        }).ToList();
        var workers = report.Workers.Select(w => (IReadOnlyList<string>)new[]
        {
            w.Worker, w.Qty.ToString("N0", Culture), w.Defect.ToString("N0", Culture), w.Days.ToString("N0", Culture),
            w.PerDay.ToString("0.0", Culture), Money(w.Wage)
        }).ToList();

        return new[]
        {
            Section("إنتاجية المراحل",
                new[] { ("المرحلة", 2f, false), ("سليم", 1f, true), ("هالك", 1f, true), ("قطعة/يوم", 1.2f, true), ("السابقة", 1.2f, true), ("الفرق", 1f, true) },
                stages,
                $"الورشة {report.TotalPerDay:0.0} قطعة/يوم", $"الفترة السابقة {report.PreviousPerDay:0.0}"),
            Section("إنتاجية العمال",
                new[] { ("العامل", 2f, false), ("سليم", 1f, true), ("هالك", 0.9f, true), ("أيام عمل", 1f, true), ("قطعة/يوم", 1.1f, true), ("أجر", 1.1f, true) },
                workers,
                $"{Count(report.Workers.Count)} عامل")
        };
    }

    private async Task<IReadOnlyList<ExportSection>> WasteAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var report = await _analytics.WasteAsync(from, to, ct);
        var reasons = report.Reasons.Select(r => (IReadOnlyList<string>)new[]
        {
            r.Reason, r.Stage, r.Qty.ToString("N0", Culture), Money(r.Value), Pct(r.Share)
        }).ToList();
        var stages = report.Stages.Select(s => (IReadOnlyList<string>)new[]
        {
            s.Stage, s.Qty.ToString("N0", Culture), Money(s.Value)
        }).ToList();

        return new[]
        {
            Section("أسباب الهالك مرتبة",
                new[] { ("السبب", 2.2f, false), ("المرحلة", 1.4f, false), ("الكمية", 0.9f, true), ("القيمة", 1.2f, true), ("النسبة", 0.9f, true) },
                reasons,
                $"الكمية {Count(report.TotalQty)}", $"القيمة {Money(report.TotalValue)}"),
            Section("الهالك لكل مرحلة",
                new[] { ("المرحلة", 2f, false), ("الكمية", 1f, true), ("القيمة", 1.2f, true) },
                stages,
                $"الإجمالي {Money(report.TotalValue)}")
        };
    }

    private async Task<IReadOnlyList<ExportSection>> StockAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var start = LocalDayRange.StartUtc(from);
        var end = LocalDayRange.EndUtcInclusive(to);
        // الفهرس بيوصف التقرير «لكل صنف ومخزن»، وقبل كده كان بيتجمّع على الصنف بس فالمخزن ماكانش بيظهر.
        var movements = await _db.StockMovements.AsNoTracking()
            .Where(m => m.CreatedAt >= start && m.CreatedAt <= end)
            .GroupBy(m => new { m.ItemId, m.WarehouseId })
            .Select(g => new
            {
                g.Key.ItemId,
                g.Key.WarehouseId,
                InQty = g.Sum(x => x.MovementType == "in" ? x.Qty : 0m),
                OutQty = g.Sum(x => x.MovementType == "out" ? x.Qty : 0m),
                Value = g.Sum(x => x.TotalCost),
                Count = g.Count()
            })
            .ToListAsync(ct);

        var items = await _db.Items.AsNoTracking().ToDictionaryAsync(i => i.Id, i => i.Name, ct);
        var warehouses = await _db.Warehouses.AsNoTracking().ToDictionaryAsync(w => w.Id, w => w.NameAr, ct);

        var rows = movements
            .Select(g => (IReadOnlyList<string>)new[]
            {
                items.TryGetValue(g.ItemId, out var name) ? name : $"صنف #{g.ItemId}",
                warehouses.TryGetValue(g.WarehouseId, out var warehouse) ? warehouse : $"مخزن #{g.WarehouseId}",
                Qty(g.InQty), Qty(g.OutQty), Qty(g.InQty - g.OutQty), Money(g.Value), g.Count.ToString("N0", Culture)
            })
            .OrderByDescending(r => r[5])
            .ToList();

        return new[]
        {
            Section("حركة المخزون لكل صنف ومخزن",
                new[] { ("الصنف", 2.2f, false), ("المخزن", 1.6f, false), ("وارد", 1f, true), ("منصرف", 1f, true), ("الصافي", 1f, true), ("القيمة", 1.2f, true), ("حركات", 0.8f, true) },
                rows,
                $"{Count(movements.Sum(m => m.Count))} حركة في الفترة",
                $"الوارد {Qty(movements.Sum(m => m.InQty))} — المنصرف {Qty(movements.Sum(m => m.OutQty))}",
                $"القيمة {Money(movements.Sum(m => m.Value))}")
        };
    }

    private async Task<IReadOnlyList<ExportSection>> IdleAsync(CancellationToken ct)
    {
        var report = await _analytics.IdleStockAsync(ct);
        var rows = report.Idle90.Concat(report.Idle60).Select(r => (IReadOnlyList<string>)new[]
        {
            r.Sku, r.Name, Qty(r.Qty), Money(r.UnitCost), Money(r.Value), r.LastMovement,
            r.DaysIdle >= 999 ? "—" : r.DaysIdle.ToString("N0", Culture)
        }).ToList();
        var fast = report.Fast.Select(r => (IReadOnlyList<string>)new[]
        {
            r.Sku, r.Name, Qty(r.QtyOut), Money(r.Value), r.Movements.ToString("N0", Culture)
        }).ToList();

        return new[]
        {
            Section("المخزون الراكد",
                new[] { ("الكود", 1f, false), ("الصنف", 2.4f, false), ("الرصيد", 1f, true), ("تكلفة الوحدة", 1.1f, true), ("القيمة", 1.2f, true), ("آخر حركة", 1.2f, false), ("أيام", 0.9f, true) },
                rows,
                $"القيمة المحبوسة {Money(report.IdleValue)}",
                $"راكد 60 يوم {Count(report.Idle60.Count)} صنف — راكد 90 يوم {Count(report.Idle90.Count)} صنف"),
            Section("أسرع الأصناف حركة (30 يوم)",
                new[] { ("الكود", 1f, false), ("الصنف", 2.4f, false), ("منصرف", 1.1f, true), ("القيمة", 1.2f, true), ("حركات", 0.9f, true) },
                fast,
                $"آخر 30 يوم")
        };
    }

    /// <summary>أعمار المخزون والتغطية: كام يوم من غير صرف، وقيمة الراكد، وتغطية الأصناف تحت الحد الأدنى.</summary>
    private async Task<IReadOnlyList<ExportSection>> StockAgingAsync(CancellationToken ct)
    {
        var today = _clock.Today;
        var balances = await _db.StockBalances.AsNoTracking()
            .GroupBy(b => b.ItemId)
            .Select(g => new { ItemId = g.Key, Qty = g.Sum(x => x.Qty) })
            .ToDictionaryAsync(x => x.ItemId, x => x.Qty, ct);
        var lastIssue = await _db.StockMovements.AsNoTracking()
            .Where(m => m.MovementType == "out")
            .GroupBy(m => m.ItemId)
            .Select(g => new { ItemId = g.Key, Last = g.Max(x => x.CreatedAt) })
            .ToDictionaryAsync(x => x.ItemId, x => x.Last, ct);
        var since30 = LocalDayRange.StartUtc(today.AddDays(-30));
        var last30 = await _db.StockMovements.AsNoTracking()
            .Where(m => m.MovementType == "out" && m.CreatedAt >= since30)
            .GroupBy(m => m.ItemId)
            .Select(g => new { ItemId = g.Key, Qty = g.Sum(x => x.Qty) })
            .ToDictionaryAsync(x => x.ItemId, x => x.Qty, ct);
        var items = await _db.Items.AsNoTracking()
            .Where(i => !i.IsDeleted)
            .Select(i => new { i.Id, i.Sku, i.Name, i.AvgCost, i.MinQty })
            .ToListAsync(ct);

        var rows = new List<(IReadOnlyList<string> Row, decimal Value)>();
        decimal totalValue = 0m, idleValue = 0m;
        foreach (var item in items)
        {
            var qty = balances.TryGetValue(item.Id, out var balance) ? balance : 0m;
            if (qty <= 0m) continue;
            var value = RoundingPolicy.Money(qty * item.AvgCost);
            totalValue += value;
            var days = lastIssue.TryGetValue(item.Id, out var last)
                ? today.DayNumber - DateOnly.FromDateTime(last).DayNumber
                : 999;
            if (days >= 60) idleValue += value;
            var monthly = last30.TryGetValue(item.Id, out var moved) ? moved : 0m;
            var coverage = monthly > 0m ? Math.Round(qty / (monthly / 30m), 0) : 999m;
            var belowMin = item.MinQty > 0m && qty < item.MinQty;

            rows.Add(((IReadOnlyList<string>)new[]
            {
                item.Sku, item.Name, Qty(qty), Money(item.AvgCost), Money(value),
                days >= 999 ? "مفيش صرف" : days.ToString("N0", Culture),
                coverage >= 999 ? "—" : coverage.ToString("N0", Culture),
                belowMin ? "تحت الحد" : "طبيعي"
            }, value));
        }

        return new[]
        {
            Section("أعمار المخزون والتغطية",
                new[] { ("الكود", 1f, false), ("الصنف", 2.2f, false), ("الرصيد", 1f, true), ("تكلفة الوحدة", 1.1f, true), ("القيمة", 1.2f, true), ("أيام من غير صرف", 1.2f, true), ("تغطية أيام", 1f, true), ("الحالة", 1f, false) },
                rows.OrderByDescending(r => r.Value).Select(r => r.Row).ToList(),
                $"قيمة المخزون {Money(totalValue)}", $"الراكد (60 يوم+) {Money(idleValue)}",
                $"أصناف تحت الحد الأدنى {Count(rows.Count(r => r.Row[7] == "تحت الحد"))}")
        };
    }

    private async Task<IReadOnlyList<ExportSection>> PurchasesAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var orders = await _db.PurchaseOrders.AsNoTracking()
            .Where(p => !p.IsDeleted && p.OrderDate >= from && p.OrderDate <= to)
            .Select(p => new { p.PoNumber, p.OrderDate, p.SupplierId, p.Status, p.Total, p.ExpectedDate })
            .ToListAsync(ct);
        var suppliers = await _db.Suppliers.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Name, ct);

        var rows = orders.OrderBy(p => p.OrderDate).Select(p => (IReadOnlyList<string>)new[]
        {
            Date(p.OrderDate), p.PoNumber,
            suppliers.TryGetValue(p.SupplierId, out var name) ? name : "مورد",
            p.Status, p.ExpectedDate is { } expected ? Date(expected) : "—", Money(p.Total)
        }).ToList();

        var payables = await _db.PurchaseOrders.AsNoTracking()
            .Where(p => !p.IsDeleted)
            .GroupBy(p => p.SupplierId)
            .Select(g => new { SupplierId = g.Key, Total = g.Sum(x => x.Total), Orders = g.Count() })
            .OrderByDescending(x => x.Total)
            .ToListAsync(ct);

        var payableRows = payables.Select(p => (IReadOnlyList<string>)new[]
        {
            suppliers.TryGetValue(p.SupplierId, out var name) ? name : $"مورد #{p.SupplierId}",
            p.Orders.ToString("N0", Culture), Money(p.Total)
        }).ToList();

        return new[]
        {
            Section("أوامر الشراء",
                new[] { ("التاريخ", 1f, false), ("الأمر", 1.2f, false), ("المورد", 2f, false), ("الحالة", 1f, false), ("متوقع", 1f, false), ("الإجمالي", 1.2f, true) },
                rows,
                $"{Count(orders.Count)} أمر", $"الإجمالي {Money(orders.Sum(p => p.Total))}"),
            Section("مستحقات الموردين",
                new[] { ("المورد", 2.4f, false), ("أوامر", 0.9f, true), ("الإجمالي", 1.2f, true) },
                payableRows,
                $"{Count(payables.Count)} مورد", $"الإجمالي {Money(payables.Sum(p => p.Total))}")
        };
    }

    private async Task<IReadOnlyList<ExportSection>> PayrollAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        // قبل كده كان بيقارن الشهر بصيغة yyyy-MM لشهر واحد بس (أول شهر في الفترة)،
        // فلو الفترة بتعدي أكتر من شهر كان بيطلع فاضي. دلوقتي كل المسيرات اللي شهرها جوه الفترة.
        var runs = await _db.PayrollRuns.AsNoTracking()
            .Where(r => string.Compare(r.Month, "2026-01") >= 0)
            .Select(r => new { r.Id, r.Month, r.Status, r.TotalNet })
            .ToListAsync(ct);

        var fromMonth = from.ToString("yyyy-MM", Culture);
        var toMonth = to.ToString("yyyy-MM", Culture);
        var inRange = runs
            .Where(r => string.CompareOrdinal(r.Month, fromMonth) >= 0 && string.CompareOrdinal(r.Month, toMonth) <= 0)
            .ToList();
        var runIds = inRange.Select(r => r.Id).ToHashSet();
        var monthById = inRange.ToDictionary(r => r.Id, r => r.Month);

        var lines = await _db.PayrollLines.AsNoTracking()
            .Where(l => runIds.Contains(l.PayrollRunId))
            .Select(l => new { l.PayrollRunId, l.EmployeeId, l.GrossAmount, l.NetPay, l.IncomeTaxAmount, l.SocialInsuranceEmployee })
            .ToListAsync(ct);
        var employees = await _db.Employees.AsNoTracking().ToDictionaryAsync(e => e.Id, e => e.FullName, ct);

        var rows = lines.Select(l => (IReadOnlyList<string>)new[]
        {
            monthById.TryGetValue(l.PayrollRunId, out var month) ? month : "—",
            employees.TryGetValue(l.EmployeeId, out var name) ? name : $"موظف #{l.EmployeeId}",
            Money(l.GrossAmount), Money(l.IncomeTaxAmount), Money(l.SocialInsuranceEmployee), Money(l.NetPay)
        }).OrderBy(r => r[0]).ThenBy(r => r[1]).ToList();

        return new[]
        {
            Section("الأجور والمستحقات",
                new[] { ("الشهر", 1f, false), ("الموظف", 2.4f, false), ("الإجمالي", 1.2f, true), ("ضريبة", 1f, true), ("تأمينات", 1f, true), ("الصافي", 1.2f, true) },
                rows,
                $"{Count(lines.Count)} سطر على {Count(inRange.Count)} مسير",
                $"الصافي {Money(inRange.Sum(r => r.TotalNet))}",
                inRange.Count == 0 ? "لا توجد مسيرات أجور في الفترة" : string.Empty)
        };
    }

    /// <summary>ميزان المراجعة من القيود المرحّلة بس (نفس قاعدة شاشة الحسابات)، مجمّع في SQL.</summary>
    private async Task<TrialBalance> TrialBalanceCoreAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var start = from;
        var end = to;
        var raw = await (
            from line in _db.JournalLines.AsNoTracking()
            join entry in _db.JournalEntries.AsNoTracking() on line.JournalEntryId equals entry.Id
            join account in _db.Accounts.AsNoTracking() on line.AccountId equals account.Id
            where entry.IsPosted && entry.EntryDate <= end && !account.IsHeader
            group new { entry.EntryDate, line.Debit, line.Credit }
                by new { account.Code, account.Name, account.AccountType } into g
            select new
            {
                g.Key.Code,
                g.Key.Name,
                g.Key.AccountType,
                Opening = g.Sum(x => x.EntryDate < start ? x.Debit - x.Credit : 0m),
                Debit = g.Sum(x => x.EntryDate >= start ? x.Debit : 0m),
                Credit = g.Sum(x => x.EntryDate >= start ? x.Credit : 0m)
            }).ToListAsync(ct);

        return LedgerStatements.BuildTrialBalance(raw.Select(r =>
            new TrialAccountBalance(r.Code, r.Name, r.AccountType, r.Opening, r.Debit, r.Credit)));
    }

    private async Task<IReadOnlyList<ExportSection>> TrialAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var balance = await TrialBalanceCoreAsync(from, to, ct);
        var rows = balance.Lines.Select(l => (IReadOnlyList<string>)new[]
        {
            l.Code, l.Name, Money(l.Opening), Money(l.Debit), Money(l.Credit),
            l.Closing >= 0m ? Money(l.Closing) : "—", l.Closing < 0m ? Money(-l.Closing) : "—"
        }).ToList();

        return new[]
        {
            Section("ميزان المراجعة",
                new[] { ("الكود", 0.9f, false), ("الحساب", 2.4f, false), ("رصيد سابق", 1.1f, true), ("مدين", 1.1f, true), ("دائن", 1.1f, true), ("رصيد مدين", 1.1f, true), ("رصيد دائن", 1.1f, true) },
                rows,
                $"مدين {Money(balance.Totals.Debit)} — دائن {Money(balance.Totals.Credit)}",
                balance.Totals.IsBalanced ? "الميزان متوازن" : $"فرق {Money(balance.Totals.Difference)}")
        };
    }

    /// <summary>دفتر الأستاذ: الحساب الأكثر حركة في الفترة، سطر بسطر بالرصيد الجاري.</summary>
    private async Task<IReadOnlyList<ExportSection>> LedgerAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var start = from;
        var end = to;
        var accountId = await (
            from line in _db.JournalLines.AsNoTracking()
            join entry in _db.JournalEntries.AsNoTracking() on line.JournalEntryId equals entry.Id
            where entry.IsPosted && entry.EntryDate >= start && entry.EntryDate <= end
            group line by line.AccountId into g
            orderby g.Sum(x => x.Debit + x.Credit) descending
            select (int?)g.Key).FirstOrDefaultAsync(ct);

        if (accountId is null) return new[] { ExportSection.Empty("دفتر الأستاذ") };

        var account = await _db.Accounts.AsNoTracking()
            .Where(a => a.Id == accountId)
            .Select(a => new { a.Code, a.Name, a.NormalSide })
            .FirstOrDefaultAsync(ct);
        if (account is null) return new[] { ExportSection.Empty("دفتر الأستاذ") };

        // الرصيد الافتتاحي وإجماليات الفترة من قاعدة البيانات مباشرة: تحميل كل حركة في
        // تاريخ الحساب (٤٧٥ ألف سطر في قاعدة القياس) كان بيكلف ثانيتين لوحده.
        var opening = RoundingPolicy.Money(await (
            from line in _db.JournalLines.AsNoTracking()
            join entry in _db.JournalEntries.AsNoTracking() on line.JournalEntryId equals entry.Id
            where entry.IsPosted && line.AccountId == accountId && entry.EntryDate < start
            select (decimal?)(line.Debit - line.Credit)).SumAsync(ct) ?? 0m);

        var totals = await (
            from line in _db.JournalLines.AsNoTracking()
            join entry in _db.JournalEntries.AsNoTracking() on line.JournalEntryId equals entry.Id
            where entry.IsPosted && line.AccountId == accountId && entry.EntryDate >= start && entry.EntryDate <= end
            group line by line.AccountId into g
            select new { Debit = g.Sum(x => x.Debit), Credit = g.Sum(x => x.Credit) }).FirstOrDefaultAsync(ct);

        var totalDebit = RoundingPolicy.Money(totals?.Debit ?? 0m);
        var totalCredit = RoundingPolicy.Money(totals?.Credit ?? 0m);
        var closing = RoundingPolicy.Money(opening + totalDebit - totalCredit);

        // أول ٥٠٠ سطر بس من الفترة (اللي بتتعرض) — الباقي اتجمع فوق في SQL.
        var period = await (
            from line in _db.JournalLines.AsNoTracking()
            join entry in _db.JournalEntries.AsNoTracking() on line.JournalEntryId equals entry.Id
            where entry.IsPosted && line.AccountId == accountId && entry.EntryDate >= start && entry.EntryDate <= end
            orderby entry.EntryDate, entry.EntryNumber
            select new
            {
                entry.EntryDate,
                entry.EntryNumber,
                Description = line.Description ?? entry.Description,
                line.Debit,
                line.Credit
            }).Take(500).ToListAsync(ct);

        var statement = LedgerStatements.BuildLedger(account.Code, account.Name, account.NormalSide, from, to, opening,
            period.Select(m => new LedgerMovement(m.EntryDate, m.EntryNumber, m.Description, m.Debit, m.Credit)));

        var rows = statement.Lines.Select(l => (IReadOnlyList<string>)new[]
        {
            Date(l.Date), l.EntryNumber, string.IsNullOrWhiteSpace(l.Description) ? "—" : l.Description!,
            l.Debit == 0m ? "—" : Money(l.Debit), l.Credit == 0m ? "—" : Money(l.Credit), Money(l.Running)
        }).ToList();

        return new[]
        {
            Section($"دفتر أستاذ {account.Code} — {account.Name}",
                new[] { ("التاريخ", 1f, false), ("القيد", 1.1f, false), ("البيان", 2.4f, false), ("مدين", 1.1f, true), ("دائن", 1.1f, true), ("الرصيد", 1.2f, true) },
                rows,
                $"رصيد ما قبل الفترة {Money(opening)}",
                $"مدين {Money(totalDebit)} — دائن {Money(totalCredit)}",
                $"الرصيد الختامي {Money(closing)} ({account.NormalSide})")
        };
    }

    private async Task<IReadOnlyList<ExportSection>> IncomeAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var balance = await TrialBalanceCoreAsync(from, to, ct);
        var statement = LedgerStatements.BuildIncomeStatement(balance.Lines);

        IReadOnlyList<IReadOnlyList<string>> RowsOf(StatementSection section) =>
            section.Lines.Select(l => (IReadOnlyList<string>)new[] { l.Code, l.Name, Money(l.Amount) }).ToList();

        return new[]
        {
            Section("الإيراد", new[] { ("الكود", 0.9f, false), ("البند", 2.6f, false), ("المبلغ", 1.3f, true) },
                OrEmpty(RowsOf(statement.Revenue), 3, "لا توجد إيرادات مرحّلة في الفترة"),
                $"إجمالي الإيراد {Money(statement.RevenueTotal)}"),
            Section("تكلفة المبيعات", new[] { ("الكود", 0.9f, false), ("البند", 2.6f, false), ("المبلغ", 1.3f, true) },
                OrEmpty(RowsOf(statement.CostOfSales), 3, "لا توجد تكلفة مبيعات مرحّلة في الفترة"),
                $"إجمالي التكلفة {Money(statement.CostOfSalesTotal)}",
                $"الربح الإجمالي {Money(statement.GrossProfit)}"),
            Section("المصروفات التشغيلية", new[] { ("الكود", 0.9f, false), ("البند", 2.6f, false), ("المبلغ", 1.3f, true) },
                OrEmpty(RowsOf(statement.Expenses), 3, "لا توجد مصروفات مرحّلة في الفترة"),
                $"إجمالي المصروفات {Money(statement.ExpensesTotal)}",
                $"صافي الربح {Money(statement.NetProfit)}")
        };
    }

    private async Task<IReadOnlyList<ExportSection>> BalanceSheetAsync(DateOnly asOf, CancellationToken ct)
    {
        var balance = await TrialBalanceCoreAsync(new DateOnly(1900, 1, 1), asOf, ct);
        var statement = LedgerStatements.BuildBalanceSheet(asOf, balance.Lines);

        IReadOnlyList<IReadOnlyList<string>> RowsOf(StatementSection section) =>
            section.Lines.Select(l => (IReadOnlyList<string>)new[] { l.Code, l.Name, Money(l.Amount) }).ToList();

        return new[]
        {
            Section("الأصول", new[] { ("الكود", 0.9f, false), ("البند", 2.6f, false), ("المبلغ", 1.3f, true) },
                OrEmpty(RowsOf(statement.Assets), 3, "لا توجد أرصدة أصول"), $"إجمالي الأصول {Money(statement.TotalAssets)}"),
            Section("الخصوم", new[] { ("الكود", 0.9f, false), ("البند", 2.6f, false), ("المبلغ", 1.3f, true) },
                OrEmpty(RowsOf(statement.Liabilities), 3, "لا توجد أرصدة خصوم"), $"إجمالي الخصوم {Money(statement.Liabilities.Total)}"),
            Section("حقوق الملكية", new[] { ("الكود", 0.9f, false), ("البند", 2.6f, false), ("المبلغ", 1.3f, true) },
                OrEmpty(RowsOf(statement.Equity), 3, "لا توجد أرصدة حقوق ملكية"), $"إجمالي حقوق الملكية {Money(statement.Equity.Total)}",
                $"نتيجة النشاط {Money(statement.NetProfit)}",
                statement.IsBalanced ? "الميزانية متوازنة" : $"فرق {Money(statement.TotalAssets - statement.TotalLiabilitiesAndEquity)}")
        };
    }

    private async Task<IReadOnlyList<ExportSection>> ReceivablesAgingAsync(DateOnly asOf, CancellationToken ct)
    {
        var aging = await AgingRowsAsync(asOf, ct);
        return new[]
        {
            Section("أعمار ديون العملاء",
                new[] { ("العميل", 2.2f, false), ("جاري", 1f, true), ("1-30", 1f, true), ("31-60", 1f, true), ("61-90", 1f, true), ("أكثر من 90", 1.1f, true), ("الإجمالي", 1.2f, true) },
                aging.Rows,
                $"الإجمالي {Money(aging.Total)}", $"المتأخر {Money(aging.Overdue)}")
        };
    }

    /// <summary>الضريبة الشهرية: ضريبة المخرجات من الفواتير والمدخلات من أوامر الشراء والصافي.</summary>
    private async Task<IReadOnlyList<ExportSection>> TaxSummaryAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var sales = await _db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.InvoiceDate >= from && i.InvoiceDate <= to)
            .Select(i => new { i.InvoiceDate, i.Subtotal, i.VatAmount, i.BaseTotal, i.FxRate })
            .ToListAsync(ct);
        var purchases = await _db.PurchaseOrders.AsNoTracking()
            .Where(p => !p.IsDeleted && p.OrderDate >= from && p.OrderDate <= to)
            .Select(p => new { p.OrderDate, p.Subtotal, p.VatAmount })
            .ToListAsync(ct);

        var months = sales.Select(s => new { s.InvoiceDate.Year, s.InvoiceDate.Month })
            .Concat(purchases.Select(p => new { p.OrderDate.Year, p.OrderDate.Month }))
            .Distinct()
            .OrderBy(m => m.Year).ThenBy(m => m.Month)
            .ToList();

        var rows = months.Select(m =>
        {
            // الأساس والضريبة بالعملة الأساسية (إقرار ض.ق.م بالجنيه)؛ أوامر الشراء مالهاش عملة.
            var salesBase = sales.Where(s => s.InvoiceDate.Year == m.Year && s.InvoiceDate.Month == m.Month)
                .Sum(s => AllamErp.Domain.Calculators.MoneySums.ToBase(s.Subtotal, s.FxRate));
            var output = sales.Where(s => s.InvoiceDate.Year == m.Year && s.InvoiceDate.Month == m.Month)
                .Sum(s => AllamErp.Domain.Calculators.MoneySums.ToBase(s.VatAmount, s.FxRate));
            var purchaseBase = purchases.Where(p => p.OrderDate.Year == m.Year && p.OrderDate.Month == m.Month).Sum(p => p.Subtotal);
            var input = purchases.Where(p => p.OrderDate.Year == m.Year && p.OrderDate.Month == m.Month).Sum(p => p.VatAmount);
            var net = RoundingPolicy.Money(output - input);
            return (IReadOnlyList<string>)new[]
            {
                new DateOnly(m.Year, m.Month, 1).ToString("MM/yyyy", Culture),
                Money(salesBase), Money(output), Money(purchaseBase), Money(input), Money(net),
                net < 0m ? "رصيد دائن" : "مستحق"
            };
        }).ToList();

        var totalOutput = sales.Sum(s => AllamErp.Domain.Calculators.MoneySums.ToBase(s.VatAmount, s.FxRate));
        var totalInput = purchases.Sum(p => p.VatAmount);
        return new[]
        {
            Section("الضريبة الشهرية",
                new[] { ("الشهر", 1f, false), ("مبيعات", 1.3f, true), ("ضريبة مخرجات", 1.3f, true), ("مشتريات", 1.3f, true), ("ضريبة مدخلات", 1.3f, true), ("الصافي", 1.3f, true), ("الحالة", 1f, false) },
                rows,
                $"مخرجات {Money(totalOutput)} — مدخلات {Money(totalInput)}",
                $"الصافي المستحق {Money(RoundingPolicy.Money(totalOutput - totalInput))}")
        };
    }

    private async Task<IReadOnlyList<ExportSection>> CompareAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var period = to.DayNumber - from.DayNumber + 1;
        var previousTo = from.AddDays(-1);
        var previousFrom = previousTo.AddDays(-(period - 1));

        // المستويين في تحميل واحد: كل مستوى لوحده كان بيحمّل الفواتير من جديد.
        var levels = await _analytics.CompareLevelsAsync(from, to, previousFrom, previousTo,
            new[] { "department", "customer" }, ct);
        var departments = levels["department"];
        var customers = levels["customer"];

        IReadOnlyList<IReadOnlyList<string>> RowsOf(PeriodComparison comparison) => comparison.Rows
            .Select(r => (IReadOnlyList<string>)new[] { r.Label, Money(r.First), Money(r.Second), Money(r.Diff), Pct(r.DiffPct) })
            .ToList();

        return new[]
        {
            Section("مقارنة الفترة بالفترة اللي قبلها — الأقسام",
                new[] { ("البند", 2.4f, false), ("الفترة", 1.2f, true), ("السابقة", 1.2f, true), ("الفرق", 1.2f, true), ("النسبة", 1f, true) },
                RowsOf(departments),
                $"الفترة {Money(departments.FirstTotal)}", $"السابقة {Money(departments.SecondTotal)}"),
            Section("مقارنة الفترة بالفترة اللي قبلها — العملاء",
                new[] { ("البند", 2.4f, false), ("الفترة", 1.2f, true), ("السابقة", 1.2f, true), ("الفرق", 1.2f, true), ("النسبة", 1f, true) },
                RowsOf(customers),
                $"الفترة {Money(customers.FirstTotal)}", $"السابقة {Money(customers.SecondTotal)}")
        };
    }

    private async Task<IReadOnlyList<ExportSection>> JobsAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var start = LocalDayRange.StartUtc(from);
        var end = LocalDayRange.EndUtcInclusive(to);
        var jobs = await _db.PrintingJobs.AsNoTracking()
            .Where(j => !j.IsDeleted && j.CreatedAt >= start && j.CreatedAt <= end)
            .Select(j => new { j.JobNumber, j.DesignName, j.CustomerId, j.QtyRequired, j.QtyPrinted, j.DefectQty, j.Status, j.ActualCost })
            .ToListAsync(ct);
        var customers = await _db.Customers.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, ct);

        var rows = jobs.Select(j => (IReadOnlyList<string>)new[]
        {
            j.JobNumber, string.IsNullOrWhiteSpace(j.DesignName) ? "—" : j.DesignName!,
            customers.TryGetValue(j.CustomerId, out var name) ? name : "عميل",
            j.QtyRequired.ToString("N0", Culture), j.QtyPrinted.ToString("N0", Culture),
            j.DefectQty.ToString("N0", Culture),
            j.QtyRequired > 0 ? Math.Round((decimal)j.QtyPrinted / j.QtyRequired * 100m, 1).ToString("0.0", Culture) + "٪" : "0٪",
            j.Status, Money(j.ActualCost)
        }).ToList();

        // التكلفة الفعلية بتتكتب على أمر الطباعة عند التنفيذ؛ الأمر اللي لسه من غير تكلفة
        // كان بيظهر ٠٫٠٠ في التصدير كأن التكلفة صفر — لازم تنبيه إن الرقم مش نهائي.
        var missingCost = jobs.Count(j => j.ActualCost <= 0m);
        var summary = new List<string>
        {
            $"{Count(jobs.Count)} أمر", $"إجمالي التكلفة {Money(jobs.Sum(j => j.ActualCost))}"
        };
        if (missingCost > 0)
            summary.Add($"تنبيه: {missingCost} أمر من {jobs.Count} من غير تكلفة مسجّلة — الإجمالي ناقص.");

        return new[]
        {
            Section("أوامر الطباعة",
                new[] { ("الأمر", 1.1f, false), ("التصميم", 1.7f, false), ("العميل", 1.7f, false), ("مطلوب", 0.9f, true), ("مطبوع", 0.9f, true), ("تالف", 0.8f, true), ("نسبة التنفيذ", 1f, true), ("الحالة", 1f, false), ("التكلفة", 1.1f, true) },
                rows,
                summary.ToArray())
        };
    }
}
