using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>تقرير واحد في الفهرس: قسمه وصيغته والشاشة اللي بتفتحه.</summary>
public sealed record ReportIndexItem(string Key, string Title, string Group, string Format, string Description,
    string ScreenKey, int Records, string LastDataLabel)
{
    public string RecordsLabel => "\u202A" + Records.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + "\u202C سجل";
}

public sealed record ReportIndexGroup(string Group, IReadOnlyList<ReportIndexItem> Items);

/// <summary>تقرير مجدول محفوظ.</summary>
public sealed record ScheduledReportRow(int Id, string ReportKey, string Title, string Frequency, string Format,
    bool IsActive, string NextRunLabel, string LastRunLabel);

/// <summary>ملف تقرير اتولد — سطر «أحدث التقارير».</summary>
public sealed record ReportRunRow(int Id, string ReportKey, string Title, string Format, string PeriodLabel,
    string GeneratedLabel, string Trigger, string? FilePath);

/// <summary>
/// فهرس التقارير الكامل مقسّم (مبيعات، إنتاج، مخزون، عمالة، مالي، طباعة) بصيغة معروفة لكل تقرير،
/// والجدولة الأسبوعية/الشهرية، وسجل أحدث التقارير اللي اتولدت فعلاً.
/// </summary>
public sealed class ReportCatalogService
{
    /// <summary>الفهرس الثابت: كل تقرير بمفتاحه وقسمه وصيغته وشاشته.</summary>
    public static readonly IReadOnlyList<(string Key, string Title, string Group, string Format, string Description, string ScreenKey)> Catalog = new[]
    {
        ("sales", "المبيعات والعملاء", "مبيعات", "PDF", "فواتير الفترة وأعمار الديون لكل عميل", "Sales"),
        ("profit", "ربحية الأمر والقطعة", "مبيعات", "PDF", "إيراد ناقص خامات وعمالة وهالك، والربح ونسبته", "ReportProfitability"),
        ("statement", "كشف حساب عميل", "مبيعات", "PDF", "فواتير وتحصيلات ومرتجعات العميل ورصيده", "CustomerStatement"),
        ("quality", "الجودة والمرتجعات", "مبيعات", "PDF", "كل مشكلة ومرتجع لكل عميل وتصميم ومعدل التكرار", "ReportQuality"),
        ("production", "تقرير الإنتاج", "إنتاج", "PDF", "الكميات المنتجة والتالف لكل مرحلة وخط إنتاج", "Production"),
        ("cost", "تكلفة التشغيل", "إنتاج", "Excel", "تكلفة القطعة الواحدة لكل أمر وربحيته", "ProductionLog"),
        ("productivity", "إنتاجية الورشة", "إنتاج", "Excel", "قطعة في اليوم لكل مرحلة وعامل ومقارنة بالفترة السابقة", "ReportProductivity"),
        ("waste", "تقرير الهالك", "إنتاج", "PDF", "الكمية والقيمة والسبب لكل مرحلة وترتيب أسباب الخسارة", "ReportWaste"),
        ("stock", "حركة المخزون", "مخزون", "Excel", "الوارد والمنصرف والرصيد لكل صنف ومخزن", "Items"),
        ("idle", "المخزون الراكد", "مخزون", "Excel", "أصناف بلا حركة 60 أو 90 يوم وقيمتها وأسرع الأصناف حركة", "ReportIdleStock"),
        ("aging", "أعمار المخزون والتغطية", "مخزون", "Excel", "كام يوم بقال كل صنف من غير صرف، وقيمة الراكد، وأصناف تحت الحد الأدنى بكم يوم تغطية", "ReportStockAging"),
        ("purchases", "المشتريات والموردين", "مخزون", "PDF", "أوامر الشراء والمستحقات لكل مورد", "Purchases"),
        ("payroll", "الأجور والمستحقات", "عمالة", "Excel", "أجور الفترة ومستحقات العمال", "Payroll"),
        ("trial", "ميزان المراجعة", "مالي", "Excel", "أرصدة افتتاحية وختامية لكل حساب مدين ودائن حتى تاريخ الإقفال", "Accounting"),
        ("ledger", "دفتر الأستاذ", "مالي", "Excel", "حركة حساب واحد بالتفصيل والرصيد الجاري بعد كل قيد", "Accounting"),
        ("income", "قائمة الدخل", "مالي", "Excel", "الإيراد والتكلفة والمصروف وصافي الربح بأقسامه", "Accounting"),
        ("balance-sheet", "الميزانية العمومية", "مالي", "Excel", "الأصول والخصوم وحقوق الملكية في تاريخ محدد", "Accounting"),
        ("receivables-aging", "أعمار الديون", "مالي", "Excel", "مستحقات العملاء موزّعة على فترات التقادم", "Accounting"),
        ("tax-summary", "الضريبة الشهرية", "مالي", "Excel", "ضريبة المخرجات والمدخلات والصافي لكل شهر", "Accounting"),
        ("compare", "مقارنة الفترات", "مالي", "Excel", "فترتين على نفس البنود بالفرق والنسبة", "ReportComparison"),
        ("jobs", "أوامر الطباعة", "طباعة", "PDF", "أوامر السلك سكرين وحالتها وتكلفتها", "Silk"),
        // التقارير التحليلية (القسم ٩) كانت موجودة كشاشات ومش في الفهرس خالص،
        // فماكانتش بتتصدّر ولا بتتجدول ولا بتظهر في «التقارير».
        ("owner", "لوحة المالك", "مالي", "PDF", "أرقام الشهر مقابل الشهر اللي فات والأوامر المتأخرة والتنبيهات", "OwnerDashboard"),
        ("cash", "توقع الكاش", "مالي", "Excel", "التحصيلات والمستحقات والأجور والإيجار والضرائب لأربع أسابيع والرصيد المتوقع", "ReportCashForecast"),
        ("supplierAging", "أعمار ديون الموردين", "مخزون", "Excel", "مستحقات كل مورد بالشرائح وخطة سداد أسبوعية", "ReportSupplierAging"),
        ("orderCost", "التكلفة الفعلية للقطعة", "إنتاج", "Excel", "خامات وعمالة وطباعة وهالك لكل أمر مقابل التقدير والهامش", "ReportOrderActualCost"),
        ("onTime", "الالتزام بالتسليم", "إنتاج", "PDF", "نسبة التسليم في الوقت لكل شهر وقسم وأسباب التأخير", "ReportOnTimeDelivery"),
        ("materialUse", "استهلاك الخامات", "إنتاج", "Excel", "الخامات المصروفة لكل أمر ولكل خامة وقيمتها", "ReportMaterialUse"),
        ("plan", "الخطط مقابل التنفيذ", "إنتاج", "Excel", "المخطط والفعلي لكل مرحلة ونسبة الالتزام", "ReportPlanVsActual"),
        ("departments", "أداء الأقسام", "إنتاج", "Excel", "أوامر وكلفة وهالك وكفاءة وإيراد وهامش لكل قسم جنب بعض", "ReportDepartments"),
        ("topItems", "الأصناف الأكثر ربحًا", "مبيعات", "Excel", "الإيراد والتكلفة والربح والهامش لكل صنف", "ReportTopItems"),
        ("lostSales", "فقد المبيعات", "مبيعات", "Excel", "أسباب ضياع البيع وقيمتها لكل نوع", "ReportLostSales"),
        ("purchaseUse", "الشراء مقابل الاستهلاك", "مخزون", "Excel", "المشتريات والمستهلك والفرق لكل صنف والتسريب المحتمل", "ReportPurchaseUse"),
        ("yearOverYear", "سنة بسنة", "مبيعات", "Excel", "الشهر ده مقابل نفس الشهر من السنة اللي فاتت والاتجاه الشهري", "ReportYearOverYear"),
        ("dailyOps", "مؤشرات الورشة اليومية", "إنتاج", "PDF", "الداخل والخارج والعمال الحاضرين والمتأخر ومبيعات اليوم", "ReportDailyOps"),
        // التقرير الإداري الشهري كان شاشة لوحدها وبيولّد PDF بنفسه، فماكانش في الفهرس
        // ولا بيتصدّر من التصدير الموحد ولا بيتجدول. بقى زي باقي التقارير بنفس المفتاح.
        ("management", "التقرير الإداري الشهري", "مالي", "PDF", "ملخص الشهر: المبيعات والتحصيل والربح والإنتاج والهالك والمخزون والرواتب وأداء الأقسام والالتزام بالتسليم", "ReportManagement")
    };

    private readonly IInsightsDbContext _db;
    private readonly IClock _clock;
    private readonly ICurrentUser _user;

    public ReportCatalogService(IInsightsDbContext db, IClock clock, ICurrentUser user)
    {
        _db = db;
        _clock = clock;
        _user = user;
    }

    public async Task<IReadOnlyList<ReportIndexGroup>> LoadIndexAsync(CancellationToken cancellationToken = default)
    {
        var counts = await CountsAsync(cancellationToken);
        var items = Catalog.Select(entry => new ReportIndexItem(entry.Key, entry.Title, entry.Group, entry.Format,
            entry.Description, entry.ScreenKey,
            counts.TryGetValue(entry.Key, out var count) ? count.Value : 0,
            counts.TryGetValue(entry.Key, out var last) ? last.Label : "لا توجد بيانات بعد")).ToList();

        return items
            .GroupBy(i => i.Group)
            .Select(g => new ReportIndexGroup(g.Key, g.OrderBy(i => i.Title).ToList()))
            .OrderBy(g => Array.IndexOf(new[] { "مبيعات", "إنتاج", "مخزون", "عمالة", "مالي", "طباعة" }, g.Group))
            .ToList();
    }

    private async Task<Dictionary<string, (int Value, string Label)>> CountsAsync(CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, (int, string)>(StringComparer.Ordinal);

        var invoices = await _db.Invoices.ActiveInvoices().CountAsync(cancellationToken);
        var lastInvoice = await _db.Invoices.ActiveInvoices()
            .OrderByDescending(i => i.InvoiceDate).Select(i => (DateOnly?)i.InvoiceDate)
            .FirstOrDefaultAsync(cancellationToken);
        result["sales"] = (invoices, LastLabel(lastInvoice));
        result["statement"] = (await _db.Customers.CountAsync(c => !c.IsDeleted, cancellationToken), "لكل عميل");

        var orders = await _db.ProductionOrders.Where(o => !o.IsDeleted).CountAsync(cancellationToken);
        var lastOrder = await _db.ProductionOrders.Where(o => !o.IsDeleted)
            .OrderByDescending(o => o.OrderDate).Select(o => (DateOnly?)o.OrderDate)
            .FirstOrDefaultAsync(cancellationToken);
        result["production"] = (orders, LastLabel(lastOrder));
        result["profit"] = (orders, LastLabel(lastOrder));

        var logs = await _db.ProductionLogs.CountAsync(cancellationToken);
        var lastLog = await _db.ProductionLogs.OrderByDescending(l => l.WorkDate)
            .Select(l => (DateOnly?)l.WorkDate).FirstOrDefaultAsync(cancellationToken);
        result["cost"] = (logs, LastLabel(lastLog));
        result["productivity"] = (logs, LastLabel(lastLog));

        var waste = await _db.WasteLogs.CountAsync(cancellationToken);
        var lastWaste = await _db.WasteLogs.OrderByDescending(w => w.WorkDate)
            .Select(w => (DateOnly?)w.WorkDate).FirstOrDefaultAsync(cancellationToken);
        result["waste"] = (waste, LastLabel(lastWaste));

        var movements = await _db.StockMovements.CountAsync(cancellationToken);
        var lastMovement = await _db.StockMovements.OrderByDescending(m => m.CreatedAt)
            .Select(m => (DateTime?)m.CreatedAt).FirstOrDefaultAsync(cancellationToken);
        var movementLabel = lastMovement is { } moved
            ? "آخر حركة " + moved.ToString("dd/MM/yyyy")
            : "لا توجد بيانات بعد";
        result["stock"] = (movements, movementLabel);
        result["idle"] = (await _db.Items.CountAsync(i => !i.IsDeleted, cancellationToken), movementLabel);

        var purchases = await _db.PurchaseOrders.Where(p => !p.IsDeleted).CountAsync(cancellationToken);
        var lastPurchase = await _db.PurchaseOrders.Where(p => !p.IsDeleted)
            .OrderByDescending(p => p.OrderDate).Select(p => (DateOnly?)p.OrderDate)
            .FirstOrDefaultAsync(cancellationToken);
        result["purchases"] = (purchases, LastLabel(lastPurchase));

        var payroll = await _db.PayrollRuns.CountAsync(cancellationToken);
        result["payroll"] = (payroll, payroll > 0 ? "آخر مسير مسجّل" : "لا توجد بيانات بعد");

        var entries = await _db.JournalEntries.CountAsync(cancellationToken);
        var lastEntry = await _db.JournalEntries.OrderByDescending(j => j.EntryDate)
            .Select(j => (DateOnly?)j.EntryDate).FirstOrDefaultAsync(cancellationToken);
        result["trial"] = (entries, LastLabel(lastEntry));
        result["compare"] = (invoices, LastLabel(lastInvoice));

        var quotes = await _db.Quotes.CountAsync(cancellationToken);
        var jobs = await _db.PrintingJobs.Where(j => !j.IsDeleted).CountAsync(cancellationToken);
        var lastJob = await _db.PrintingJobs.Where(j => !j.IsDeleted).OrderByDescending(j => j.CreatedAt)
            .Select(j => (DateTime?)j.CreatedAt).FirstOrDefaultAsync(cancellationToken);
        result["jobs"] = (jobs, lastJob is { } created ? "آخر أمر " + created.ToString("dd/MM/yyyy") : "لا توجد بيانات بعد");

        var quality = await _db.PrintingQualityIssues.CountAsync(cancellationToken);
        result["quality"] = (quality, quality > 0 ? "مشاكل مسجّلة" : "لا توجد بيانات بعد");

        // التقارير التحليلية: العدد من نفس الجداول اللي بتحسب منها.
        result["owner"] = (invoices, LastLabel(lastInvoice));
        result["cash"] = (invoices, LastLabel(lastInvoice));
        result["supplierAging"] = (purchases, LastLabel(lastPurchase));
        result["orderCost"] = (orders, LastLabel(lastOrder));
        result["onTime"] = (orders, LastLabel(lastOrder));
        result["materialUse"] = (await _db.MaterialIssues.CountAsync(cancellationToken), "أوامر صرف");
        result["plan"] = (logs, LastLabel(lastLog));
        result["departments"] = (orders, LastLabel(lastOrder));
        result["topItems"] = (invoices, LastLabel(lastInvoice));
        result["lostSales"] = (quotes, quotes > 0 ? "عروض أسعار" : "لا توجد بيانات بعد");
        result["purchaseUse"] = (movements, movementLabel);
        result["yearOverYear"] = (invoices, LastLabel(lastInvoice));
        result["dailyOps"] = (logs, LastLabel(lastLog));
        result["management"] = (invoices, LastLabel(lastInvoice));

        return result;
    }

    private static string LastLabel(DateOnly? date) =>
        date is { } value ? "آخر بيانات " + value.ToString("dd/MM/yyyy") : "لا توجد بيانات بعد";

    public async Task<IReadOnlyList<ScheduledReportRow>> LoadSchedulesAsync(CancellationToken cancellationToken = default)
    {
        var rows = await _db.ScheduledReports.OrderBy(s => s.NextRunAt).ToListAsync(cancellationToken);
        return rows.Select(s => new ScheduledReportRow(s.Id, s.ReportKey, s.Title, FrequencyLabel(s.Frequency),
            s.Format.ToUpperInvariant(), s.IsActive,
            s.IsActive ? s.NextRunAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm") : "موقوف",
            s.LastRunAt is { } last ? last.ToLocalTime().ToString("dd/MM/yyyy HH:mm") : "لم يعمل بعد")).ToList();
    }

    public static string FrequencyLabel(string frequency) =>
        string.Equals(frequency, "monthly", StringComparison.OrdinalIgnoreCase) ? "كل شهر" : "كل أسبوع";

    public async Task<Result> ScheduleAsync(string reportKey, string frequency, CancellationToken cancellationToken = default)
    {
        var entry = Catalog.FirstOrDefault(c => c.Key == reportKey);
        if (entry.Key is null) return Result.Failure(new Error("report.unknown", "التقرير غير معروف."));

        var existing = await _db.ScheduledReports
            .FirstOrDefaultAsync(s => s.ReportKey == reportKey && s.Frequency == frequency, cancellationToken);
        if (existing is not null)
            return Result.Failure(new Error("report.exists", "التقرير مجدول بالفعل بنفس التكرار."));

        var today = _clock.Today;
        var next = NextRun(frequency, today);

        _db.ScheduledReports.Add(new Domain.Entities.ScheduledReport
        {
            ReportKey = entry.Key,
            Title = entry.Title,
            Frequency = string.Equals(frequency, "monthly", StringComparison.OrdinalIgnoreCase) ? "monthly" : "weekly",
            Format = entry.Format.ToLowerInvariant(),
            IsActive = true,
            NextRunAt = next.ToDateTime(new TimeOnly(7, 0)).ToUniversalTime(),
            CreatedAt = _clock.UtcNow,
            CreatedByUserId = _user.UserId
        });

        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task ToggleAsync(int id, CancellationToken cancellationToken = default)
    {
        var row = await _db.ScheduledReports.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (row is null) return;
        row.IsActive = !row.IsActive;
        if (row.IsActive && row.NextRunAt <= _clock.UtcNow)
        {
            row.NextRunAt = NextRun(row.Frequency, _clock.Today).ToDateTime(new TimeOnly(7, 0)).ToUniversalTime();
        }

        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteScheduleAsync(int id, CancellationToken cancellationToken = default)
    {
        var row = await _db.ScheduledReports.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (row is null) return;
        _db.ScheduledReports.Remove(row);
        await _db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// بينفّذ التقارير اللي ميعادها جه: كل واحد بيتولد PDF لوحده، وبيتسجل في «أحدث التقارير».
    /// </summary>
    public async Task<IReadOnlyList<ReportRunRow>> RunDueAsync(
        Func<ScheduledReportRow, Task<string?>> generate, CancellationToken cancellationToken = default)
    {
        var due = await _db.ScheduledReports
            .Where(s => s.IsActive && s.NextRunAt <= _clock.UtcNow)
            .OrderBy(s => s.NextRunAt)
            .ToListAsync(cancellationToken);

        var runs = new List<ReportRunRow>();
        foreach (var schedule in due)
        {
            var row = new ScheduledReportRow(schedule.Id, schedule.ReportKey, schedule.Title,
                FrequencyLabel(schedule.Frequency), schedule.Format.ToUpperInvariant(), true,
                schedule.NextRunAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm"), "—");

            string? path = null;
            try
            {
                path = await generate(row);
            }
            catch
            {
                path = null;
            }

            var today = _clock.Today;
            var period = string.Equals(schedule.Frequency, "monthly", StringComparison.OrdinalIgnoreCase)
                ? $"{new DateOnly(today.Year, today.Month, 1):dd/MM/yyyy} — {new DateOnly(today.Year, today.Month, 1).AddMonths(1).AddDays(-1):dd/MM/yyyy}"
                : $"{today.AddDays(-6):dd/MM/yyyy} — {today:dd/MM/yyyy}";

            var run = new Domain.Entities.ReportRun
            {
                ReportKey = schedule.ReportKey,
                Title = schedule.Title,
                Format = schedule.Format,
                FilePath = path,
                PeriodLabel = period,
                GeneratedAt = _clock.UtcNow,
                TriggerType = "schedule"
            };
            _db.ReportRuns.Add(run);

            schedule.LastRunAt = _clock.UtcNow;
            schedule.NextRunAt = NextRun(schedule.Frequency, today).ToDateTime(new TimeOnly(7, 0)).ToUniversalTime();

            runs.Add(new ReportRunRow(0, run.ReportKey, run.Title, run.Format.ToUpperInvariant(), run.PeriodLabel,
                run.GeneratedAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm"), "مجدول", path));
        }

        if (due.Count > 0) await _db.SaveChangesAsync(cancellationToken);
        return runs;
    }

    private static DateOnly NextRun(string frequency, DateOnly today)
    {
        if (string.Equals(frequency, "monthly", StringComparison.OrdinalIgnoreCase))
            return new DateOnly(today.Year, today.Month, 1).AddMonths(1);
        var daysAhead = ((int)DayOfWeek.Sunday - (int)today.DayOfWeek + 7) % 7;
        return today.AddDays(daysAhead == 0 ? 7 : daysAhead);
    }

    public async Task RecordRunAsync(string reportKey, string title, string format, string? filePath,
        string periodLabel, string trigger, CancellationToken cancellationToken = default)
    {
        _db.ReportRuns.Add(new Domain.Entities.ReportRun
        {
            ReportKey = reportKey,
            Title = title,
            Format = format,
            FilePath = filePath,
            PeriodLabel = periodLabel,
            GeneratedAt = _clock.UtcNow,
            GeneratedByUserId = _user.UserId,
            TriggerType = trigger
        });
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ReportRunRow>> RecentRunsAsync(int take = 15, CancellationToken cancellationToken = default)
    {
        var rows = await _db.ReportRuns
            .OrderByDescending(r => r.GeneratedAt)
            .Take(take)
            .ToListAsync(cancellationToken);

        return rows.Select(r => new ReportRunRow(r.Id, r.ReportKey, r.Title, r.Format.ToUpperInvariant(),
            r.PeriodLabel, r.GeneratedAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm"),
            string.Equals(r.TriggerType, "schedule", StringComparison.OrdinalIgnoreCase) ? "مجدول" : "يدوي",
            r.FilePath)).ToList();
    }
}
