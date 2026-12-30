using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.AccountingBench;

/// <summary>
/// مقياس محرك الحسابات: بيبني قاعدة بثلاث سنوات مالية وحجم كبير، بيقيس كل شاشة من شاشات
/// القسم على الخدمة اللي الشاشة بتناديها (بارد + دافي)، وبيتحقق من صحة الأرقام مقابل SQL مستقل.
/// كل قياس بياخد DbContext جديد وله سقف زمن، عشان عملية بطيئة ما توقفش باقي الجدول.
/// الاستخدام: dotnet run --project tools/Allam.AccountingBench -- small|mid|full [/tmp/out.json]
/// </summary>
public static class Program
{
    private static readonly DateOnly From = Dataset.Start;
    private static readonly DateOnly To = Dataset.End;
    private static readonly TimeSpan MeasureTimeout = TimeSpan.FromSeconds(90);

    public static async Task<int> Main(string[] args)
    {
        var scale = args.ElementAtOrDefault(0) ?? "small";
        var outPath = args.ElementAtOrDefault(1) ?? $"/tmp/accounting-bench-{scale}.json";
        var profile = BenchProfile.Of(scale);
        var dbPath = $"/tmp/accounting-bench-{profile.Name}.db";
        var reuse = args.Contains("reuse") && File.Exists(dbPath);
        if (!reuse && File.Exists(dbPath)) File.Delete(dbPath);

        DbContextOptions<AppDbContext> options =
            new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={dbPath}").Options;
        AppDbContext OpenDb() => new(options);

        var seedWatch = Stopwatch.StartNew();
        var sql = new SqlSeeder(new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}").OpenAndReturn());
        Dataset dataset;
        await using (var db = OpenDb())
        {
            db.Database.EnsureCreated();
            db.ChangeTracker.Clear();
            dataset = new Dataset(db, sql, profile);
            if (!reuse)
            {
                await new DbSeeder(db, new Pbkdf2PasswordHasher(), new FixedClock()).SeedAsync();
                db.ChangeTracker.Clear();
                dataset.Seed();
            }
            else
            {
                dataset.LoadExisting();
            }
        }

        seedWatch.Stop();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        var dbBytes = new FileInfo(dbPath).Length;

        Console.WriteLine($"scale={profile.Name} factor={profile.Factor} seed={seedWatch.ElapsedMilliseconds}ms db={dbBytes / 1024 / 1024}MB");
        Console.WriteLine($"rows: entries={sql.Count("JournalEntries")} lines={sql.Count("JournalLines")} accounts={sql.Count("Accounts")} boxes={sql.Count("CashBoxes")} invoices={sql.Count("Invoices")} bills={sql.Count("SupplierBills")}");

        if (args.Contains("seedonly"))
        {
            Console.WriteLine("seed only — done");
            return 0;
        }

        // حساب وخزنة فيهم حركة فعلية — القياس على حساب فاضي مش بيقيس حاجة
        var firstAccount = (int)(sql.Scalar("SELECT AccountId FROM JournalLines GROUP BY AccountId ORDER BY COUNT(*) DESC LIMIT 1") ?? 0m);
        var firstBox = (int)(sql.Scalar("SELECT CashBoxId FROM Vouchers GROUP BY CashBoxId ORDER BY COUNT(*) DESC LIMIT 1") ?? 0m);
        var firstReconciliation = (int)(sql.Scalar("SELECT MIN(Id) FROM BankReconciliations") ?? 0m);
        var openPeriod = (int)(sql.Scalar("SELECT MIN(Id) FROM FiscalPeriods") ?? 0m);
        var measures = new List<Measure>();

        async Task Time(string key, string title, Func<Services, Task<int>> run)
        {
            var services = new Services(OpenDb());
            var cold = Stopwatch.StartNew();
            var rows = 0;
            var error = string.Empty;
            var task = run(services);
            var finished = await Task.WhenAny(task, Task.Delay(MeasureTimeout));
            cold.Stop();
            if (finished != task)
            {
                error = $"timeout>{MeasureTimeout.TotalSeconds:0}s";
            }
            else
            {
                try { rows = await task; }
                catch (Exception ex) { error = ex.GetType().Name + ": " + ex.Message; }
            }

            var warmMs = 0L;
            if (error.Length == 0)
            {
                var warm = Stopwatch.StartNew();
                var second = run(services);
                var done = await Task.WhenAny(second, Task.Delay(MeasureTimeout));
                warm.Stop();
                warmMs = warm.ElapsedMilliseconds;
                if (done != second) error = $"timeout>{MeasureTimeout.TotalSeconds:0}s (warm)";
                else
                {
                    try { rows = await second; }
                    catch (Exception ex) { error = "warm " + ex.GetType().Name + ": " + ex.Message; }
                }
            }

            services.Dispose();
            measures.Add(new Measure(key, title, rows, cold.ElapsedMilliseconds, warmMs, error));
            Console.WriteLine($"{key,-26} rows={rows,8} cold={cold.ElapsedMilliseconds,7}ms warm={warmMs,7}ms {(error.Length == 0 ? "" : "ERR " + error)}");
        }

        // ١) السندات — نفس استعلام الشاشة (آخر ٥٠ سند + أسماء الخزائن والأطراف)
        await Time("vouchers", "سندات القبض والصرف", async s =>
        {
            var vouchers = await s.Db.Vouchers.AsNoTracking()
                .OrderByDescending(v => v.VoucherDate).ThenByDescending(v => v.Id).Take(50).ToListAsync();
            var boxes = await s.Db.CashBoxes.AsNoTracking().Select(b => new { b.Id, b.Name }).ToListAsync();
            var customerIds = vouchers.Where(v => v.PartyType != "supplier" && v.PartyId != null)
                .Select(v => v.PartyId!.Value).Distinct().ToList();
            var supplierIds = vouchers.Where(v => v.PartyType == "supplier" && v.PartyId != null)
                .Select(v => v.PartyId!.Value).Distinct().ToList();
            var customers = customerIds.Count == 0
                ? new Dictionary<int, string>()
                : (await s.Db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id))
                    .Select(c => new { c.Id, c.Name }).ToListAsync()).ToDictionary(c => c.Id, c => c.Name);
            var suppliers = supplierIds.Count == 0
                ? new Dictionary<int, string>()
                : (await s.Db.Suppliers.AsNoTracking().Where(x => supplierIds.Contains(x.Id))
                    .Select(x => new { x.Id, x.Name }).ToListAsync()).ToDictionary(x => x.Id, x => x.Name);
            return vouchers.Count + boxes.Count + customers.Count + suppliers.Count;
        });

        // ٢) القيود اليدوية
        await Time("manual-journals", "القيود اليدوية", async s =>
            (await s.Manuals.ListAsync(To.AddMonths(-3), To, false)).Count);

        // ٣) دفتر الأستاذ — الشاشة بتحمّل كل الحسابات القابلة للترحيل الأول
        await Time("ledger-accounts", "دفتر الأستاذ: قائمة الحسابات", async s =>
            (await s.Section.PostableAccountsAsync()).Count);
        await Time("ledger", "دفتر الأستاذ: حركة حساب", async s =>
        {
            var statement = await s.Section.LedgerAsync(firstAccount, From, To);
            return statement?.Lines.Count ?? 0;
        });

        // ٤) ميزان المراجعة
        await Time("trial-balance", "ميزان المراجعة", async s =>
            (await s.Financial.TrialBalanceAsync(From, To)).Lines.Count);

        // ٥) قائمة الدخل
        await Time("income-statement", "قائمة الدخل", async s =>
        {
            var result = await s.Financial.IncomeStatementAsync(From, To);
            return result.Revenue.Lines.Count + result.Expenses.Lines.Count;
        });

        // ٦) الميزانية العمومية
        await Time("balance-sheet", "الميزانية العمومية", async s =>
        {
            var result = await s.Statements.BalanceSheetAsync(To);
            return result.Assets.Rows.Count + result.Liabilities.Rows.Count + result.Equity.Rows.Count;
        });

        // ٧) أعمار الديون
        await Time("debt-aging-customers", "أعمار ديون العملاء", async s =>
            (await s.Section.DebtAgingAsync("customer", To)).Rows.Count);
        await Time("debt-aging-suppliers", "أعمار ديون الموردين", async s =>
            (await s.Section.DebtAgingAsync("supplier", To)).Rows.Count);

        // ٨) التسوية البنكية
        await Time("bank-reconciliations", "التسوية البنكية: القائمة", async s =>
            (await s.Reconciliations.ListAsync()).Count);
        await Time("bank-reconciliation-lines", "التسوية البنكية: الحركات", async s =>
            (await s.Reconciliations.LinesAsync(firstReconciliation)).Count);

        // ٩) الشيكات
        await Time("cheques", "سجل الشيكات", async s =>
            (await s.Cheques.ListAsync(null, null, To.AddMonths(-6), To.AddMonths(6))).Count);

        // ١٠) الأصول
        await Time("fixed-assets", "الأصول والإهلاك", async s => (await s.Assets.ListAsync()).Count);

        // ١١) جرد الكاش
        await Time("cash-counts", "جرد وتسوية الكاش", async s =>
            (await s.CashCounts.ListAsync(To.AddMonths(-3), To, null)).Count);

        // ١٢) الخزائن
        await Time("cash-boxes", "الخزائن", async s => (await s.CashBoxes.ListAsync()).Count);
        await Time("cash-movements", "الخزائن: حركة خزينة", async s =>
            (await s.CashBoxes.MovementsAsync(firstBox, To.AddMonths(-2), To)).Count);

        // ١٣) الإقفال والإقرار الضريبي
        await Time("period-checklist", "إقفال الفترات: قائمة التحقق", async s =>
            (await s.Accounting.TrialBalanceAsync(From, To)).Count);
        await Time("vat-return", "إقرار ضريبة القيمة المضافة", async s =>
            (await s.Section.VatYearAsync(To.Year)).Months.Count);

        var checks = await ChecksAsync(OpenDb, sql, openPeriod, dataset);

        var result = new BenchResult(profile.Name, profile.Factor, seedWatch.ElapsedMilliseconds, dbBytes, measures, checks);
        var json = JsonSerializer.Serialize(result, new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
        await File.WriteAllTextAsync(outPath, json);
        Console.WriteLine($"json: {outPath}");

        Console.WriteLine();
        Console.WriteLine("| العملية | صفوف | بارد (ث) | دافي (ث) | الحكم |");
        Console.WriteLine("|---|---|---|---|---|");
        foreach (var m in measures)
        {
            var verdict = m.Error.Length > 0 ? "فشل" : m.ColdMs > 2000 ? "بطيء" : "تمام";
            Console.WriteLine($"| {m.Title} | {m.Rows} | {m.ColdMs / 1000.0:0.00} | {m.WarmMs / 1000.0:0.00} | {verdict} |");
        }

        Console.WriteLine();
        foreach (var c in checks)
            Console.WriteLine($"{(c.Passed ? "PASS" : "FAIL")} {c.Name}: expected={c.Expected} actual={c.Actual} {c.Note}");

        return checks.Any(c => !c.Passed) ? 1 : 0;
    }

    private static async Task<List<Check>> ChecksAsync(Func<AppDbContext> openDb, SqlSeeder sql, int openPeriod, Dataset dataset)
    {
        var checks = new List<Check>();
        using var services = new Services(openDb());

        void Check(string name, decimal expected, decimal actual, string note = "")
        {
            var ok = Math.Abs(expected - actual) < 0.05m;
            checks.Add(new Check(name, expected.ToString("0.##", CultureInfo.InvariantCulture),
                actual.ToString("0.##", CultureInfo.InvariantCulture), ok,
                ok ? note : "فرق " + (actual - expected).ToString("0.##", CultureInfo.InvariantCulture)));
        }

        try
        {
            var trial = await services.Financial.TrialBalanceAsync(From, To);
            var debit = trial.Lines.Sum(l => l.Debit);
            var credit = trial.Lines.Sum(l => l.Credit);
            Check("trial.balanced", debit, credit, "مدين = دائن");
            var sqlDebit = sql.Sum("JournalLines l JOIN JournalEntries e ON e.Id = l.JournalEntryId",
                $"WHERE e.IsPosted = 1 AND e.EntryDate >= '{From:yyyy-MM-dd}' AND e.EntryDate <= '{To:yyyy-MM-dd}'", "l.Debit") ?? 0m;
            Check("trial.debit-vs-ledger", sqlDebit, debit, "ميزان = مجاميع الأستاذ");
        }
        catch (Exception ex)
        {
            checks.Add(new Check("trial", "", "", false, ex.Message));
        }

        try
        {
            var income = await services.Financial.IncomeStatementAsync(From, To);
            var sqlRevenue = sql.Scalar($"""
                SELECT SUM(l.Credit - l.Debit) / 10000 FROM JournalLines l
                JOIN JournalEntries e ON e.Id = l.JournalEntryId
                JOIN Accounts a ON a.Id = l.AccountId
                WHERE e.IsPosted = 1 AND a.AccountType = 'revenue'
                  AND e.EntryDate >= '{From:yyyy-MM-dd}' AND e.EntryDate <= '{To:yyyy-MM-dd}'
                """) ?? 0m;
            var sqlExpenses = sql.Scalar($"""
                SELECT SUM(l.Debit - l.Credit) / 10000 FROM JournalLines l
                JOIN JournalEntries e ON e.Id = l.JournalEntryId
                JOIN Accounts a ON a.Id = l.AccountId
                WHERE e.IsPosted = 1 AND a.AccountType = 'expense'
                  AND e.EntryDate >= '{From:yyyy-MM-dd}' AND e.EntryDate <= '{To:yyyy-MM-dd}'
                """) ?? 0m;
            Check("income.revenue-vs-ledger", sqlRevenue, income.Revenue.Total);
            Check("income.expenses-vs-ledger", sqlExpenses, income.Expenses.Total);
        }
        catch (Exception ex)
        {
            checks.Add(new Check("income", "", "", false, ex.Message));
        }

        try
        {
            var sheet = await services.Statements.BalanceSheetAsync(To);
            Check("balance.assets-vs-liabilities-equity", sheet.TotalAssets, sheet.TotalLiabilitiesAndEquity,
                "IsBalanced=" + sheet.IsBalanced);
        }
        catch (Exception ex)
        {
            checks.Add(new Check("balance", "", "", false, ex.Message));
        }

        try
        {
            var vat = await services.Section.VatYearAsync(To.Year);
            var output = vat.Months.Sum(m => m.OutputVat);
            var input = vat.Months.Sum(m => m.InputVat);
            var sqlOutput = sql.Scalar($"""
                SELECT SUM(l.Credit - l.Debit) / 10000 FROM JournalLines l
                JOIN JournalEntries e ON e.Id = l.JournalEntryId
                WHERE e.IsPosted = 1 AND e.EntryDate >= '{To.Year}-01-01' AND e.EntryDate <= '{To.Year}-12-31'
                  AND l.AccountId = (SELECT Id FROM Accounts WHERE Code = (SELECT AccountCode FROM AccountMappings WHERE MappingKey = 'OutputVat'))
                """) ?? 0m;
            var sqlInput = sql.Scalar($"""
                SELECT SUM(l.Debit - l.Credit) / 10000 FROM JournalLines l
                JOIN JournalEntries e ON e.Id = l.JournalEntryId
                WHERE e.IsPosted = 1 AND e.EntryDate >= '{To.Year}-01-01' AND e.EntryDate <= '{To.Year}-12-31'
                  AND l.AccountId = (SELECT Id FROM Accounts WHERE Code = (SELECT AccountCode FROM AccountMappings WHERE MappingKey = 'InputVat'))
                """) ?? 0m;
            Check("vat.output-vs-ledger", sqlOutput, output);
            Check("vat.input-vs-ledger", sqlInput, input);
        }
        catch (Exception ex)
        {
            checks.Add(new Check("vat", "", "", false, ex.Message));
        }

        try
        {
            var before = sql.ScalarText($"SELECT Status FROM FiscalPeriods WHERE Id = {openPeriod}");
            var close = await services.Accounting.ClosePeriodAsync(openPeriod);
            var after = sql.ScalarText($"SELECT Status FROM FiscalPeriods WHERE Id = {openPeriod}");
            checks.Add(new Check("period-close.status", "", "", after == "closed",
                $"قبل={before} بعد={after} نجاح={close.IsSuccess}" + (close.IsFailure ? " سبب: " + close.Error.Message : "")));

            // القيود القديمة بتفضل موجودة (ده صح) — اللي بيتقفل هو الترحيل الجديد
            var periodRow = sql.Query($"SELECT StartDate FROM FiscalPeriods WHERE Id = {openPeriod}").FirstOrDefault();
            var inside = DateOnly.Parse(periodRow?[0] ?? "2024-01-01", CultureInfo.InvariantCulture);
            var post = await services.Posting.PostAsync(new PostJournalRequest(
                inside,
                new[]
                {
                    new JournalLineRequest(dataset.AccountIds[0], 100m, 0m, null, "قيد اختبار بعد الإقفال"),
                    new JournalLineRequest(dataset.AccountIds[1], 0m, 100m, null, "قيد اختبار بعد الإقفال")
                },
                "system", "اختبار: قيد في فترة مقفولة"));
            checks.Add(new Check("period-close.rejects-new-entry", "", "", post.IsFailure,
                post.IsFailure ? "الترحيل اترفض: " + post.Error.Message : "خطر: قيد اتقبل في فترة مقفولة"));
        }
        catch (Exception ex)
        {
            checks.Add(new Check("period-close", "", "", false, ex.Message));
        }

        return checks;
    }

    /// <summary>خدمات الشاشة على DbContext واحد — كل قياس بياخد واحد جديد.</summary>
    private sealed class Services : IDisposable
    {
        public Services(AppDbContext db)
        {
            Db = db;
            var clock = new FixedClock();
            var user = new NoopUser();
            var audit = new NoopAudit();
            var numbers = new DocumentSequenceService(db);
            var settings = new SettingsService(db);
            Posting = new JournalPostingService(db, numbers, clock, user, audit);
            Accounting = new AccountingService(db, Posting, audit, user, clock);
            var tax = new TaxReconciliationService(db, Posting);
            var sales = new SalesService(db, Posting, numbers, settings, audit, user, clock);
            Financial = new FinancialReportsService(db, sales, tax);
            Statements = new FinancialStatementsService(db, Accounting, clock);
            Section = new AccountingSectionService(db, Accounting, Posting, audit, user, clock);
            CashBoxes = new CashBoxService(db, Posting, numbers, audit, user, clock);
            Cheques = new ChequeService(db, Posting, audit, user, clock);
            Assets = new FixedAssetService(db, Posting, audit, user, clock);
            CashCounts = new CashCountService(db, Posting, audit, user, clock);
            Manuals = new ManualJournalService(db, Posting, audit, user, clock);
            Reconciliations = new BankReconciliationService(db, Posting, audit, user, clock);
        }

        public AppDbContext Db { get; }
        public JournalPostingService Posting { get; }
        public AccountingService Accounting { get; }
        public FinancialReportsService Financial { get; }
        public FinancialStatementsService Statements { get; }
        public AccountingSectionService Section { get; }
        public CashBoxService CashBoxes { get; }
        public ChequeService Cheques { get; }
        public FixedAssetService Assets { get; }
        public CashCountService CashCounts { get; }
        public ManualJournalService Manuals { get; }
        public BankReconciliationService Reconciliations { get; }

        public void Dispose() => Db.Dispose();
    }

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

public sealed record Measure(string Key, string Title, int Rows, long ColdMs, long WarmMs, string Error);

public sealed record Check(string Name, string Expected, string Actual, bool Passed, string Note);

public sealed record BenchResult(string Scale, int Factor, long SeedMs, long DatabaseBytes,
    List<Measure> Measures, List<Check> Checks);

internal static class SqliteConnectionExtensions
{
    public static Microsoft.Data.Sqlite.SqliteConnection OpenAndReturn(this Microsoft.Data.Sqlite.SqliteConnection connection)
    {
        connection.Open();
        return connection;
    }
}
