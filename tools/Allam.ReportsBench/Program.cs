using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Infrastructure.Security;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.ReportsBench;

/// <summary>
/// مقياس محرك التقارير: بيبني قاعدة بيانات بحجمين، بيقيس كل تقرير في الفهرس (سرعة، صفوف،
/// أعمدة فاضية، قنوات PDF/Excel/Word)، ويتحقق من الأرقام مقابل حساب مستقل بـSQL.
/// الاستخدام: dotnet run --project tools/Allam.ReportsBench -- small /tmp/out.json
/// </summary>
public static class Program
{
    private static readonly DateOnly From = new(2025, 1, 1);
    private static readonly DateOnly To = new(2026, 12, 30);

    public static async Task<int> Main(string[] args)
    {
        if (args.ElementAtOrDefault(0) == "print30k") return PrintCeilingBench.Run(args);

        var scale = args.ElementAtOrDefault(0) ?? "small";
        var outPath = args.ElementAtOrDefault(1) ?? $"/tmp/reports-bench-{scale}.json";
        var profile = BenchProfile.Of(scale);
        var dbPath = $"/tmp/reports-bench-{profile.Name}.db";
        var reuse = args.Contains("reuse") && File.Exists(dbPath);
        _noPdf = args.Contains("nopdf");
        _forcePdf = args.Contains("pdf");
        _noExport = args.Contains("noexport");
        _noBaseline = args.Contains("nobaseline");
        _noServices = args.Contains("noservices");
        _noChecks = args.Contains("nochecks");
        _pageLimit = int.TryParse(args.FirstOrDefault(a => a.StartsWith("pagelimit=", StringComparison.Ordinal))?[10..], out var limit) ? limit : null;
        // قياس دافي: أول استدعاء بيستحمل تجميع استعلامات EF، فبنكرر وناخد الوسيط.
        _repeat = int.TryParse(args.FirstOrDefault(a => a.StartsWith("repeat=", StringComparison.Ordinal))?[7..], out var rep) && rep > 0 ? rep : 1;
        if (!reuse && File.Exists(dbPath)) File.Delete(dbPath);

        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={dbPath}").Options;
        using var db = new AppDbContext(options);
        db.Database.EnsureCreated();

        var seedWatch = Stopwatch.StartNew();
        var sql = new SqlSeeder(db.Database.GetDbConnection());
        db.Database.OpenConnection();
        var dataset = new Dataset(db, sql, profile);
        if (!reuse)
        {
            await new DbSeeder(db, new Pbkdf2PasswordHasher(), new FixedClock()).SeedAsync();
            db.ChangeTracker.Clear();
            await dataset.SeedAsync();
        }
        else
        {
            dataset.AdoptExisting();
        }
        seedWatch.Stop();

        Console.WriteLine($"seed {profile.Name}: {seedWatch.ElapsedMilliseconds} ms — db {new FileInfo(dbPath).Length / 1024 / 1024} MB");

        // الملخصات الشهرية: بتتبني مرة، والتقارير التجميعية بتقرا منها.
        if (args.Contains("summaries"))
        {
            var rebuildWatch = Stopwatch.StartNew();
            var rebuilt = await new MonthlySummaryService(db, new FixedClock()).RebuildAsync();
            rebuildWatch.Stop();
            Console.WriteLine($"summaries: {rebuildWatch.ElapsedMilliseconds} ms — {rebuilt.DepartmentRows} قسم / {rebuilt.ItemFlowRows} صنف×مخزن");
        }

        var result = new BenchResult(profile.Name, seedWatch.ElapsedMilliseconds, new FileInfo(dbPath).Length,
            new List<ReportMeasure>(), new List<CheckResult>(), new List<ServiceMeasure>());

        // ١) قناة كل تقرير في الفهرس: من الفهرس للتصدير
        var baseline = new BaselineBuilder(db, new FixedClock());
        var builder = new ReportBuilder(db, new FixedClock());
        var only = args.FirstOrDefault(a => a.StartsWith("keys=", StringComparison.Ordinal))?[5..].Split(',');
        if (!args.Contains("servicesonly"))
        {
            foreach (var entry in ReportCatalogService.Catalog)
            {
                if (only is { Length: > 0 } && !only.Contains(entry.Key)) continue;
                result.Reports.Add(await MeasureReportAsync(baseline, builder, entry.Key, entry.Title, entry.Format));
            }
        }

        if (!_noServices && !args.Contains("quality")) result.Services!.AddRange(await MeasureServicesAsync(db));

        if (args.Contains("quality"))
        {
            var outDir = args.FirstOrDefault(a => a.StartsWith("outdir=", StringComparison.Ordinal))?[7..] ?? "/tmp/quality";
            var audit = QualityAudit.Run(ReportCatalogService.Catalog, key => builder.BuildAsync(key, From, To), outDir);
            foreach (var row in audit.Rows) Console.WriteLine(row);
            Console.WriteLine($"\n== عيوب: {audit.Defects.Count} ==");
            foreach (var group in audit.Defects.GroupBy(d => d.Kind).OrderByDescending(g => g.Count()))
                Console.WriteLine($"{group.Key}: {group.Count()}");
            foreach (var defect in audit.Defects.Take(60))
                Console.WriteLine($"{defect.Key,-18} | {defect.Kind} | {defect.Detail}");
            var defectsJson = JsonSerializer.Serialize(audit.Defects, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            await File.WriteAllTextAsync(outDir + "/defects.json", defectsJson);
            return 0;
        }



        if (!_noChecks)
        {
            // ٢) دقة الأرقام مقابل حساب مستقل
            result.Checks.AddRange(await AccuracyAsync(db, sql));

            // ٣) العربي والإنجليزي: نفس الأرقام تحت ثقافتين
            result.Checks.AddRange(await CultureChecksAsync(db));
        }

        Console.Out.Flush();
        var json = JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        await File.WriteAllTextAsync(outPath, json);
        Print(result);
        Console.WriteLine($"wrote {outPath}");
        return 0;
    }

    private static bool _noPdf;
    private static bool _forcePdf;
    private static bool _noExport;
    private static bool _noBaseline;
    private static bool _noServices;
    private static bool _noChecks;
    private static int? _pageLimit;
    private static int _repeat = 1;
    private static bool _quiet;

    private static async Task<ReportMeasure> MeasureReportAsync(BaselineBuilder baseline, ReportBuilder builder,
        string key, string title, string format)
    {
        // قبل: نسخة ReportBuilder اللي كانت في الشاشات. بعد: النسخة الجديدة في Infrastructure.
        // الاتنين على نفس القاعدة وفي نفس العملية، فالمقارنة عادلة.
        // القياس الكبير (١٠٠×) بيقيس النسخة الجديدة بس: النسخة القديمة كانت بتحمّل الجداول
        // كلها في الذاكرة، فمقارنتها على ٣ مليون صف بتاكل الوقت كله من غير فايدة.
        long baselineMs = -2;
        int baselineRows = -2, baselineSections = -2, baselineEmptySections = -2, baselineColumns = -2, baselineEmptyColumns = -2;
        if (!_noBaseline)
        try
        {
            var watchBaseline = Stopwatch.StartNew();
            var oldSections = await baseline.BuildAsync(key, From, To);
            watchBaseline.Stop();
            baselineMs = watchBaseline.ElapsedMilliseconds;
            baselineSections = oldSections.Count;
            baselineRows = oldSections.Sum(s => s.Rows.Count);
            baselineEmptySections = oldSections.Count(s => s.Rows.Count == 0);
            baselineColumns = oldSections.Sum(s => s.Columns.Count);
            baselineEmptyColumns = oldSections.Sum(section => section.Columns
                .Where((column, index) => section.Rows.All(row => index >= row.Count || string.IsNullOrWhiteSpace(row[index])))
                .Count());
        }
        catch (Exception ex)
        {
            baselineMs = -1;
            baselineSections = baselineRows = baselineEmptySections = baselineColumns = baselineEmptyColumns = -1;
            Console.WriteLine($"baseline {key}: {ex.GetType().Name} {ex.Message}");
        }

        var watch = Stopwatch.StartNew();
        try
        {
            var sections = await builder.BuildAsync(key, From, To, _pageLimit);
            watch.Stop();
            var firstMs = watch.ElapsedMilliseconds;
            var samples = new List<long> { firstMs };
            for (var pass = 1; pass < _repeat; pass++)
            {
                var again = Stopwatch.StartNew();
                sections = await builder.BuildAsync(key, From, To, _pageLimit);
                again.Stop();
                samples.Add(again.ElapsedMilliseconds);
            }
            samples.Sort();
            var elapsedMs = samples[samples.Count / 2];
            if (_repeat > 1)
                Console.WriteLine($"  {key}: بارد {firstMs} مللي · دافي [{string.Join(", ", samples.Skip(_repeat > 1 ? 1 : 0))}] · الوسيط {elapsedMs}");
            var rows = sections.Sum(s => s.Rows.Count);
            var emptySections = sections.Count(s => s.Rows.Count == 0);
            var columns = sections.Sum(s => s.Columns.Count);
            var emptyColumns = sections.Sum(section => section.Columns
                .Where((column, index) => section.Rows.All(row => index >= row.Count || string.IsNullOrWhiteSpace(row[index])))
                .Count());
            var blankCells = sections.Sum(s => s.Rows.Sum(r => r.Count(cell => string.IsNullOrWhiteSpace(cell))));

            if (_noExport)
                return new ReportMeasure(key, title, format, elapsedMs, sections.Count, rows, emptySections,
                    columns, emptyColumns, blankCells, 0, 0, 0, "noexport", 0, 0, 0, string.Empty, 0, string.Empty,
                    baselineMs, baselineSections, baselineRows, baselineEmptySections, baselineColumns, baselineEmptyColumns);

            var pdfPath = $"/tmp/bench-pdf/{key}.pdf";
            var xlsxPath = $"/tmp/bench-xlsx/{key}.xlsx";
            Directory.CreateDirectory("/tmp/bench-pdf");
            Directory.CreateDirectory("/tmp/bench-xlsx");
            var header = new ExportHeader("علام تكستايل", "بلبيس - الشرقية", "123-456-789", "01000000000");
            var pdfError = string.Empty;
            var pdfPages = 0;
            var pdfBytes = 0L;
            var fullPages = 0;
            var fullBytes = 0L;
            var fullMs = 0L;
            var excelError = string.Empty;
            var excelRows = 0;
            var excelBytes = 0L;
            var pdfWatch = Stopwatch.StartNew();
            // تقرير بآلاف الصفوف = مئات صفحات PDF وذاكرة كبيرة: بنقيس PDF للتقارير اللي بتتطبع
            // فعلاً، وبنعدّ الباقي «أكبر من حد الطباعة» بدل ما العملية تتقتل.
            if (_noPdf || (rows > 5000 && !_forcePdf))
            {
                pdfError = _noPdf ? "nopdf" : "rows>" + rows + " (تخطّي قياس PDF)";
                excelError = string.Empty;
                var xlsxWatch = Stopwatch.StartNew();
                try
                {
                    ReportExporter.Excel(title, "قياس", sections, header, xlsxPath);
                    xlsxWatch.Stop();
                    excelBytes = new FileInfo(xlsxPath).Length;
                    using var workbookOnly = new ClosedXML.Excel.XLWorkbook(xlsxPath);
                    excelRows = workbookOnly.Worksheets.First().LastRowUsed()?.RowNumber() ?? 0;
                }
                catch (Exception ex)
                {
                    xlsxWatch.Stop();
                    excelError = ex.GetType().Name + ": " + ex.Message;
                }

                return new ReportMeasure(key, title, format, elapsedMs, sections.Count, rows, emptySections,
                    columns, emptyColumns, blankCells, 0, 0, 0, pdfError, excelRows, excelBytes,
                    xlsxWatch.ElapsedMilliseconds, excelError, 0, string.Empty,
                    baselineMs, baselineSections, baselineRows, baselineEmptySections, baselineColumns, baselineEmptyColumns,
                    fullPages, fullBytes, fullMs);
            }

            try
            {
                // بعد: سقف الطباعة الافتراضي (ملخص + أول صفوف).
                ReportExporter.Pdf(title, "قياس", sections, header, pdfPath);
                pdfWatch.Stop();
                pdfBytes = new FileInfo(pdfPath).Length;
                using var document = UglyToad.PdfPig.PdfDocument.Open(pdfPath);
                pdfPages = document.NumberOfPages;
            }
            catch (Exception ex)
            {
                pdfWatch.Stop();
                pdfError = ex.GetType().Name + ": " + ex.Message;
            }

            if (_forcePdf)
            {
                // قبل: نفس الـPDF بكل الصفوف — ده اللي كان بيطلع مئات الصفحات.
                try
                {
                    var fullPath = $"/tmp/bench-pdf/{key}-full.pdf";
                    var fullWatch = Stopwatch.StartNew();
                    ReportExporter.Pdf(title, "قياس", sections, header, fullPath, maxRows: null);
                    fullWatch.Stop();
                    fullMs = fullWatch.ElapsedMilliseconds;
                    fullBytes = new FileInfo(fullPath).Length;
                    using var full = UglyToad.PdfPig.PdfDocument.Open(fullPath);
                    fullPages = full.NumberOfPages;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"full pdf {key}: {ex.GetType().Name} {ex.Message}");
                }
            }

            var excelWatch = Stopwatch.StartNew();
            try
            {
                ReportExporter.Excel(title, "قياس", sections, header, xlsxPath);
                excelWatch.Stop();
                excelBytes = new FileInfo(xlsxPath).Length;
                using var workbook = new ClosedXML.Excel.XLWorkbook(xlsxPath);
                var sheet = workbook.Worksheets.First();
                excelRows = sheet.LastRowUsed()?.RowNumber() ?? 0;
            }
            catch (Exception ex)
            {
                excelWatch.Stop();
                excelError = ex.GetType().Name + ": " + ex.Message;
            }

            var wordError = string.Empty;
            var wordBytes = 0L;
            try
            {
                var wordPath = $"/tmp/bench-xlsx/{key}.docx";
                ReportExporter.Word(title, "قياس", sections, header, wordPath);
                wordBytes = new FileInfo(wordPath).Length;
            }
            catch (Exception ex)
            {
                wordError = ex.GetType().Name + ": " + ex.Message;
            }

            if (!_quiet)
                Console.WriteLine($"  {key}: قبل {baselineMs}ms ({baselineRows} صف) / بعد {elapsedMs}ms ({rows} صف) — أقسام فاضية {baselineEmptySections}→{emptySections}");
            return new ReportMeasure(key, title, format, elapsedMs, sections.Count, rows, emptySections,
                columns, emptyColumns, blankCells, pdfPages, pdfBytes, pdfWatch.ElapsedMilliseconds, pdfError,
                excelRows, excelBytes, excelWatch.ElapsedMilliseconds, excelError, wordBytes, wordError,
                baselineMs, baselineSections, baselineRows, baselineEmptySections, baselineColumns, baselineEmptyColumns,
                fullPages, fullBytes, fullMs);
        }
        catch (Exception ex)
        {
            watch.Stop();
            return new ReportMeasure(key, title, format, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
                ex.GetType().Name + ": " + ex.Message, 0, 0, 0, string.Empty, 0, string.Empty,
                baselineMs, baselineSections, baselineRows, baselineEmptySections, baselineColumns, baselineEmptyColumns);
        }
    }

    /// <summary>قياس خدمات التقارير: النسخة القديمة والجديدة على نفس الداتا في نفس العملية.</summary>
    private static async Task<List<ServiceMeasure>> MeasureServicesAsync(AppDbContext db)
    {
        var clock = new FixedClock();
        var oldService = new BaselineAnalyticsService(db, clock);
        var newService = new ReportsAnalyticsService(db, clock);
        var measures = new List<ServiceMeasure>();

        async Task Run(string name, Func<BaselineAnalyticsService, Task<int>> oldRun, Func<ReportsAnalyticsService, Task<int>> newRun)
        {
            long oldMs = -1, newMs = -1;
            var oldRows = -1;
            var newRows = -1;
            try
            {
                var watch = Stopwatch.StartNew();
                oldRows = await oldRun(oldService);
                watch.Stop();
                oldMs = watch.ElapsedMilliseconds;
            }
            catch (Exception ex) { Console.WriteLine($"old {name}: {ex.Message}"); }

            try
            {
                var watch = Stopwatch.StartNew();
                newRows = await newRun(newService);
                watch.Stop();
                newMs = watch.ElapsedMilliseconds;
            }
            catch (Exception ex) { Console.WriteLine($"new {name}: {ex.Message}"); }

            measures.Add(new ServiceMeasure(name, oldMs, newMs, oldRows, newRows));
        }

        await Run("profitability", s => s.ProfitabilityAsync(From, To).ContinueWith(t => t.Result.Rows.Count),
            s => s.ProfitabilityAsync(From, To).ContinueWith(t => t.Result.Rows.Count));
        await Run("productivity", s => s.ProductivityAsync(From, To).ContinueWith(t => t.Result.Stages.Count + t.Result.Workers.Count),
            s => s.ProductivityAsync(From, To).ContinueWith(t => t.Result.Stages.Count + t.Result.Workers.Count));
        await Run("waste", s => s.WasteAsync(From, To).ContinueWith(t => t.Result.Reasons.Count),
            s => s.WasteAsync(From, To).ContinueWith(t => t.Result.Reasons.Count));
        await Run("quality", s => s.QualityAsync(From, To).ContinueWith(t => t.Result.Issues.Count),
            s => s.QualityAsync(From, To).ContinueWith(t => t.Result.Issues.Count));
        await Run("idle-stock", s => s.IdleStockAsync().ContinueWith(t => t.Result.Idle60.Count + t.Result.Idle90.Count + t.Result.Fast.Count),
            s => s.IdleStockAsync().ContinueWith(t => t.Result.Idle60.Count + t.Result.Idle90.Count + t.Result.Fast.Count));
        await Run("compare-items", s => s.CompareAsync(From, To, From.AddYears(-1), To.AddYears(-1), "item").ContinueWith(t => t.Result.Rows.Count),
            s => s.CompareAsync(From, To, From.AddYears(-1), To.AddYears(-1), "item").ContinueWith(t => t.Result.Rows.Count));
        await Run("compare-customers", s => s.CompareAsync(From, To, From.AddYears(-1), To.AddYears(-1), "customer").ContinueWith(t => t.Result.Rows.Count),
            s => s.CompareAsync(From, To, From.AddYears(-1), To.AddYears(-1), "customer").ContinueWith(t => t.Result.Rows.Count));

        return measures;
    }

    private static async Task<List<CheckResult>> AccuracyAsync(AppDbContext db, SqlSeeder sql)
    {
        var checks = new List<CheckResult>();
        var clock = new FixedClock();
        var analytics = new ReportsAnalyticsService(db, clock);
        var posting = new JournalPostingService(db, new DocumentSequenceService(db), clock);
        var sales = new SalesService(db, posting, new DocumentSequenceService(db), new SettingsService(db),
            new NoopAudit(), new NoopUser(), clock);
        var financial = new FinancialReportsService(db, sales, new TaxReconciliationService(db, posting));

        void Check(string name, decimal expected, decimal actual)
        {
            var ok = Math.Abs(expected - actual) < 0.05m;
            checks.Add(new CheckResult(name, expected.ToString("0.##", CultureInfo.InvariantCulture),
                actual.ToString("0.##", CultureInfo.InvariantCulture), ok, ok ? string.Empty : "فرق " + (actual - expected)));
        }

        try
        {
            // المرجع: إيراد كل أمر = الكمية المسلّمة (أو كمية الأمر لو مفيش تسليم) × سعر البيع
            var revenueSql = sql.Scalar($"""
                SELECT SUM(COALESCE(NULLIF((SELECT SUM(dn.Qty) FROM DeliveryNotes dn WHERE dn.ProductionOrderId = o.Id), 0), o.Qty) * o.SalePrice) / 100000000
                FROM ProductionOrders o
                WHERE o.IsDeleted = 0 AND o.OrderDate >= '{From:yyyy-MM-dd}' AND o.OrderDate <= '{To:yyyy-MM-dd}'
                """);
            var profit = await analytics.ProfitabilityAsync(From, To);
            var profitDiff = Math.Abs((revenueSql ?? 0m) - profit.Revenue);
            checks.Add(new CheckResult("profit.revenue", (revenueSql ?? 0m).ToString("0.##", CultureInfo.InvariantCulture),
                profit.Revenue.ToString("0.##", CultureInfo.InvariantCulture), profitDiff < 1m, "فرق " + profitDiff.ToString("0.##", CultureInfo.InvariantCulture)));
        }
        catch (Exception ex) { checks.Add(new CheckResult("profit.revenue", "", "", false, ex.Message)); }

        try
        {
            var trial = await financial.TrialBalanceAsync(From, To);
            var debit = sql.Sum("JournalLines l JOIN JournalEntries e ON e.Id = l.JournalEntryId",
                $"WHERE e.IsPosted = 1 AND e.EntryDate >= '{From:yyyy-MM-dd}' AND e.EntryDate <= '{To:yyyy-MM-dd}'", "l.Debit");
            var credit = sql.Sum("JournalLines l JOIN JournalEntries e ON e.Id = l.JournalEntryId",
                $"WHERE e.IsPosted = 1 AND e.EntryDate >= '{From:yyyy-MM-dd}' AND e.EntryDate <= '{To:yyyy-MM-dd}'", "l.Credit");
            Check("trial.debit", debit ?? 0m, trial.Lines.Sum(l => l.Debit));
            Check("trial.credit", credit ?? 0m, trial.Lines.Sum(l => l.Credit));
        }
        catch (Exception ex) { checks.Add(new CheckResult("trial", "", "", false, ex.Message)); }

        try
        {
            var waste = await analytics.WasteAsync(From, To);
            var wasteSql = sql.Sum("WasteLogs",
                $"WHERE WorkDate >= '{From:yyyy-MM-dd}' AND WorkDate <= '{To:yyyy-MM-dd}'", "CostValue");
            Check("waste.value", wasteSql ?? 0m, waste.TotalValue);
        }
        catch (Exception ex) { checks.Add(new CheckResult("waste.value", "", "", false, ex.Message)); }

        try
        {
            var idle = await analytics.IdleStockAsync();
            // العمودين (Qty وAvgCost) متخزنين بمقياس ٤، فالضرب الخام مكبّر ١٠^٨ — والقسمة على
            // ١٠٬٠٠٠ (زي أي عمود واحد) بتدّي رقم أكبر ١٠٬٠٠٠ مرة، والجمع نفسه بيـoverflow على
            // قاعدة كبيرة (شوف docs/money-in-sql.md). بنقسم على ١٠^٨ هنا.
            var stockSqlRaw = sql.Sum("StockBalances b JOIN Items i ON i.Id = b.ItemId",
                "WHERE i.IsDeleted = 0", "b.Qty * i.AvgCost");
            var stockSql = stockSqlRaw is { } raw ? raw / 100_000_000m : (decimal?)null;
            // القيمة الراكدة جزء من قيمة المخزون مش كلها — الفحص إنها مش أكبر من الإجمالي ومش سالبة
            var value = idle.IdleValue;
            checks.Add(new CheckResult("idle.value<=stock", (stockSql ?? 0m).ToString("0.##", CultureInfo.InvariantCulture),
                value.ToString("0.##", CultureInfo.InvariantCulture), value >= 0m && value <= (stockSql ?? 0m), string.Empty));
        }
        catch (Exception ex) { checks.Add(new CheckResult("idle", "", "", false, ex.Message)); }

        return checks;
    }

    private static async Task<List<CheckResult>> CultureChecksAsync(AppDbContext db)
    {
        var checks = new List<CheckResult>();
        var clock = new FixedClock();
        var analytics = new ReportsAnalyticsService(db, clock);
        var arabic = await analytics.ProfitabilityAsync(From, To);
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("en-US");
            var english = await analytics.ProfitabilityAsync(From, To);
            var same = arabic.Revenue == english.Revenue && arabic.Cost == english.Cost && arabic.Profit == english.Profit;
            checks.Add(new CheckResult("culture.revenue-stable", arabic.Revenue.ToString("0.##", CultureInfo.InvariantCulture),
                english.Revenue.ToString("0.##", CultureInfo.InvariantCulture), same, same ? string.Empty : "الأرقام اتغيرت مع الثقافة"));
        }
        catch (Exception ex)
        {
            checks.Add(new CheckResult("culture.revenue-stable", "", "", false, ex.Message));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }

        return checks;
    }

    private static void Print(BenchResult result)
    {
        Console.WriteLine($"scale={result.Scale} seed={result.SeedMs}ms db={result.DatabaseBytes / 1024 / 1024}MB");
        Console.WriteLine("key                 | قبل ms | بعد ms | صفوف قبل/بعد | أقسام فاضية قبل/بعد | أعمدة فاضية قبل/بعد | pdf صفحات | أخطاء");
        foreach (var report in result.Reports)
        {
            Console.WriteLine($"{report.Key,-19} | {report.BaselineMs,6} | {report.Ms,6} | {report.BaselineRows}/{report.Rows,-6} | {report.BaselineEmptySections}/{report.EmptySections,-8} | {report.BaselineEmptyColumns}/{report.EmptyColumns,-8} | {report.PdfPages,4} | {Short(report.PdfError + report.ExcelError + report.WordError)}");
        }

        Console.WriteLine("print ceiling       | PDF قبل (كل الصفوف) | PDF بعد (سقف الطباعة) | Excel");
        foreach (var report in result.Reports.Where(r => r.FullPdfPages > 0 || r.PdfPages > 0))
        {
            Console.WriteLine($"{report.Key,-19} | {report.FullPdfPages} صفحة / {report.FullPdfBytes / 1024} KB / {report.FullPdfMs} ms" +
                $" | {report.PdfPages} صفحة / {report.PdfBytes / 1024} KB / {report.PdfMs} ms" +
                $" | {report.ExcelRows} صف / {report.ExcelBytes / 1024} KB / {report.ExcelMs} ms");
        }

        Console.WriteLine("service             | قبل ms | بعد ms | صفوف قبل/بعد");
        foreach (var service in result.ServiceRows)
            Console.WriteLine($"{service.Name,-19} | {service.OldMs,6} | {service.NewMs,6} | {service.OldRows}/{service.NewRows}");

        foreach (var check in result.Checks)
            Console.WriteLine($"{(check.Passed ? "OK  " : "FAIL")} {check.Name}: متوقع {check.Expected} / طلع {check.Actual} {check.Note}");
    }

    private static string Short(string text) => string.IsNullOrWhiteSpace(text) ? "" : (text.Length > 60 ? text[..60] : text);

    private sealed class NoopAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string entityName, string? entityId, string? oldValueJson = null,
            string? newValueJson = null, string? reason = null, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void Stage(string action, string entityName, string? entityId, string? oldValueJson = null,
            string? newValueJson = null, string? reason = null) { }
    }

    private sealed class NoopUser : ICurrentUser
    {
        public int? UserId => 1;
        public string? UserName => "bench";
        public string? FullName => "Bench";
        public string? RoleName => "admin";
        public bool CanViewCost => true;
        public bool HasPermission(string moduleKey, PermissionAction action) => true;
        public void SignIn(SessionUser user) { }
        public void SignOut() { }
    }

    private sealed class FixedClock : IClock
    {
        public DateTime UtcNow { get; } = new(2026, 12, 30, 9, 0, 0, DateTimeKind.Utc);
        public DateOnly Today => new(2026, 12, 30);
    }
}

public sealed record ReportMeasure(string Key, string Title, string Format, long Ms, int Sections, int Rows,
    int EmptySections, int Columns, int EmptyColumns, int BlankCells, int PdfPages, long PdfBytes, long PdfMs,
    string PdfError, int ExcelRows, long ExcelBytes, long ExcelMs, string ExcelError, long WordBytes, string WordError,
    long BaselineMs, int BaselineSections, int BaselineRows, int BaselineEmptySections, int BaselineColumns,
    int BaselineEmptyColumns, int FullPdfPages = 0, long FullPdfBytes = 0, long FullPdfMs = 0);

public sealed record ServiceMeasure(string Name, long OldMs, long NewMs, int OldRows, int NewRows);

public sealed record CheckResult(string Name, string Expected, string Actual, bool Passed, string Note);

public sealed record BenchResult(string Scale, long SeedMs, long DatabaseBytes, List<ReportMeasure> Reports,
    List<CheckResult> Checks, List<ServiceMeasure> Services = null!)
{
    public List<ServiceMeasure> ServiceRows => Services ?? new List<ServiceMeasure>();
}
