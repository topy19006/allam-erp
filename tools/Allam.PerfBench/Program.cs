using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting;
using QuestPDF.Fluent;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.PerfBench;

/// <summary>
/// قياس أداء طبقة البيانات اللي البرنامج بيعتمد عليها في الإقلاع وفتح الشاشات:
/// بناء حاوية الخدمات، فتح قاعدة جديدة، فحص الترقية، التهيئة (DbSeeder)،
/// واستعلامات الشاشات الحقيقية على قاعدة كبيرة (افتراضيًا ٥٠٠ ميجا).
///
/// بيشتغل على ويندوز ولينكس (net10.0) — نفس كود البنية التحتية اللي التطبيق بيستخدمه،
/// من غير واجهة. القياس بالمللي ثانية + الذاكرة (Managed Heap و RSS/Working Set).
///
/// الاستخدام:
///   dotnet run --project tools/Allam.PerfBench -- --target-mb 500 --out perf.json
///   dotnet run --project tools/Allam.PerfBench -- --reuse --db /tmp/perf.db --probes-only
/// </summary>
public static class Program
{
    private sealed record Phase(string Name, double Ms, string Note);
    private sealed record Probe(string Name, double ColdMs, double WarmMs, int Rows);
    private sealed record MemoryPoint(string Name, double ManagedMb, double WorkingSetMb);

    private static readonly List<Phase> Phases = new();
    private static readonly List<Probe> Probes = new();
    private static readonly List<List<Probe>> RepeatRuns = new();
    private static readonly Dictionary<string, (double ColdMin, double ColdMax, double WarmMin, double WarmMax)> Ranges = new();
    private static readonly List<MemoryPoint> Memory = new();

    public static async Task<int> Main(string[] args)
    {
        try { Console.OutputEncoding = Encoding.UTF8; } catch { }

        var dbPath = Arg(args, "--db") ?? Path.Combine(Path.GetTempPath(), "allam-perf", "perf.db");
        var targetMb = int.TryParse(Arg(args, "--target-mb"), out var mb) ? mb : 500;
        var outJson = Arg(args, "--out");
        var reuse = args.Contains("--reuse");
        var probesOnly = args.Contains("--probes-only");
        var sections = args.Contains("--sections");
        // عدد التكرارات: تشغيل واحد مش دليل — الفرق بين تشغيلين لنفس الكود أكبر من أي فرق
        // بين فرعين. بنكرر ونطلع الوسيط والمدى.
        var repeat = int.TryParse(Arg(args, "--repeat"), out var repeats) ? Math.Max(1, repeats) : 1;
        var experiment = args.Contains("--exp");
        var invoices = int.TryParse(Arg(args, "--invoices"), out var inv) ? inv : 120_000;

        var full = Path.GetFullPath(dbPath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        if (!reuse)
        {
            DeleteDb(full);
            Console.WriteLine($"قاعدة جديدة: {full}");
        }
        else
        {
            Console.WriteLine($"قاعدة موجودة: {full} ({(SizeMb(full)).ToString("N0", CultureInfo.InvariantCulture)} ميجا)");
        }

        var connectionString = $"Data Source={full}";

        // ===== فحص الترقية: تحويل الأعمدة العشرية + مقارنة مجموع كل عمود مالي قبل/بعد =====
        // بيستخدمه شرط الدمج: مجموع كل عمود قبل الترقية = مجموعه بعدها بالظبط، والنسخة
        // الاحتياطية اللي الترقية بتاخدها بتتفتح وبتدي نفس المجاميع.
        // ===== قياس الحفظ: فاتورة كاملة (سطور + قيد + خصم مخزون) على قاعدة كبيرة =====
        // أهم رقم عند صاحب المطبعة: لو الحفظ اتّبط، أي مكسب في القراءة مش بيعوّضه.
        if (args.Contains("--save-probe"))
        {
            var saves = int.TryParse(Arg(args, "--saves"), out var count) ? count : 5;
            await WithScopeAsync(connectionString, async sp => await SaveProbeAsync(sp, saves));
            Report(full, outJson);
            return 0;
        }

        // ===== جلسة تشغيل متصلة: ذاكرة على مدار الوقت (تسريب ولا استقرار) =====
        if (args.Contains("--soak"))
        {
            var minutes = int.TryParse(Arg(args, "--soak"), out var mins) ? Math.Max(1, mins) : 60;
            var sampleEvery = int.TryParse(Arg(args, "--sample-every"), out var se) ? Math.Max(1, se) : 10;
            await SoakAsync(connectionString, full, minutes, sampleEvery, outJson);
            return 0;
        }

        if (args.Contains("--upgrade-check"))
        {
            await UpgradeCheckAsync(connectionString, full, outJson);
            return 0;
        }

        // ===== ١) حاوية الخدمات =====
        // التطبيق بيبني الحاوية بـ ValidateOnBuild + ValidateScopes؛ القياس ده بيوري تكلفة الفحص نفسه.
        var noValidate = TimeSync("بناء الحاوية بدون فحص", () => Build(connectionString, false).Dispose());
        var withValidate = TimeSync("بناء الحاوية بفحص النطاقات (زي التطبيق)", () => Build(connectionString, true).Dispose());
        Console.WriteLine($"  حاوية بدون فحص: {noValidate.ToString("N0", CultureInfo.InvariantCulture)}ms · بفحص: {withValidate.ToString("N0", CultureInfo.InvariantCulture)}ms");

        Memory.Add(Point("بعد بناء الحاوية"));

        if (!probesOnly)
        {
            // ===== ٢) أول تشغيل: إنشاء المخطط + التهيئة =====
            await WithScopeAsync(connectionString, async sp =>
            {
                var db = sp.GetRequiredService<AppDbContext>();
                var upgrader = sp.GetRequiredService<DatabaseUpgradeService>();
                var seeder = sp.GetRequiredService<DbSeeder>();

                var upgrade = await TimedAsync("إنشاء/فحص المخطط", async () =>
                {
                    var result = await upgrader.UpgradeAsync(DatabaseUpgradeService.DefaultBackupFolder(full));
                    return result.IsSuccess ? string.Join(" · ", result.Value.Steps) : "فشل: " + result.Error.Message;
                });

                var seed = await TimedAsync("التهيئة (DbSeeder) — أول تشغيل", async () =>
                {
                    await seeder.SeedAsync();
                    return $"{await db.Items.CountAsync()} صنف · {await db.Customers.CountAsync()} عميل";
                });

                Console.WriteLine($"  مخطط: {upgrade.ToString("N0", CultureInfo.InvariantCulture)}ms · تهيئة أولى: {seed.ToString("N0", CultureInfo.InvariantCulture)}ms");
            });

            Memory.Add(Point("بعد أول تشغيل"));

            // ===== ٣) إعادة تشغيل: نفس اللي بيحصل مع كل فتح للبرنامج =====
            ClearPools();
            var restart = await MeasureRestartAsync(connectionString, full);
            Console.WriteLine($"  إعادة فتح القاعدة: فحص ترقية {restart.upgrade.ToString("N0", CultureInfo.InvariantCulture)}ms · تهيئة {restart.seed.ToString("N0", CultureInfo.InvariantCulture)}ms");

            Memory.Add(Point("بعد إعادة الفتح"));

            // ===== ٤) توليد بيانات الحجم المطلوب =====
            if (!reuse || SizeMb(full) < targetMb * 0.9)
            {
                await WithScopeAsync(connectionString, async sp =>
                {
                    var db = sp.GetRequiredService<AppDbContext>();
                    await FillAsync(db, full, targetMb, invoices, args);
                });
                Memory.Add(Point("بعد توليد البيانات"));
            }
        }

        // ===== ٥) استعلامات الشاشات الحقيقية =====
        if (experiment) await WithScopeAsync(connectionString, ExperimentAsync);

        if (repeat > 1) Console.WriteLine($"تكرار القياس {repeat} مرات (الوسيط والمدى في التقرير)…");
        for (var run = 1; run <= repeat; run++)
        {
            if (repeat > 1) Console.WriteLine($"  — تشغيل {run}/{repeat}");
            Probes.Clear();
            await WithScopeAsync(connectionString, async sp => await RunProbesAsync(sp, sections));
            RepeatRuns.Add(Probes.ToList());
        }

        if (repeat > 1) Probes.Clear();
        if (repeat > 1) Probes.AddRange(Aggregate());

        Memory.Add(Point("بعد فتح الشاشات"));
        ClearPools();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Memory.Add(Point("بعد تفريغ الذاكرة"));

        Report(full, outJson);
        return 0;
    }




    // ================= جلسة تشغيل متصلة (ذاكرة) =================

    /// <summary>
    /// بيفضل يشتغل على القاعدة بنفس اللي بيحصل في الاستخدام الحقيقي — فتح شاشات، تقارير،
    /// وتوليد PDF — وبيسجّل الذاكرة كل فترة. الفكرة: لو الأرقام بتزيد باستمرار مع الشغل
    /// ده تسريب، ولو بتطلع وتنزل حوالين رقم ثابت يبقى مستقر.
    /// </summary>
    private static async Task SoakAsync(string connectionString, string dbPath, int minutes, int sampleEvery, string? outJson)
    {
        var samples = new List<(double Minute, double Managed, double WorkingSet, double Private, int Cycles)>();
        var deadline = DateTime.UtcNow.AddMinutes(minutes);
        var nextSample = DateTime.UtcNow;
        var cycles = 0;
        var pdfBytes = 0L;

        Console.WriteLine($"جلسة تشغيل {minutes} دقيقة · عينة كل {sampleEvery} دقيقة · القاعدة {(SizeMb(dbPath)).ToString("N0", CultureInfo.InvariantCulture)} ميجا");

        using var provider = Build(connectionString, false);
        while (DateTime.UtcNow < deadline)
        {
            using (var scope = provider.CreateScope())
            {
                SignIn(scope.ServiceProvider);
                var sp = scope.ServiceProvider;
                var today = sp.GetRequiredService<IClock>().Today;
                var monthStart = new DateOnly(today.Year, today.Month, 1);

                // نفس اللي المستخدم بيعمله: شاشات، تقارير، وتصدير PDF.
                await sp.GetRequiredService<InventoryQueryService>().LoadAsync(new InventoryFilter(null, null, null, 1, 50));
                await sp.GetRequiredService<SalesService>().AgingAsync("customer", today);
                await sp.GetRequiredService<HomeInsightsService>().LoadOverviewAsync();
                await sp.GetRequiredService<HomeInsightsService>().LoadKpisAsync(today, monthStart, default);
                await sp.GetRequiredService<DashboardService>().LoadAsync();
                await sp.GetRequiredService<PartiesQueryService>().LoadAsync(new PartiesFilter("customer", null, false, 1, 50));
                pdfBytes += await GenerateStatementPdfAsync(sp);
                cycles++;
            }

            // خارج النطاق: الحاوية بتتفضى زي ما بيحصل بين شاشة وشاشة.
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            if (DateTime.UtcNow >= nextSample)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                var process = System.Diagnostics.Process.GetCurrentProcess();
                var managed = GC.GetTotalMemory(false) / 1024d / 1024d;
                var ws = process.WorkingSet64 / 1024d / 1024d;
                var priv = process.PrivateMemorySize64 / 1024d / 1024d;
                var minute = (DateTime.UtcNow - deadline.AddMinutes(-minutes)).TotalMinutes;
                samples.Add((minute, managed, ws, priv, cycles));
                Console.WriteLine($"  دقيقة {minute.ToString("N0", CultureInfo.InvariantCulture)}: Managed {managed.ToString("N1", CultureInfo.InvariantCulture)} ميجا · WS {ws.ToString("N1", CultureInfo.InvariantCulture)} ميجا · Private {priv.ToString("N1", CultureInfo.InvariantCulture)} ميجا · {cycles} دورة");
                nextSample = DateTime.UtcNow.AddMinutes(sampleEvery);
            }

            await Task.Delay(500);
        }

        var first = samples.FirstOrDefault();
        var last = samples.LastOrDefault();
        var maxWs = samples.Count == 0 ? 0 : samples.Max(s => s.WorkingSet);
        var maxPriv = samples.Count == 0 ? 0 : samples.Max(s => s.Private);
        var span = Math.Max(1, last.Minute - first.Minute);
        var growthPerHour = (last.WorkingSet - first.WorkingSet) / span * 60;

        Console.WriteLine();
        Console.WriteLine("| الدقيقة | Managed | Working Set | Private | دورات |");
        Console.WriteLine("|---:|---:|---:|---:|---:|");
        foreach (var s in samples)
            Console.WriteLine($"| {s.Minute.ToString("N0", CultureInfo.InvariantCulture)} | {s.Managed.ToString("N1", CultureInfo.InvariantCulture)} | {s.WorkingSet.ToString("N1", CultureInfo.InvariantCulture)} | {s.Private.ToString("N1", CultureInfo.InvariantCulture)} | {s.Cycles} |");
        Console.WriteLine();
        Console.WriteLine($"البداية {first.WorkingSet.ToString("N1", CultureInfo.InvariantCulture)} ميجا · النهاية {last.WorkingSet.ToString("N1", CultureInfo.InvariantCulture)} ميجا · أقصى {maxWs.ToString("N1", CultureInfo.InvariantCulture)} ميجا · " +
                          $"نمو {growthPerHour:+0.0;-0.0;0} ميجا/ساعة · {cycles} دورة · PDF {(pdfBytes / 1024).ToString("N0", CultureInfo.InvariantCulture)} كيلو");
        var verdict = growthPerHour > 20 ? "نمو مستمر — يستحق فحص تسريب" : "مستقر (النمو في حدود التشتيت)";
        Console.WriteLine($"الحكم: {verdict}");

        if (!string.IsNullOrWhiteSpace(outJson))
        {
            await File.WriteAllTextAsync(outJson, JsonSerializer.Serialize(new
            {
                minutes, sampleEvery, cycles, pdfKb = pdfBytes / 1024,
                start = first.WorkingSet, end = last.WorkingSet, maxWorkingSet = maxWs, maxPrivate = maxPriv,
                growthPerHour, verdict,
                samples = samples.Select(s => new { minute = s.Minute, managed = s.Managed, workingSet = s.WorkingSet, privateBytes = s.Private, s.Cycles })
            }, new JsonSerializerOptions { WriteIndented = true }));
        }
    }

    private static async Task<long> GenerateStatementPdfAsync(IServiceProvider sp)
    {
        try
        {
            var db = sp.GetRequiredService<AppDbContext>();
            var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync();
            if (customer is null) return 0;
            var rows = Enumerable.Range(1, 40).Select(i => new PartyStatementPrintRow(
                DateOnly.FromDateTime(DateTime.Today).AddDays(-i), $"INV-{i}", "فاتورة مبيعات", 125.5m, 0m, 125.5m)).ToList();
            var today = DateOnly.FromDateTime(DateTime.Today);
            var model = new PartyStatementPrintModel(
                new CompanyHeader("شركة", "الشركة", "0100", "عنوان"), "كشف حساب", customer.Name, customer.Code,
                today.AddMonths(-1), today, 0m, rows, 5_020m, 0m, 5_020m);
            var document = SalesDocuments.PartyStatement(model);
            var bytes = document.GeneratePdf();
            return bytes.Length;
        }
        catch (Exception ex)
        {
            Console.WriteLine("  تعذّر توليد PDF: " + ex.Message);
            return 0;
        }
    }

    // ================= قياس الحفظ =================

    private static async Task SaveProbeAsync(IServiceProvider sp, int saves)
    {
        var db = sp.GetRequiredService<AppDbContext>();
        var sales = sp.GetRequiredService<SalesService>();
        var today = DateOnly.FromDateTime(DateTime.Today);

        // عميل مخصص للقياس: من غير رصيد ولا فواتير متأخرة، عشان حد الائتمان ما يوقفش الحفظ.
        var probeCustomer = await db.Customers.FirstOrDefaultAsync(c => c.Code == "PERF-SAVE");
        if (probeCustomer is null)
        {
            probeCustomer = new Customer { Code = "PERF-SAVE", Name = "عميل قياس الأداء", CreatedAt = DateTime.UtcNow };
            db.Customers.Add(probeCustomer);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
        }

        var customerId = probeCustomer.Id;
        var items = await db.Items.Where(i => !i.IsDeleted).OrderBy(i => i.Id).Take(3)
            .Select(i => new { i.Id, i.SalePrice }).ToListAsync();
        if (items.Count == 0)
        {
            Console.WriteLine("مفيش أصناف في القاعدة — الحفظ مش هيتقاس.");
            return;
        }

        // كتابة صغيرة مباشرة: تكلفة الحفظ نفسها على قاعدة بالحجم ده (من غير منطق الفاتورة).
        var raw = new List<double>();
        for (var i = 0; i < saves; i++)
        {
            var watch = Stopwatch.StartNew();
            db.AuditLogs.Add(new AuditLog
            {
                Action = "perf.probe", EntityName = "PerfProbe", EntityId = i.ToString(),
                At = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
            watch.Stop();
            raw.Add(watch.Elapsed.TotalMilliseconds);
            db.ChangeTracker.Clear();
        }

        var invoices = new List<double>();
        for (var i = 0; i < saves; i++)
        {
            var lines = items.Select((item, index) => new SalesLineRequest(
                index + 1, item.Id, null, 2m, item.SalePrice, 0m, 0m)).ToList();
            var request = new InvoiceRequest(customerId, today, today.AddDays(30), lines,
                DiscountKind.None, 0m, 0m, null, Kind: InvoiceKinds.Normal);

            var watch = Stopwatch.StartNew();
            var result = await sales.CreateInvoiceAsync(request);
            watch.Stop();
            if (result.IsFailure)
            {
                Console.WriteLine($"  حفظ فاتورة فشل: {result.Error.Message}");
                break;
            }

            invoices.Add(watch.Elapsed.TotalMilliseconds);
            db.ChangeTracker.Clear();
        }

        static double Median(List<double> values)
        {
            if (values.Count == 0) return 0;
            var sorted = values.OrderBy(x => x).ToList();
            return sorted[sorted.Count / 2];
        }

        Console.WriteLine($"حفظ سجل صغير: وسيط {(Median(raw)).ToString("N0", CultureInfo.InvariantCulture)}ms · (كل القياسات: {string.Join(", ", raw.Select(x => x.ToString("N0", CultureInfo.InvariantCulture)))})");
        Console.WriteLine($"حفظ فاتورة ٣ سطور (قيد + مخزون): وسيط {(Median(invoices)).ToString("N0", CultureInfo.InvariantCulture)}ms · (كل القياسات: {string.Join(", ", invoices.Select(x => x.ToString("N0", CultureInfo.InvariantCulture)))})");
        Probes.Add(new Probe("حفظ سجل صغير", Median(raw), Median(raw), 1));
        Probes.Add(new Probe("حفظ فاتورة ٣ سطور", Median(invoices), Median(invoices), 3));
    }

    // ================= فحص الترقية على قاعدة كبيرة =================

    private static async Task UpgradeCheckAsync(string connectionString, string full, string? outJson)
    {
        await using var provider = Build(connectionString, false);
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var upgrader = scope.ServiceProvider.GetRequiredService<DatabaseUpgradeService>();

        var before = await DecimalSumsAsync(db);
        Console.WriteLine($"قبل الترقية: {before.Count} عمود عشري في {before.Select(x => x.Table).Distinct().Count()} جدول");

        var sw = Stopwatch.StartNew();
        var result = await upgrader.UpgradeAsync(DatabaseUpgradeService.DefaultBackupFolder(full));
        sw.Stop();
        if (result.IsFailure)
        {
            Console.WriteLine("الترقية فشلت: " + result.Error.Message);
            Environment.ExitCode = 1;
            return;
        }

        Console.WriteLine($"الترقية: {sw.ElapsedMilliseconds.ToString("N0", CultureInfo.InvariantCulture)}ms · خطوات: {result.Value.Steps.Count} · نسخة: {result.Value.BackupPath}");
        var after = await DecimalSumsAsync(db);

        var rows = new List<object>();
        var worst = 0m;
        foreach (var column in before)
        {
            var match = after.FirstOrDefault(x => x.Table == column.Table && x.Column == column.Column);
            var diff = Math.Abs((match.Sum ?? 0m) - (column.Sum ?? 0m));
            if (diff > worst) worst = diff;
            rows.Add(new { column.Table, column.Column, Before = column.Sum, After = match.Sum, Diff = diff });
            if (diff != 0m)
                Console.WriteLine($"  ✗ {column.Table}.{column.Column}: قبل {(column.Sum ?? 0m).ToString("N4", CultureInfo.InvariantCulture)} بعد {(match.Sum ?? 0m).ToString("N4", CultureInfo.InvariantCulture)} فرق {diff.ToString("N4", CultureInfo.InvariantCulture)}");
        }

        Console.WriteLine($"أقصى فرق في أي عمود: {worst.ToString("N4", CultureInfo.InvariantCulture)}");

        // النسخة الاحتياطية: لازم تتفتح وتدي نفس مجاميع ما قبل الترقية.
        var backup = result.Value.BackupPath;
        var backupOk = false;
        var backupSums = 0;
        if (backup is not null && File.Exists(backup))
        {
            await using var check = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={backup};Mode=ReadOnly");
            await check.OpenAsync();
            await using (var command = check.CreateCommand())
            {
                command.CommandText = "PRAGMA quick_check;";
                var quick = Convert.ToString(await command.ExecuteScalarAsync());
                backupOk = string.Equals(quick, "ok", StringComparison.OrdinalIgnoreCase);
                Console.WriteLine($"نسخة قبل الترقية: {(SizeMb(backup)).ToString("N0", CultureInfo.InvariantCulture)} ميجا · quick_check={quick}");
            }

            foreach (var column in before)
            {
                await using var command = check.CreateCommand();
                command.CommandText = $"SELECT TOTAL(CAST(\"{column.Column}\" AS REAL)) FROM \"{column.Table}\"";
                var value = await command.ExecuteScalarAsync();
                if (value is null or DBNull) continue;
                var sum = Convert.ToDecimal(value, CultureInfo.InvariantCulture);
                if (Math.Abs(sum - (column.Sum ?? 0m)) < 0.005m) backupSums++;
            }
        }

        if (outJson is not null)
            await File.WriteAllTextAsync(outJson, JsonSerializer.Serialize(new
            {
                database = full, sizeMb = Math.Round(SizeMb(full), 1), upgradeMs = sw.ElapsedMilliseconds,
                steps = result.Value.Steps, backup, backupQuickCheckOk = backupOk,
                backupColumnsMatching = backupSums, columnsChecked = before.Count, maxDiff = worst, columns = rows
            }, new JsonSerializerOptions { WriteIndented = true }));

        Console.WriteLine($"أعمدة النسخة الاحتياطية المطابقة: {backupSums}/{before.Count}");
        Environment.ExitCode = worst == 0m && backupOk && backupSums == before.Count ? 0 : 1;
    }

    private static async Task<List<(string Table, string Column, decimal? Sum)>> DecimalSumsAsync(AppDbContext db)
    {
        var targets = db.Model.GetEntityTypes()
            .Where(e => e.GetTableName() is not null)
            .GroupBy(e => e.GetTableName()!)
            .ToDictionary(g => g.Key, g => g.SelectMany(e => e.GetProperties())
                .Where(p => p.ClrType == typeof(decimal) || p.ClrType == typeof(decimal?))
                .Select(p => p.GetColumnName()).Distinct(StringComparer.OrdinalIgnoreCase).ToList());

        var sums = new List<(string, string, decimal?)>();
        var connection = db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open) await connection.OpenAsync();

        foreach (var (table, columns) in targets)
        {
            foreach (var column in columns)
            {
                await using var typeCommand = connection.CreateCommand();
                typeCommand.CommandText = $"SELECT type FROM pragma_table_info('{table}') WHERE name = '{column}'";
                var type = Convert.ToString(await typeCommand.ExecuteScalarAsync());
                if (string.IsNullOrEmpty(type)) continue;

                await using var command = connection.CreateCommand();
                command.CommandText = type.StartsWith("INTEGER", StringComparison.OrdinalIgnoreCase)
                    ? $"SELECT TOTAL(\"{column}\") / 10000.0 FROM \"{table}\""
                    : $"SELECT TOTAL(CAST(\"{column}\" AS REAL)) FROM \"{table}\"";
                var value = await command.ExecuteScalarAsync();
                sums.Add((table, column, value is null or DBNull ? null : Convert.ToDecimal(value, CultureInfo.InvariantCulture)));
            }
        }

        return sums;
    }

    // ================= القياسات =================

    /// <summary>تجارب استعلامات مجمّعة في القاعدة — بنقيس الترجمة والسرعة قبل ما نغيّر الخدمة.</summary>
    private static async Task ExperimentAsync(IServiceProvider sp)
    {
        var db = sp.GetRequiredService<AppDbContext>();
        var today = DateOnly.FromDateTime(DateTime.Today);

        await TryAsync("SUM قيمة المخزون (double في SQL)", async () =>
        {
            var value = await db.StockBalances
                .Join(db.Items, b => b.ItemId, i => i.Id,
                    (b, i) => new { b.Qty, WarehouseCost = b.AvgCost, ItemCost = i.AvgCost })
                .Select(x => (double)x.Qty * (double)(x.WarehouseCost ?? x.ItemCost))
                .SumAsync();
            return value;
        });

        await TryAsync("عدد الأصناف تحت الحد الأدنى (SQL)", async () =>
        {
            var count = await db.StockBalances
                .Join(db.Items, b => b.ItemId, i => i.Id, (b, i) => new { b.Qty, i.MinQty })
                .CountAsync(x => x.MinQty > 0 && (double)x.Qty < (double)x.MinQty);
            return count;
        });

        await TryAsync("متأخرات مجمّعة بالعميل (SQL)", async () =>
        {
            var rows = await db.Invoices
                .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.DueDate != null && i.DueDate < today)
                .GroupBy(i => i.CustomerId)
                .Select(g => new
                {
                    CustomerId = g.Key,
                    Outstanding = g.Sum(i => (double)i.Total - (double)i.PaidAmount),
                    Count = g.Count()
                })
                .OrderByDescending(x => x.Outstanding)
                .Take(20)
                .ToListAsync();
            return rows.Count;
        });

        await TryAsync("صافي حركة المخزن (SQL)", async () =>
        {
            var from = LocalDayRange.StartUtc(today.AddMonths(-1));
            var to = LocalDayRange.EndUtcInclusive(today);
            var value = await db.StockMovements
                .Where(m => m.CreatedAt >= from && m.CreatedAt <= to)
                .Select(m => (double)m.TotalCost * (m.MovementType == "out" ? -1 : 1))
                .SumAsync();
            return value;
        });

        await TryAsync("إجمالي المخزون: SUM(Qty*COALESCE) في SQL", async () =>
        {
            var value = await db.StockBalances
                .Join(db.Items, b => b.ItemId, i => i.Id, (b, i) => new { b.Qty, WarehouseCost = b.AvgCost, ItemCost = i.AvgCost })
                .Select(x => (double)x.Qty * (double)(x.WarehouseCost ?? x.ItemCost))
                .SumAsync();
            return value;
        });

        await TryAsync("إجمالي المخزون: أرصدة ليها تكلفة بس (بدون join)", async () =>
        {
            var value = await db.StockBalances
                .Where(b => b.AvgCost != null)
                .Select(b => (double)b.Qty * (double)b.AvgCost!)
                .SumAsync();
            return value;
        });

        await TryAsync("إجمالي المخزون: أرصدة بدون تكلفة (join)", async () =>
        {
            var value = await db.StockBalances
                .Where(b => b.AvgCost == null)
                .Join(db.Items, b => b.ItemId, i => i.Id, (b, i) => new { b.Qty, i.AvgCost })
                .Select(x => (double)x.Qty * (double)x.AvgCost)
                .SumAsync();
            return value;
        });

        await TryAsync("إجمالي المخزون بنفس كود الشاشة (decimal)", async () =>
        {
            var q = db.StockBalances
                .Join(db.Items, b => b.ItemId, i => i.Id, (b, i) => new { b.Qty, WarehouseAvgCost = b.AvgCost, ItemAvgCost = i.AvgCost, i.MinQty, i.IsDeleted, i.Sku, i.Name, i.Id })
                .Where(x => !x.IsDeleted);
            // / 1m إلزامية: ضرب عمودين عشريين جوه SQL بيطلع ×١٠^٤ بعد المحوّل — نفس قاعدة InventoryService.StockValueAsync.
            var total = await q.SumAsync(x => (decimal?)(x.Qty * (x.WarehouseAvgCost ?? x.ItemAvgCost) / 1m));
            var notAvailable = await q.CountAsync(x => x.Qty <= 0m || (x.MinQty > 0m && x.Qty < x.MinQty));
            return total;
        });

        await TryAsync("صفحة المخزون: join + OrderBy(Sku) + Take(50)", async () =>
        {
            var rows = await db.StockBalances
                .Join(db.Items, b => b.ItemId, i => i.Id, (b, i) => new { b.ItemId, i.Sku, i.Name, b.Qty, i.AvgCost })
                .OrderBy(x => x.Sku).Skip(0).Take(50).ToListAsync();
            return rows.Count;
        });

        await TryAsync("صفحة المخزون: join بدون ترتيب + Take(50)", async () =>
        {
            var rows = await db.StockBalances
                .Join(db.Items, b => b.ItemId, i => i.Id, (b, i) => new { b.ItemId, i.Sku, i.Name, b.Qty, i.AvgCost })
                .Take(50).ToListAsync();
            return rows.Count;
        });

        await TryAsync("صفحة المخزون: OrderBy(Sku) على الأصناف لوحدها", async () =>
        {
            var rows = await db.Items.OrderBy(i => i.Sku).Skip(0).Take(50).Select(i => new { i.Id, i.Sku }).ToListAsync();
            return rows.Count;
        });

        await TryAsync("COUNT(*) StockBalances (بدون join)", async () =>
            await db.StockBalances.CountAsync());

        await TryAsync("SUM(Qty as double) StockBalances (بدون join)", async () =>
            await db.StockBalances.Select(b => (double)b.Qty).SumAsync());

        await TryAsync("JOIN + COUNT فقط (بدون cast)", async () =>
            await db.StockBalances.Join(db.Items, b => b.ItemId, i => i.Id, (b, i) => new { b.Id }).CountAsync());

        await TryAsync("JOIN + COUNT على MinQty>0", async () =>
            await db.StockBalances.Join(db.Items, b => b.ItemId, i => i.Id, (b, i) => new { b.Qty, i.MinQty })
                .CountAsync(x => x.MinQty > 0));

        await TryAsync("خامات حرجة: فلتر الاسم في SQL", async () =>
        {
            var rows = await db.StockBalances
                .Join(db.Items, b => b.ItemId, i => i.Id,
                    (b, i) => new { i.Id, i.Name, b.Qty, b.WarehouseId })
                .Where(x => x.Name.Contains("قماش") || x.Name.Contains("حبر") || x.Name.Contains("ورق"))
                .GroupBy(x => x.Id)
                .Select(g => new { Id = g.Key, Qty = g.Sum(x => (double)x.Qty) })
                .ToListAsync();
            return rows.Count;
        });
    }

    private static async Task TryAsync<T>(string name, Func<Task<T>> run)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            var value = await run();
            watch.Stop();
            Console.WriteLine($"  {name}: {watch.Elapsed.TotalMilliseconds.ToString("N0", CultureInfo.InvariantCulture)}ms · {value}");
        }
        catch (Exception ex)
        {
            watch.Stop();
            Console.WriteLine($"  {name}: فشل — {ex.GetType().Name}: {ex.Message.Split('\n')[0]}");
        }
    }

    private static async Task RunProbesAsync(IServiceProvider root, bool sections)
    {
        var inventory = root.GetRequiredService<InventoryQueryService>();
        var parties = root.GetRequiredService<PartiesQueryService>();
        var sales = root.GetRequiredService<SalesService>();
        var dashboard = root.GetRequiredService<DashboardService>();
        var insights = root.GetRequiredService<HomeInsightsService>();
        var clock = root.GetRequiredService<IClock>();

        var today = clock.Today;
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var yearStart = new DateOnly(today.Year, 1, 1);

        await ProbeAsync("المخزون/الأصناف (٥٠ صف)", async () =>
            (await inventory.LoadAsync(new InventoryFilter(null, null, null, 1, 50))).Rows.Count);

        await ProbeAsync("المخزون — بحث نصي", async () =>
            (await inventory.LoadAsync(new InventoryFilter("صنف 1", null, null, 1, 50))).Rows.Count);

        await ProbeAsync("العملاء (٥٠ صف)", async () =>
            (await parties.LoadAsync(new PartiesFilter("customer", null, false, 1, 50))).Rows.Count);

        await ProbeAsync("الموردون (٥٠ صف)", async () =>
            (await parties.LoadAsync(new PartiesFilter("supplier", null, false, 1, 50))).Rows.Count);

        await ProbeAsync("فواتير الشهر (٥٠ صف)", async () =>
            (await sales.SalesOverviewAsync(monthStart, today, null, null, 1, 50)).Rows.Count);

        await ProbeAsync("فواتير السنة (٥٠ صف)", async () =>
            (await sales.SalesOverviewAsync(yearStart, today, null, null, 1, 50)).Rows.Count);

        await ProbeAsync("الرئيسية (DashboardService)", async () =>
        {
            var snapshot = await dashboard.LoadAsync();
            return snapshot.Orders.Count + snapshot.ProductionWeek.Count + snapshot.Shortages.Count;
        });

        await ProbeAsync("ملخص الرئيسية (HomeInsights)", async () =>
        {
            var overview = await insights.LoadOverviewAsync();
            return overview.Kpis is null ? 0 : 1;
        });

        await ProbeAsync("أعمار ديون العملاء", async () =>
            (await sales.AgingAsync("customer", today)).Rows.Count);

        if (!sections) return;

        // تفصيل أجزاء شاشة الرئيسية: أي جزء واخد الوقت الحقيقي (القياس قبل التحسين).
        await SectionAsync("Home · KPIs", async () => (await insights.LoadKpisAsync(today, monthStart, default)) is null ? 0 : 1);
        await SectionAsync("Home · متأخرات", async () => (await insights.LoadOverdueAsync(today)).Count);
        await SectionAsync("Home · الخزينة", async () => (await insights.LoadTreasuryAsync(today)) is null ? 0 : 1);
        await SectionAsync("Home · الهدف", async () => (await insights.LoadGoalAsync(today)) is null ? 0 : 1);
        await SectionAsync("Home · العمليات", async () => (await insights.LoadOperationsAsync()).Count);
        await SectionAsync("Home · خامات حرجة", async () => (await insights.LoadCriticalMaterialsAsync(today)).Count);
        await SectionAsync("Home · التنبيهات", async () => (await insights.LoadAlertsAsync()).Count);
        await SectionAsync("Home · كروت", async () => (await insights.LoadCardPreferencesAsync()).Count);
        await SectionAsync("Home · الملخص كامل", async () => (await insights.LoadOverviewAsync()) is null ? 0 : 1);
    }

    private static async Task SectionAsync(string name, Func<Task<int>> run)
    {
        var cold = await OnceAsync(run);
        var warm = await OnceAsync(run);
        Probes.Add(new Probe(name, cold.ms, warm.ms, warm.rows));
        Console.WriteLine($"  {name}: بارد {cold.ms.ToString("N0", CultureInfo.InvariantCulture)}ms · دافي {warm.ms.ToString("N0", CultureInfo.InvariantCulture)}ms · {warm.rows}");
    }


    /// <summary>
    /// وسيط كل قياس على التكرارات + المدى (أقل/أكبر). الوسيط هو الرقم اللي بيتقارن بيه،
    /// والمدى بيوري لو الفرق بين تشغيلين أكبر من الفرق اللي بنقيسه.
    /// </summary>
    private static List<Probe> Aggregate()
    {
        var result = new List<Probe>();
        var names = RepeatRuns.SelectMany(r => r.Select(p => p.Name)).Distinct();
        foreach (var name in names)
        {
            var cold = RepeatRuns.SelectMany(r => r.Where(p => p.Name == name)).Select(p => p.ColdMs).OrderBy(x => x).ToList();
            var warm = RepeatRuns.SelectMany(r => r.Where(p => p.Name == name)).Select(p => p.WarmMs).OrderBy(x => x).ToList();
            var rows = RepeatRuns.SelectMany(r => r.Where(p => p.Name == name)).Select(p => p.Rows).DefaultIfEmpty(0).Max();
            if (cold.Count == 0) continue;
            var coldMedian = cold[cold.Count / 2];
            var warmMedian = warm[warm.Count / 2];
            result.Add(new Probe(name, coldMedian, warmMedian, rows));
            Ranges[name] = (cold.First(), cold.Last(), warm.First(), warm.Last());
        }

        return result;
    }

    private static async Task ProbeAsync(string name, Func<Task<int>> run)
    {
        var cold = await OnceAsync(run);
        var warm = await OnceAsync(run);
        Probes.Add(new Probe(name, cold.ms, warm.ms, warm.rows));
        Console.WriteLine($"  {name}: بارد {cold.ms.ToString("N0", CultureInfo.InvariantCulture)}ms · دافي {warm.ms.ToString("N0", CultureInfo.InvariantCulture)}ms · {warm.rows} صف");
    }

    private static async Task<(double ms, int rows)> OnceAsync(Func<Task<int>> run)
    {
        GC.Collect();
        var watch = Stopwatch.StartNew();
        var rows = await run();
        watch.Stop();
        return (watch.Elapsed.TotalMilliseconds, rows);
    }

    private static async Task WithScopeAsync(string connectionString, Func<IServiceProvider, Task> body)
    {
        using var provider = Build(connectionString, validate: false);
        using var scope = provider.CreateScope();
        SignIn(scope.ServiceProvider);
        await body(scope.ServiceProvider);
        ClearPools();
    }

    private static async Task<(double upgrade, double seed)> MeasureRestartAsync(string connectionString, string dbPath)
    {
        using var provider = Build(connectionString, validate: false);
        using var scope = provider.CreateScope();
        SignIn(scope.ServiceProvider);
        var upgrader = scope.ServiceProvider.GetRequiredService<DatabaseUpgradeService>();
        var seeder = scope.ServiceProvider.GetRequiredService<DbSeeder>();

        var upgrade = await TimedAsync("فحص الترقية (قاعدة موجودة)", async () =>
        {
            var result = await upgrader.UpgradeAsync(DatabaseUpgradeService.DefaultBackupFolder(dbPath));
            return result.IsSuccess ? (result.Value.Skipped ? "محدثة" : "اترقّت") : "فشل";
        });

        var seed = await TimedAsync("التهيئة (DbSeeder) — كل فتح", async () =>
        {
            await seeder.SeedAsync();
            return "تم";
        });

        return (upgrade, seed);
    }

    private static ServiceProvider Build(string connectionString, bool validate)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure(connectionString);
        // الشل بيوفّر IActivityTrail (AddAllamErpUi) — هنا بديل بسيط عشان الحاوية تتقفل.
        services.AddSingleton<IActivityTrail, NullTrail>();
        services.AddScoped<HomeInsightsService>();
        services.AddScoped<AllamErp.Application.Abstractions.IInsightsDbContext>(
            sp => sp.GetRequiredService<AppDbContext>());
        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = validate,
            ValidateOnBuild = validate
        });
    }

    private sealed class NullTrail : IActivityTrail
    {
        private readonly List<string> _steps = new();

        public void Record(string step)
        {
            lock (_steps)
            {
                _steps.Add(step);
                if (_steps.Count > 50) _steps.RemoveAt(0);
            }
        }

        public IReadOnlyList<string> Recent(int count = 20)
        {
            lock (_steps) return _steps.TakeLast(count).ToList();
        }

        public void Clear()
        {
            lock (_steps) _steps.Clear();
        }
    }

    private static void SignIn(IServiceProvider sp)
    {
        var user = sp.GetRequiredService<ICurrentUser>();
        user.SignIn(new SessionUser
        {
            UserId = 1,
            UserName = "admin",
            FullName = "قياس الأداء",
            RoleName = "مدير النظام",
            CanViewCost = true,
            Permissions = typeof(Modules).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.FieldType == typeof(string))
                .Select(f => (string)f.GetValue(null)!)
                .ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
        });
    }

    // ================= توليد البيانات =================

    private static async Task FillAsync(AppDbContext db, string dbPath, int targetMb, int invoiceCount, string[] args)
    {
        Console.WriteLine($"  توليد بيانات لحد {targetMb} ميجا…");

        var customerCount = int.TryParse(Arg(args, "--customers"), out var cu) ? cu : 5_000;
        var itemCount = int.TryParse(Arg(args, "--items"), out var it) ? it : 20_000;

        var customers = await BulkAsync(db, "Customers", customerCount, new Dictionary<string, int>());
        var suppliers = await BulkAsync(db, "Suppliers", 400, new Dictionary<string, int>());
        var items = await BulkAsync(db, "Items", itemCount, new Dictionary<string, int>());

        var warehouses = await db.Warehouses.CountAsync(w => !w.IsDeleted);
        var ranges = new Dictionary<string, int>
        {
            ["Customers"] = customers,
            ["Suppliers"] = suppliers,
            ["Items"] = items,
            ["Warehouses"] = warehouses
        };

        // الأب اللي الدفع والتخزين بيشاوروا عليه: العدد الحقيقي مش ٨ المفترضة.
        // من غير السطور دي، `FK_InvoicePayments_CashBoxes_CashBoxId` (جاي من هجرة
        // MoneyAndInventoryForeignKeys) بيرفض أول صف: الخزنة واحدة والكود بيولّد ٢..٨.
        foreach (var principal in new[]
                 {
                     "CashBoxes", "Cheques", "JournalEntries", "Vouchers", "Employees",
                     "ProductionOrders", "PurchaseOrders", "CreditNotes", "Expenses",
                 })
        {
            var count = await CountRowsAsync(db, principal);
            if (count >= 0) ranges[principal] = count;
        }

        var invoices = await BulkAsync(db, "Invoices", invoiceCount, ranges);
        await BulkAsync(db, "InvoiceLines", invoiceCount * 3, new Dictionary<string, int>(ranges) { ["Invoices"] = invoices });

        // أوامر التشغيل: من غيرها ٦ شاشات (جدول المراحل · أوامر الأقسام · الخياطة · السِلك ·
        // تكلفة الأمر · ربحية الأمر) بتتقاس على صفر صفوف — والرقم اللي بيطلع منها مش رقم.
        await BulkAsync(db, "ProductionOrders", 4_000, ranges);

        // أرصدة المخزون: كل صنف في كل مخزن — دي اللي شاشة المخزون بتقراها.
        await BulkAsync(db, "StockBalances", items * Math.Max(1, warehouses), ranges);
        await BulkAsync(db, "StockMovements", 50_000, ranges);

        Console.WriteLine($"  بعد الفواتير: {(SizeMb(dbPath)).ToString("N0", CultureInfo.InvariantCulture)} ميجا");

        var total = 50_000;
        while (SizeMb(dbPath) < targetMb)
        {
            await BulkAsync(db, "StockMovements", 100_000, ranges);
            total += 100_000;
            Console.WriteLine($"  حركات مخزون: {total.ToString("N0", CultureInfo.InvariantCulture)} · الحجم {(SizeMb(dbPath)).ToString("N0", CultureInfo.InvariantCulture)} ميجا");
            if (total > 20_000_000) break;
        }

        var counts = $"أصناف {items.ToString("N0", CultureInfo.InvariantCulture)} · عملاء {customers.ToString("N0", CultureInfo.InvariantCulture)} · فواتير {invoices.ToString("N0", CultureInfo.InvariantCulture)} · حركات {total.ToString("N0", CultureInfo.InvariantCulture)} · مخازن {warehouses}";
        Phases.Add(new Phase("توليد البيانات", 0, counts + $" · {(SizeMb(dbPath)).ToString("N0", CultureInfo.InvariantCulture)} ميجا"));
        Console.WriteLine($"  {counts} · {(SizeMb(dbPath)).ToString("N0", CultureInfo.InvariantCulture)} ميجا");
    }

    /// <summary>عدد صفوف جدول بالاسم، أو -1 لو الجدول مش موجود في الموديل.</summary>
    private static async Task<int> CountRowsAsync(AppDbContext db, string table)
    {
        try
        {
            var value = await db.Database
                .SqlQueryRaw<long>($"SELECT COUNT(*) AS \"Value\" FROM {Quote(table)}")
                .FirstAsync();
            return (int)value;
        }
        catch (Exception)
        {
            return -1;
        }
    }

    /// <summary>
    /// إدخال صفوف بـSQL واحد (WITH RECURSIVE) — أسرع بكتير من تمرير باراميتر لكل صف،
    /// وبيستخدم نفس أعمدة الموديل فمفيش أسماء مكتوبة بإيد.
    /// </summary>
    private static async Task<int> BulkAsync(AppDbContext db, string table, int rows, Dictionary<string, int> ranges)
    {
        if (rows <= 0) return 0;

        var entity = db.Model.GetEntityTypes().FirstOrDefault(e => e.GetTableName() == table)
                     ?? throw new InvalidOperationException($"مفيش جدول اسمه {table}");

        var fkByProperty = entity.GetForeignKeys()
            .SelectMany(fk => fk.Properties.Select(p => (Property: p, Principal: fk.PrincipalEntityType)))
            .ToDictionary(x => x.Property.Name, x => x.Principal);

        var columns = entity.GetProperties()
            .Where(p => !(p.IsPrimaryKey() && p.ValueGenerated == ValueGenerated.OnAdd))
            .Where(p => p.GetColumnName() is not null)
            .ToList();

        if (columns.Count == 0) return 0;

        var expressions = columns.Select(c => ExprFor(c, fkByProperty, ranges)).ToList();

        if (table == "StockBalances" && ranges.TryGetValue("Warehouses", out var warehouseCount) && warehouseCount > 0)
        {
            // مفتاح فريد (ItemId, WarehouseId): كل صنف مرة واحدة في كل مخزن.
            var itemIndex = columns.FindIndex(c => c.Name == "ItemId");
            var warehouseIndex = columns.FindIndex(c => c.Name == "WarehouseId");
            // i بيبدأ من ١، فالقسمة المباشرة بتطلّع صنف زيادة عن العدد (1600/8+1=201) وتكسر
            // FK_StockBalances_Items_ItemId. الطرح قبل القسمة بيخلي المدى 1..items بالظبط.
            if (itemIndex >= 0) expressions[itemIndex] = $"(((i - 1) / {warehouseCount}) + 1)";
            if (warehouseIndex >= 0) expressions[warehouseIndex] = $"((i % {warehouseCount}) + 1)";
        }

        if (table == "ProductionOrders")
        {
            // أوامر التشغيل: ٦ شاشات بتقراها، والمولّد ماكانش بيعملها خالص — فالشاشات دي
            // كانت بتتقاس على صفر صفوف. المفردات هنا من البرنامج نفسه (Status/Mode/Department)،
            // والأرقام متماسكة: السعر أعلى من التكلفة، والكمية في مدى مصنع حقيقي.
            var status = columns.FindIndex(c => c.Name == "Status");
            if (status >= 0)
                expressions[status] =
                    "CASE WHEN i % 5 = 0 THEN 'closed' WHEN i % 3 = 0 THEN 'in_progress' " +
                    "WHEN i % 11 = 0 THEN 'delivered' ELSE 'new' END";
            var mode = columns.FindIndex(c => c.Name == "ProductionMode");
            if (mode >= 0) expressions[mode] = "CASE WHEN i % 3 = 0 THEN 'full' ELSE 'cmt' END";
            // OrderBase.Mode (enum OperationMode) عمود NOT NULL مخزّن كرقم: 0 لحسابي · 1 طباعة للغير ·
            // 2 تصنيع للغير. نسيانه كان بيوقف توليد قاعدة المصنع كله:
            // SQLite Error 19: NOT NULL constraint failed: ProductionOrders.Mode
            var opMode = columns.FindIndex(c => c.Name == "Mode");
            if (opMode >= 0)
                expressions[opMode] = "CASE WHEN i % 4 = 0 THEN 0 WHEN i % 3 = 0 THEN 1 ELSE 2 END";
            var department = columns.FindIndex(c => c.Name == "Department");
            if (department >= 0) expressions[department] = "CASE WHEN i % 4 = 0 THEN 'printing' ELSE 'sewing' END";
            var qty = columns.FindIndex(c => c.Name == "Qty");
            if (qty >= 0) expressions[qty] = "((i % 1950) + 50)";
            // الأعمدة المالية بوحدة ١٠^-٤ زي باقي المولّد.
            var salePrice = columns.FindIndex(c => c.Name == "SalePrice");
            if (salePrice >= 0) expressions[salePrice] = "CAST((((i % 180) + 20) * 10000) AS INTEGER)";
            var estimated = columns.FindIndex(c => c.Name == "EstimatedCost");
            if (estimated >= 0) expressions[estimated] = "CAST((((i % 180) + 12) * 10000) AS INTEGER)";
            var actualCost = columns.FindIndex(c => c.Name == "ActualCost");
            if (actualCost >= 0) expressions[actualCost] = "CAST((((i % 180) + 14) * 10000) AS INTEGER)";
            var orderDate = columns.FindIndex(c => c.Name == "OrderDate");
            if (orderDate >= 0) expressions[orderDate] = "date('now', '-' || (i % 730) || ' days')";
            var dueDate = columns.FindIndex(c => c.Name == "DueDate");
            if (dueDate >= 0) expressions[dueDate] = "date('now', '-' || (i % 730) || ' days', '+30 days')";
        }

        if (table == "Invoices")
        {
            // القيد CK_Invoices_Total: Total = Subtotal + AdditionAmount + VatAmount.
            var subtotal = columns.FindIndex(c => c.Name == "Subtotal");
            var total = columns.FindIndex(c => c.Name == "Total");
            var addition = columns.FindIndex(c => c.Name == "AdditionAmount");
            var vat = columns.FindIndex(c => c.Name == "VatAmount");
            var paid = columns.FindIndex(c => c.Name == "PaidAmount");
            if (subtotal >= 0 && total >= 0)
            {
                // إجمالي فاتورة بحجم مطبعة: ٢٠٠–٥٬٠٠٠ جنيه (الأعمدة المالية بوحدة ١٠^-٤).
                // قبل كده كان ٠٫٠٥–٩٠ جنيه، فكل شاشة كانت بتعرض أرقام عبثية.
                expressions[subtotal] = "(((i * 37) % 48000000) + 2000000)";
                // تواريخ الفواتير موزّعة على سنتين، والاستحقاق بعدها ٣٠ يوم — فالأعمار
                // بتطلع من ٠ لأكتر من ١٢٠ يوم بدل ما تكون كلها متأخرة بنفس المقدار.
                if (addition >= 0) expressions[addition] = "0";
                if (vat >= 0) expressions[vat] = "0";
                expressions[total] = expressions[subtotal];
                // ١٥٪ بس مفتوحة — مصنع حقيقي مش ٨٥٪ من فواتيره متأخرة. الباقي مدفوع.
                if (paid >= 0) expressions[paid] = "CASE WHEN i % 20 < 17 THEN " + expressions[subtotal] + " ELSE 0 END";

                // تاريخ استحقاق حقيقي (فاتورة + ٣٠ يوم) بدل ما يكون نفس تاريخ الفاتورة.
                // العملة الأساسية: سعر صرف ١٫٠ — القيمة العشوائية في العمود ده كانت بتخلي
                // قيمة الفاتورة بالعملة الأساسية رقم فلكي، فكل الفواتير تطلع «مفتوحة».
                var fx = columns.FindIndex(c => c.Name == "FxRate");
                if (fx >= 0) expressions[fx] = "10000";
                var currency = columns.FindIndex(c => c.Name == "CurrencyCode");
                if (currency >= 0) expressions[currency] = "'EGP'";
                var due = columns.FindIndex(c => c.Name == "DueDate");
                if (due >= 0) expressions[due] = "date('now', '-' || (i % 730) || ' days', '+30 days')";
            }
        }

        var columnList = string.Join(", ", columns.Select(c => Quote(c.GetColumnName()!)));
        var sql = $"WITH RECURSIVE seq(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM seq WHERE i < {rows}) " +
                  $"INSERT INTO {Quote(table)} ({columnList}) SELECT {string.Join(", ", expressions)} FROM seq";

        await db.Database.ExecuteSqlRawAsync(sql);
        db.ChangeTracker.Clear();

        if (table == "Invoices")
        {
            // دفعات على الفواتير: كل فاتورة ثالثة مدفوعة بالكامل، وكل خامسة مدفوعة ٤٠٪.
            // من غير السطور دي مسار الدفعات في محرك الأعمار (InvoicePaymentLedger) بيتقاس
            // على قاعدة مفيهاش ولا دفعة — وده مش حال أي مطبعة.
            var paymentColumns = db.Model.GetEntityTypes()
                .FirstOrDefault(e => e.GetTableName() == "InvoicePayments")?
                .GetProperties()
                .Where(p => !(p.IsPrimaryKey() && p.ValueGenerated == ValueGenerated.OnAdd))
                .Where(p => p.GetColumnName() is not null)
                .ToList();
            if (paymentColumns is { Count: > 0 })
            {
                // المفاتيح الأجنبية بتتقرا من **InvoicePayments** نفسها. قبل كده كانت بتتقرا من
                // Invoices، فالأعمدة CashBoxId/ChequeId/JournalEntryId/VoucherId مكانتش معروفة
                // كـFK ووقعت على فرع الأرقام العام ((i%1000)+1) — وكسرت
                // FK_InvoicePayments_CashBoxes_CashBoxId (الخزنة واحدة بس).
                var paymentEntity = db.Model.GetEntityTypes()
                    .FirstOrDefault(e => e.GetTableName() == "InvoicePayments");
                var paymentFk = paymentEntity is null
                    ? new Dictionary<string, IEntityType>()
                    : paymentEntity.GetForeignKeys()
                        .SelectMany(fk => fk.Properties.Select(prop => (prop.Name, fk.PrincipalEntityType)))
                        .ToDictionary(x => x.Name, x => x.PrincipalEntityType);

                string Pay(string name, string sqlText, string fallback)
                {
                    var column = paymentColumns.FirstOrDefault(c => c.Name == name);
                    return column is null ? fallback : sqlText;
                }
                var invoiceTotal = "(((i * 37) % 48000000) + 2000000)";
                var paymentValues = paymentColumns.Select(c => c.Name switch
                {
                    "InvoiceId" => "i",
                    "PaymentDate" => "date('now', '-' || (i % 700) || ' days')",
                    "Amount" => $"CASE WHEN i % 20 < 17 THEN {invoiceTotal} ELSE CAST({invoiceTotal} * 0.4 AS INTEGER) END",
                    "BaseAmount" => $"CASE WHEN i % 20 < 17 THEN {invoiceTotal} ELSE CAST({invoiceTotal} * 0.4 AS INTEGER) END",
                    "FxRate" => "10000",
                    "Method" => "'cash'",
                    "CurrencyCode" => "'EGP'",
                    "CreatedAt" => "datetime('now')",
                    _ => ExprFor(c, paymentFk, ranges)
                }).ToList();
                var paymentColumnList = string.Join(", ", paymentColumns.Select(c => Quote(c.GetColumnName()!)));
                var paymentSql = $"WITH RECURSIVE seq(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM seq WHERE i < {rows}) " +
                                 $"INSERT INTO {Quote("InvoicePayments")} ({paymentColumnList}) " +
                                 $"SELECT {string.Join(", ", paymentValues)} FROM seq WHERE i % 20 < 17 OR i % 5 = 0";
                await db.Database.ExecuteSqlRawAsync(paymentSql);
                db.ChangeTracker.Clear();
            }
        }

        return rows;
    }

    private static string ExprFor(IProperty property, IReadOnlyDictionary<string, IEntityType> fkByProperty,
        IReadOnlyDictionary<string, int> ranges)
    {
        if (fkByProperty.TryGetValue(property.Name, out var principal))
        {
            var parent = principal.GetTableName() ?? "Warehouses";
            if (ranges.TryGetValue(parent, out var known))
            {
                // جدول أب فاضي: أي رقم بيكسر المفتاح الأجنبي — NULL لو العمود بيقبل، وإلا ١.
                if (known <= 0) return property.IsNullable ? "NULL" : "1";
                return $"((i % {known}) + 1)";
            }

            // مفيش عدّ للجدول الأب: الرقم المخمّن (٨) كان بيكسر المفاتيح الأجنبية الجديدة.
            return property.IsNullable ? "NULL" : "1";
        }

        var name = property.Name;
        var type = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;

        if (type == typeof(string))
        {
            if (name.Contains("Status", StringComparison.Ordinal))
                return "CASE WHEN i % 5 = 0 THEN 'partially_paid' WHEN i % 7 = 0 THEN 'draft' ELSE 'posted' END";
            if (name.Contains("MovementType", StringComparison.Ordinal)) return "CASE WHEN i % 2 = 0 THEN 'in' ELSE 'out' END";
            if (name.Contains("Kind", StringComparison.Ordinal)) return "'customer'";
            if (name.Contains("Unit", StringComparison.Ordinal)) return "'قطعة'";
            if (name.Contains("Number", StringComparison.Ordinal) || name.Contains("Code", StringComparison.Ordinal)
                || name.Contains("Sku", StringComparison.Ordinal))
                return "('B-' || printf('%07d', i))";
            if (name.Contains("Phone", StringComparison.Ordinal)) return "('0100' || printf('%07d', i))";
            if (name.Contains("Name", StringComparison.Ordinal)) return "('اسم تجريبي ' || i)";
            if (name.Contains("Reason", StringComparison.Ordinal) || name.Contains("Description", StringComparison.Ordinal))
                return "'بيانات قياس'";
            return "'قيمة'";
        }

        if (type == typeof(decimal))
        {
            // الأعمدة المالية على SQLite بقت عدد صحيح بوحدة ١٠^scale (محوّل في ModelConventions)،
            // فالتوليد لازم يكتب عدد صحيح بنفس الوحدة وإلا القراءة بترجع قيم مقطوعة.
            var scale = property.GetScale() ?? 4;
            var factor = (long)Math.Pow(10, scale);
            return $"CAST(((i % 900000) + 0.25) * {factor} AS INTEGER)";
        }
        if (type == typeof(double)) return "((i % 900000) + 0.5)";
        if (type == typeof(int)) return "((i % 1000) + 1)";
        if (type == typeof(long)) return "(i * 7)";
        if (type == typeof(bool)) return "0";
        if (type == typeof(DateOnly)) return "date('now', '-' || (i % 730) || ' days')";
        if (type == typeof(DateTime)) return "datetime('now', '-' || (i % 730) || ' days')";
        if (type == typeof(TimeOnly)) return "'09:00:00'";
        if (type == typeof(Guid)) return "lower(hex(randomblob(16)))";
        if (type == typeof(byte[])) return property.IsNullable ? "NULL" : "X'00'";
        return "NULL";
    }

    private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";

    // ================= أدوات =================

    private static double TimeSync(string name, Action action)
    {
        var watch = Stopwatch.StartNew();
        action();
        watch.Stop();
        Phases.Add(new Phase(name, Math.Round(watch.Elapsed.TotalMilliseconds, 1), ""));
        return watch.Elapsed.TotalMilliseconds;
    }

    private static async Task<double> TimedAsync(string name, Func<Task<string>> action)
    {
        var watch = Stopwatch.StartNew();
        var note = await action();
        watch.Stop();
        Phases.Add(new Phase(name, Math.Round(watch.Elapsed.TotalMilliseconds, 1), note));
        return watch.Elapsed.TotalMilliseconds;
    }

    private static MemoryPoint Point(string name)
    {
        var process = Process.GetCurrentProcess();
        return new MemoryPoint(name, Math.Round(GC.GetTotalMemory(false) / 1048576.0, 1),
            Math.Round(process.WorkingSet64 / 1048576.0, 1));
    }

    private static void ClearPools()
    {
        try { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); } catch { }
    }

    private static double SizeMb(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists) return 0;
            // WAL جنب القاعدة بيحسب ضمن الحجم الحقيقي
            var wal = new FileInfo(path + "-wal");
            return (file.Length + (wal.Exists ? wal.Length : 0)) / 1048576.0;
        }
        catch { return 0; }
    }

    private static void DeleteDb(string path)
    {
        ClearPools();
        foreach (var file in new[] { path, path + "-wal", path + "-shm" })
        {
            try { if (File.Exists(file)) File.Delete(file); } catch { }
        }
    }

    private static string? Arg(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    private static void Report(string dbPath, string? outJson)
    {
        var lines = new List<string>
        {
            $"# قياس أداء طبقة البيانات — {DateTime.Now:yyyy-MM-dd HH:mm}",
            "",
            $"القاعدة: {dbPath} · الحجم: {(SizeMb(dbPath)).ToString("N0", CultureInfo.InvariantCulture)} ميجا · {Environment.OSVersion} · {Environment.ProcessorCount} معالج",
            "",
            "## مراحل الإقلاع",
            "",
            "| المرحلة | الزمن (ms) | ملاحظات |",
            "|---|---:|---|"
        };

        foreach (var phase in Phases)
            lines.Add($"| {phase.Name} | {phase.Ms.ToString("N0", CultureInfo.InvariantCulture)} | {phase.Note} |");

        lines.Add("");
        lines.Add("## استعلامات الشاشات (بارد = أول فتح · دافي = فتح تاني)");
        lines.Add("");
        if (Ranges.Count > 0)
        {
            lines.Add($"الوسيط على {RepeatRuns.Count} تشغيلات — والمدى بين قوسين. **الوسيط هو الرقم اللي بيتقارن بيه.**");
            lines.Add("");
            lines.Add("| الشاشة | بارد (ms) | دافي (ms) | صفوف |");
            lines.Add("|---|---:|---:|---:|");
            foreach (var probe in Probes)
            {
                var range = Ranges.TryGetValue(probe.Name, out var r) ? r : default;
                lines.Add($"| {probe.Name} | {probe.ColdMs.ToString("N0", CultureInfo.InvariantCulture)} ({range.ColdMin.ToString("N0", CultureInfo.InvariantCulture)}–{range.ColdMax.ToString("N0", CultureInfo.InvariantCulture)}) | " +
                          $"{probe.WarmMs.ToString("N0", CultureInfo.InvariantCulture)} ({range.WarmMin.ToString("N0", CultureInfo.InvariantCulture)}–{range.WarmMax.ToString("N0", CultureInfo.InvariantCulture)}) | {probe.Rows} |");
            }
        }
        else
        {
            lines.Add("| الشاشة | بارد (ms) | دافي (ms) | صفوف |");
            lines.Add("|---|---:|---:|---:|");
            foreach (var probe in Probes)
                lines.Add($"| {probe.Name} | {probe.ColdMs.ToString("N0", CultureInfo.InvariantCulture)} | {probe.WarmMs.ToString("N0", CultureInfo.InvariantCulture)} | {probe.Rows} |");
        }

        lines.Add("");
        lines.Add("## الذاكرة");
        lines.Add("");
        lines.Add("| اللحظة | Managed (MB) | Working Set (MB) |");
        lines.Add("|---|---:|---:|");
        foreach (var point in Memory)
            lines.Add($"| {point.Name} | {point.ManagedMb.ToString("N1", CultureInfo.InvariantCulture)} | {point.WorkingSetMb.ToString("N1", CultureInfo.InvariantCulture)} |");

        var table = string.Join(Environment.NewLine, lines);
        Console.WriteLine();
        Console.WriteLine(table);

        if (string.IsNullOrWhiteSpace(outJson)) return;
        var payload = JsonSerializer.Serialize(new
        {
            at = DateTimeOffset.Now,
            database = dbPath,
            sizeMb = Math.Round(SizeMb(dbPath), 1),
            machine = new { os = Environment.OSVersion.ToString(), cpus = Environment.ProcessorCount },
            phases = Phases.Select(p => new { p.Name, ms = p.Ms, p.Note }),
            runs = RepeatRuns.Count,
            probes = Probes.Select(p => new
            {
                p.Name, coldMs = p.ColdMs, warmMs = p.WarmMs, p.Rows,
                coldRange = Ranges.TryGetValue(p.Name, out var r) ? new[] { r.ColdMin, r.ColdMax } : null,
                warmRange = Ranges.TryGetValue(p.Name, out var r2) ? new[] { r2.WarmMin, r2.WarmMax } : null
            }),
            memory = Memory.Select(m => new { m.Name, managedMb = m.ManagedMb, workingSetMb = m.WorkingSetMb })
        }, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

        File.WriteAllText(outJson, payload, Encoding.UTF8);
        Console.WriteLine($"كتب: {outJson}");
    }
}
