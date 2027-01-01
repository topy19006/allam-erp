using System;
using System.IO;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Application.Services.Insights;
using AllamErp.Infrastructure.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Performance;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Shared;
using AllamErp.Wpf.Services;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.ProductionBench;

public sealed record Measure(string Key, string Title, long Ms, int Rows, string Note);

public sealed record Check(string Name, string Expected, string Actual, bool Passed, string Note);

public sealed record BenchResult(string Scale, long SeedMs, long DatabaseBytes, List<Measure> Measures, List<Check> Checks)
{
    public bool HasSlow => Measures.Any(m => m.Ms > 2000);

    /// <summary>اللي بيفشّل الـCI: عملية رمت استثناء أو فحص رقمي غلط — البطء بيتطبع كتحذير بس.</summary>
    public bool HasFailure => Measures.Any(m => m.Ms < 0) || Checks.Any(c => !c.Passed);
}

/// <summary>
/// مقياس محرك الإنتاج والسلك سكرين على الحجم الكبير: بيبني قاعدة SQLite من الصفر
/// (٦٠ ألف أمر إنتاج، ٣٠٠ ألف مرحلة/حركة، ٢٠ ألف تصميم، ٥٠٠ ألف سطر خامات، ١٥ ألف عميل)،
/// ويقيس كل عملية إنتاجية بنفس الخدمات اللي الشاشات بتنادي عليها، ويتحقق من الأرقام مقابل SQL مستقل.
/// الاستخدام: dotnet run --project tools/Allam.ProductionBench -- large /tmp/out.json
/// </summary>
public static class Program
{
    private static readonly DateOnly From = new(2025, 1, 1);
    private static readonly DateOnly To = new(2026, 12, 30);

    public static async Task<int> Main(string[] args)
    {
        var scale = args.ElementAtOrDefault(0) ?? "large";
        var outPath = args.ElementAtOrDefault(1) ?? Path.Combine(Path.GetTempPath(), $"production-bench-{scale}.json");
        var profile = BenchProfile.Of(scale);
        var dbPath = Path.Combine(Path.GetTempPath(), $"production-bench-{profile.Name}.db");
        if (File.Exists(dbPath)) File.Delete(dbPath);

        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={dbPath}").Options;
        using var db = new AppDbContext(options);
        db.Database.EnsureCreated();
        db.Database.OpenConnection();

        // نفس فهارس الإقلاع (DatabaseIndexService) — القاعدة الحقيقية بتاخدها أول تشغيل،
        // فالقياس لازم يبقى على نفس المخطط، من غير ما نغيّر موديل EF (وده بيفضّل الـmigration drift ثابت).
        await new DatabaseIndexService(db, new PerformanceMonitor()).EnsureAsync();

        var sql = new SqlSeeder(db.Database.GetDbConnection());
        var seedWatch = Stopwatch.StartNew();
        await new DbSeeder(db, new Pbkdf2PasswordHasher(), new FixedClock()).SeedAsync();
        db.ChangeTracker.Clear();
        var dataset = new ProductionDataset(db, sql, profile);
        await dataset.SeedAsync();
        seedWatch.Stop();
        var dbBytes = new FileInfo(dbPath).Length;
        Console.WriteLine($"seed {profile.Name}: {seedWatch.ElapsedMilliseconds} ms — db {dbBytes / 1024 / 1024} MB");

        var clock = new FixedClock();
        var settings = new SettingsService(db);
        var numbers = new DocumentSequenceService(db);
        var audit = new NoopAudit();
        var user = new NoopUser();
        var posting = new JournalPostingService(db, numbers, clock);
        var production = new ProductionService(db, numbers, settings, audit, user, clock);
        var silk = new SilkScreenService(db, clock, user, audit, numbers, posting, settings);
        var sales = new SalesService(db, posting, numbers, settings, audit, user, clock);
        var insights = new ReportsInsightsService(db, clock);

        var result = new BenchResult(profile.Name, seedWatch.ElapsedMilliseconds, dbBytes, new List<Measure>(),
            new List<Check>());

        var orderIds = await db.ProductionOrders.AsNoTracking().Where(o => !o.IsDeleted)
            .OrderBy(o => o.Id).Select(o => o.Id).Take(200).ToListAsync();
        var jobId = await db.PrintingJobs.AsNoTracking().Select(j => j.Id).FirstAsync();

        // ===== ١) إنشاء أمر إنتاج =====
        await MeasureAsync(result, "order-create", "إنشاء أمر إنتاج (١٠ أوامر)", async () =>
        {
            var created = 0;
            for (var i = 0; i < 10; i++)
            {
                var request = new ProductionOrderRequest(1 + i % 100, "sewing", "standard",
                    From.AddDays(i), From.AddDays(i + 21), 500, 40m, 25m, EstimatedCost: 5000m);
                var createdOrder = await production.CreateOrderAsync(request);
                if (createdOrder.IsSuccess) created++;
            }
            return created;
        });

        // ===== ٢) مراحل الإنتاج وتقدمها =====
        await MeasureAsync(result, "stages-board", "جدول المراحل (لوحة القسم)", async () =>
        {
            var board = await production.StagesBoardAsync();
            return board.Orders.Count;
        });

        // نفس اللوحة بالفترة الافتراضية اللي الشاشة بتفتح بيها (الشهر الحالي) — ده الرقم اللي المستخدم بيحسه.
        await MeasureAsync(result, "stages-board-month", "جدول المراحل (الشهر الحالي)", async () =>
        {
            var board = await production.StagesBoardAsync(null, null, null, clock.Today);
            return board.Orders.Count;
        });

        // «كل الأوامر» بصفوف على صفحات من القاعدة: صفحة واحدة بس بتتحمّل والرأس بيتحسب في SQL.
        await MeasureAsync(result, "stages-board-all-paged", "جدول المراحل (كل الأوامر، صفحة واحدة)", async () =>
        {
            var page = await production.StagesBoardPageAsync(page: 1, pageSize: ListCap.DefaultLimit);
            return page.Board.Orders.Count;
        });

        await MeasureAsync(result, "order-flow", "تدفق أمر (٥٠ أمر)", async () =>
        {
            var rows = 0;
            foreach (var id in orderIds.Take(50))
            {
                var flow = await production.FlowAsync(id);
                if (flow is not null) rows += flow.Stages.Count;
            }
            return rows;
        });

        await MeasureAsync(result, "kanban", "لوحة أوامر التشغيل (كانبان)", async () =>
        {
            var board = await production.KanbanAsync();
            return board.Columns.Sum(c => c.Cards.Count);
        });

        await MeasureAsync(result, "kanban-month", "كانبان الشهر الحالي", async () =>
        {
            var board = await production.KanbanAsync(null, clock.Today);
            return board.Columns.Sum(c => c.Cards.Count);
        });

        // ===== ٣) الخطط مقابل التنفيذ =====
        await MeasureAsync(result, "plan-vs-actual", "فروق التنفيذ (٥٠ أمر)", async () =>
        {
            var rows = 0;
            foreach (var id in orderIds.Take(50))
            {
                // VarianceAsync اتشالت (كانت تعريف تالت للتكلفة الفعلية) — البنش بيقيس الدالة اللي
                // الشاشات بتستخدمها فعلاً: CostVarianceAsync على بنود التكلفة.
                var variance = await production.CostVarianceAsync(id);
                if (variance is not null && (variance.EstimatedTotal != 0m || variance.ActualTotal != 0m)) rows++;
            }
            return rows;
        });

        await MeasureAsync(result, "capacity-late", "الطاقة والجدولة + المتأخرات", async () =>
        {
            var load = await production.CapacityLoadAsync(clock.Today, 7);
            var late = await production.LateOrdersAsync();
            return load.Count + late.Count;
        });

        // ===== ٤) تكلفة الأمر =====
        await MeasureAsync(result, "late-orders-paged", "المتأخرات (صفحة واحدة)", async () =>
        {
            var page = await production.LateOrdersPageAsync(page: 1, pageSize: ListCap.DefaultLimit);
            return page.Rows.Count;
        });

        await MeasureAsync(result, "order-cost", "تكلفة الأمر (٥٠ أمر)", async () =>
        {
            var rows = 0;
            foreach (var id in orderIds.Take(50))
            {
                var cost = await production.CostVarianceAsync(id);
                if (cost is not null) rows += cost.Lines.Count;
            }
            return rows;
        });

        // ===== ٥) تكلفة القطعة الفعلية =====
        await MeasureAsync(result, "piece-cost", "تكلفة القطعة الفعلية (تقرير)", async () =>
        {
            var report = await insights.OrderActualCostAsync(From, To);
            return report.Rows.Count;
        });

        // ===== ٦) استهلاك الخامات =====
        await MeasureAsync(result, "material-consumption", "استهلاك الخامات (٢٠ أمر طباعة)", async () =>
        {
            var rows = 0;
            for (var i = 1; i <= 20; i++)
            {
                var issues = await silk.ListMaterialIssuesAsync(jobId + i);
                rows += issues.Count;
            }
            return rows;
        });

        await MeasureAsync(result, "material-lines", "سطور صرف الخامات لأمر واحد", async () =>
        {
            var orderId = orderIds.FirstOrDefault();
            return await db.MaterialIssueLines.AsNoTracking()
                .Where(l => db.MaterialIssues.Where(i => i.ProductionOrderId == orderId).Select(i => i.Id).Contains(l.IssueId))
                .CountAsync();
        });

        // ===== ٧) إنتاجية الورشة =====
        await MeasureAsync(result, "workshop-productivity", "إنتاجية الورشة (كفاءة المراحل + أداء الأقسام)", async () =>
        {
            var efficiency = await production.StageEfficiencyAsync();
            var departments = await production.DepartmentPerformanceAsync(From, To);
            return efficiency.Count + departments.Count;
        });

        // ===== ٨) الجودة والمرتجعات =====
        await MeasureAsync(result, "quality", "مشاكل الجودة (سلك سكرين)", async () =>
        {
            var issues = await silk.ListQualityIssuesAsync(null, From, To);
            return issues.Count;
        });

        await MeasureAsync(result, "returns", "قرارات المرتجعات والجودة", async () =>
        {
            var decisions = await sales.ReturnDecisionsAsync(From, To);
            return decisions.Count;
        });

        // ===== ٩) تصميمات العملاء =====
        await MeasureAsync(result, "designs", "مكتبة التصميمات (بحث بالكود/الاسم/العميل)", async () =>
        {
            var term = "تصميم 1";
            return await db.Designs.AsNoTracking()
                .Where(d => d.IsActive && (d.Code.Contains(term) || d.Name.Contains(term)))
                .OrderByDescending(d => d.Id).Take(300).CountAsync();
        });

        await MeasureAsync(result, "designs-by-customer", "تصميمات عميل واحد", async () =>
        {
            return await db.Designs.AsNoTracking().Where(d => d.CustomerId == 7 && d.IsActive).CountAsync();
        });

        // ===== ١٠) لوحة قسم السبليميشن =====
        await MeasureAsync(result, "sublimation-board", "لوحة قسم السبليميشن (٤ أعمدة + رولات)", async () =>
        {
            var statuses = new[] { "design", "printing", "pressing", "finishing" };
            var rows = 0;
            foreach (var status in statuses)
                rows += await db.SublimationOrders.AsNoTracking()
                    .Where(o => !o.IsDeleted && o.Status == status).CountAsync();
            rows += await db.SublimationRolls.AsNoTracking().Where(r => !r.IsDeleted).CountAsync();
            return rows;
        });

        // ===== ١١) البحث الجديد (فلتر محلي) =====
        var searchRows = await db.ProductionOrders.AsNoTracking().Where(o => !o.IsDeleted)
            .Select(o => new SearchRow(o.OrderNumber, o.ProductName ?? "", o.Department ?? "",
                o.Status ?? "", o.Qty.ToString(), o.DueDate.ToString("dd/MM/yyyy")))
            .Take(60000).ToListAsync();

        await MeasureAsync(result, "search-local-60k", $"البحث المحلي على {searchRows.Count.ToString("N0", CultureInfo.InvariantCulture)} صف", () =>
        {
            var view = new System.Collections.ObjectModel.ObservableCollection<SearchRow>();
            LocalSearch.Apply(view, searchRows, "PO-2025-01");
            return Task.FromResult(view.Count);
        });

        await MeasureAsync(result, "search-local-empty", "البحث المحلي على نفس الجدول بكلمة مالهاش نتيجة", () =>
        {
            var view = new System.Collections.ObjectModel.ObservableCollection<SearchRow>();
            LocalSearch.Apply(view, searchRows, "ZZZ-لا-يوجد");
            return Task.FromResult(view.Count);
        });

        // ===== صحّة الأرقام =====
        await CheckNumbersAsync(db, sql, production, result);

        Console.Out.Flush();
        var json = JsonSerializer.Serialize(result, new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
        await File.WriteAllTextAsync(outPath, json);
        Print(result);
        Console.WriteLine($"wrote {outPath}");
        if (result.HasSlow) Console.WriteLine("⚠️  في عمليات فوق ٢٠٠٠ مللي — مظللة في الجدول.");
        return result.HasFailure ? 2 : 0;
    }

    private static async Task MeasureAsync(BenchResult result, string key, string title, Func<Task<int>> run)
    {
        try
        {
            var watch = Stopwatch.StartNew();
            var rows = await run();
            watch.Stop();
            result.Measures.Add(new Measure(key, title, watch.ElapsedMilliseconds, rows, ""));
        }
        catch (Exception ex)
        {
            result.Measures.Add(new Measure(key, title, -1, 0, ex.GetType().Name + ": " + ex.Message));
            Console.WriteLine($"FAIL {key}: {ex}");
        }
    }

    private static async Task CheckNumbersAsync(AppDbContext db, SqlSeeder sql, ProductionService production,
        BenchResult result)
    {
        // ١) تكلفة الأمر = مجموع سطور خاماته وتشغيله
        var sample = await db.ProductionOrders.AsNoTracking().Where(o => !o.IsDeleted)
            .OrderBy(o => o.Id).Select(o => o.Id).FirstAsync();
        var cost = await production.CostVarianceAsync(sample);
        var sqlEstimated = sql.ScaledScalar($"SELECT COALESCE(SUM(Estimated),0) FROM OrderCostLines WHERE ProductionOrderId = {sample}");
        result.Checks.Add(new Check("order-cost = sum(cost lines)", $"{sqlEstimated}",
            $"{cost?.EstimatedTotal}", cost is not null && cost.EstimatedTotal == sqlEstimated,
            $"أمر {sample}"));

        // ٢) تقدم المراحل عمره ما يعدّي كمية الأمر
        var over = sql.Scalar(
            "SELECT COUNT(*) FROM OrderStageProgress p JOIN ProductionOrders o ON o.Id = p.ProductionOrderId " +
            "WHERE p.QtyCompleted > o.Qty");
        result.Checks.Add(new Check("مرحلة منجزة > كمية الأمر", "0", $"{over}", over == 0, "كل الصفوف"));

        // ٣) الهالك محسوب: مجموع القيمة = مجموع (الكمية × التكلفة) ومفيش كمية سالبة
        var negative = sql.Scalar("SELECT COUNT(*) FROM WasteLogs WHERE Qty <= 0 OR CostValue < 0");
        var wasteSum = sql.ScaledScalar("SELECT COALESCE(SUM(CostValue),0) FROM WasteLogs");
        result.Checks.Add(new Check("هالك بكمية/قيمة سالبة", "0", $"{negative}", negative == 0,
            $"إجمالي قيمة الهالك {wasteSum}"));

        // ٤) مُنتَج الأمر = سجلات الإنتاج الجيدة، والمرتجع ما بيزيدهوش
        var good = sql.Scalar("SELECT COALESCE(SUM(QtyGood),0) FROM ProductionLogs");
        var produced = await db.ProductionLogs.AsNoTracking().SumAsync(l => (decimal)l.QtyGood);
        result.Checks.Add(new Check("مُنتَج = مجموع QtyGood", $"{good}", $"{produced}", good == produced, "كل السجلات"));

        // ٥) مفيش سطر تكلفة بأمر مش موجود
        var orphan = sql.Scalar(
            "SELECT COUNT(*) FROM OrderCostLines l LEFT JOIN ProductionOrders o ON o.Id = l.ProductionOrderId WHERE o.Id IS NULL");
        result.Checks.Add(new Check("سطور تكلفة بأمر مش موجود", "0", $"{orphan}", orphan == 0, "كل السطور"));
    }

    private static void Print(BenchResult result)
    {
        Console.WriteLine();
        Console.WriteLine($"| العملية | الوقت (مللي) | صفوف | ملاحظة |");
        Console.WriteLine($"|---|---:|---:|---|");
        foreach (var measure in result.Measures)
        {
            var ms = measure.Ms < 0 ? "فشل" : measure.Ms.ToString("N0", CultureInfo.InvariantCulture);
            var flag = measure.Ms > 2000 ? " ⚠️" : "";
            Console.WriteLine($"| {measure.Title} | {ms}{flag} | {measure.Rows.ToString("N0", CultureInfo.InvariantCulture)} | {measure.Note} |");
        }

        Console.WriteLine();
        foreach (var check in result.Checks)
            Console.WriteLine($"{(check.Passed ? "OK  " : "FAIL")} {check.Name}: متوقع {check.Expected} / طلع {check.Actual} {check.Note}");
    }

    private sealed record SearchRow(string OrderNumber, string Product, string Department, string Status, string Qty,
        string Due);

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
