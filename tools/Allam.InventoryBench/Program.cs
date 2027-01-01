using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.ReportsBench;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.InventoryBench;

/// <summary>قياس واحد: العملية، نوعها (قراءة/كتابة)، الزمن، عدد الصفوف اللي رجعت، وأي خطأ.</summary>
public sealed record Measure(string Name, string Kind, string What, long Ms, int Rows, bool Ok, string? Error);

public sealed record BenchResult(string Scale, int Items, int Warehouses, int Customers, int Suppliers,
    long SeedMs, long DbBytes, int BudgetMs, List<Measure> Measures);

/// <summary>
/// مقياس محرك المخزون: بيبني قاعدة SQLite من الصفر بنفس مولّد بيانات أداة التقارير
/// (أصناف، مخازن، حركات، أوامر، فواتير، أمانات)، وبعدين بيقيس كل عملية مخزون حقيقية
/// على الخدمات نفسها اللي الشاشات بتنادي عليها — بنفس الميزانية الزمنية (٢ ثانية).
/// الاستخدام: dotnet run --project tools/Allam.InventoryBench -- large /tmp/inventory-bench-large.json
/// </summary>
public static class Program
{
    public const int BudgetMs = 2000;

    public static async Task<int> Main(string[] args)
    {
        var scale = args.ElementAtOrDefault(0) ?? "small";
        var outPath = args.ElementAtOrDefault(1) ?? Path.Combine(Path.GetTempPath(), $"inventory-bench-{scale}.json");
        var profile = BenchProfile.Of(scale);
        var dbPath = Path.Combine(Path.GetTempPath(), $"inventory-bench-{profile.Name}.db");
        var reuse = args.Contains("reuse") && File.Exists(dbPath);
        var targetItems = args.Where(a => a.StartsWith("items=", StringComparison.Ordinal))
            .Select(a => int.TryParse(a[6..], out var n) ? n : 0).FirstOrDefault();
        if (!reuse && File.Exists(dbPath)) File.Delete(dbPath);

        var services = new ServiceCollection();
        services.AddAllamErpInfrastructure($"Data Source={dbPath}");
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Database.EnsureCreated();
        db.Database.OpenConnection();

        var seedWatch = Stopwatch.StartNew();
        var dataset = new Dataset(db, new SqlSeeder(db.Database.GetDbConnection()), profile);
        if (!reuse)
        {
            await new DbSeeder(db, new Pbkdf2PasswordHasher(), new FixedClock()).SeedAsync();
            db.ChangeTracker.Clear();
            await dataset.SeedAsync();
            db.ChangeTracker.Clear();
        }
        else
        {
            dataset.AdoptExisting();
        }

        // البصمة المطلوبة ٢٠ ألف صنف: المولّد بيوصل ١٥ ألف عند مقياس ١٠٠×، فبنكمّل الفرق.
        if (targetItems > dataset.Items)
        {
            try
            {
                var extra = targetItems - dataset.Items;
                await db.Database.ExecuteSqlRawAsync($@"
WITH RECURSIVE seq(n) AS (SELECT 1 UNION ALL SELECT n + 1 FROM seq WHERE n < {extra})
INSERT INTO Items (Id, Sku, Name, NameEn, BaseUnit, SalePrice, AvgCost, MinQty, IsActive, IsDeleted, MaterialKind, CreatedAt, RowVersion)
SELECT {dataset.Items} + n, printf('ITM-X%05d', n), 'صنف إضافي ' || n, 'Extra item ' || n,
       'قطعة', 100.0, 50.0, 10.0, 1, 0, 'fabric', '2025-01-01 00:00:00', randomblob(8)
FROM seq;");
                dataset.AdoptExisting();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"items top-up skipped: {ex.GetType().Name}: {ex.Message}");
            }
        }
        // ===== بيانات الأمانة والعهد والتحويلات: من غيرها قياس العمليات دي بيرجع صفر صف =====
        var seeder = new SqlSeeder(db.Database.GetDbConnection());
        try
        {
            var custodyCount = Math.Min(4000, dataset.Customers * 2);
            seeder.Insert("CustomerCustodies", custodyCount, i => new Dictionary<string, object?>
            {
                ["Id"] = i,
                ["CustomerId"] = 1 + (i % dataset.Customers),
                ["WarehouseId"] = 1 + (i % dataset.Warehouses),
                ["FabricDesc"] = "قماش أمانة " + i,
                ["RollWidthCm"] = 160m,
                ["RollCount"] = 1 + (i % 5),
                ["MetresIn"] = 100m + (i % 400),
                ["MetresOut"] = i % 3 == 0 ? 40m : 0m,
                ["IsDeleted"] = false,
                ["CreatedAt"] = new DateTime(2026, 1, 1).AddDays(i % 300)
            });
            seeder.Insert("CustomerCustodyVouchers", custodyCount, i => new Dictionary<string, object?>
            {
                ["Id"] = i,
                ["VoucherNumber"] = $"CV-{i:D6}",
                ["CustomerId"] = 1 + (i % dataset.Customers),
                ["CustodyId"] = i,
                ["Kind"] = "receipt",
                ["VoucherDate"] = new DateOnly(2026, 1, 1).AddDays(i % 300),
                ["Metres"] = 100m + (i % 400),
                ["RollCount"] = 1 + (i % 5),
                ["RollWidthCm"] = 160m,
                ["FabricDesc"] = "قماش أمانة " + i,
                ["CreatedAt"] = new DateTime(2026, 1, 1).AddDays(i % 300)
            });

            var workshopCount = Math.Min(1500, dataset.Warehouses * 200);
            seeder.Insert("WorkshopCustodies", workshopCount, i => new Dictionary<string, object?>
            {
                ["Id"] = i,
                ["CustodyNumber"] = $"WC-{i:D6}",
                ["WarehouseId"] = 1 + (i % dataset.Warehouses),
                ["CustodianName"] = "ورشة " + (i % 40),
                ["IssueDate"] = new DateOnly(2026, 3, 1).AddDays(i % 300),
                ["DueDate"] = new DateOnly(2026, 3, 1).AddDays(i % 300 + 14),
                ["Status"] = "open",
                ["CreatedAt"] = new DateTime(2026, 3, 1).AddDays(i % 300)
            });
            seeder.Insert("WorkshopCustodyLines", workshopCount * 2, i => new Dictionary<string, object?>
            {
                ["Id"] = i,
                ["CustodyId"] = 1 + ((i - 1) / 2),
                ["ItemId"] = 1 + (i % dataset.Items),
                ["Qty"] = 10m + (i % 50),
                ["ReturnedQty"] = 0m,
                ["ConsumedQty"] = 0m,
                ["UnitCost"] = 50m
            });

            seeder.Insert("DepartmentTransfers", 2000, i => new Dictionary<string, object?>
            {
                ["Id"] = i,
                ["TransferDate"] = new DateOnly(2026, 2, 1).AddDays(i % 300),
                ["FromDepartment"] = i % 2 == 0 ? "silk" : "sewing",
                ["ToDepartment"] = i % 2 == 0 ? "sewing" : "dtf",
                ["Amount"] = 1000m + (i % 5000),
                ["Reason"] = "تشطيب",
                ["CreatedAt"] = new DateTime(2026, 2, 1).AddDays(i % 300),
                ["IsDeleted"] = false
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"custody/workshop/transfer seeding skipped: {ex.GetType().Name}: {ex.Message}");
        }

        seedWatch.Stop();

        var dbBytes = new FileInfo(dbPath).Length;
        Console.WriteLine($"seed {profile.Name}: {seedWatch.ElapsedMilliseconds} ms — db {dbBytes / 1024 / 1024} MB — " +
                          $"items {dataset.Items} · warehouses {dataset.Warehouses} · customers {dataset.Customers}");

        var inventory = scope.ServiceProvider.GetRequiredService<InventoryQueryService>();
        var stock = scope.ServiceProvider.GetRequiredService<InventoryService>();
        var custody = scope.ServiceProvider.GetRequiredService<CustomerCustodyService>();
        var transfers = scope.ServiceProvider.GetRequiredService<DepartmentTransferService>();
        var tree = scope.ServiceProvider.GetRequiredService<WarehouseTreeService>();
        var prices = scope.ServiceProvider.GetRequiredService<PriceChangeService>();

        var measures = new List<Measure>();
        async Task T(string name, string kind, string what, Func<Task<int>> run)
        {
            var watch = Stopwatch.StartNew();
            var rows = -1;
            string? error = null;
            try
            {
                rows = await run();
            }
            catch (Exception ex)
            {
                error = $"{ex.GetType().Name}: {ex.Message}";
            }
            watch.Stop();
            var m = new Measure(name, kind, what, watch.ElapsedMilliseconds, rows, error is null, error);
            measures.Add(m);
            Console.WriteLine($"{m.Name,-30} {m.Ms,7} ms {m.Rows,8} rows {(m.Ok ? "ok" : "FAIL " + m.Error)}");
            Console.Out.Flush();
        }

        var today = DateOnly.FromDateTime(DateTime.Today);
        var from30 = today.AddDays(-30);
        var from90 = today.AddDays(-90);
        var warehouseId = await db.Warehouses.AsNoTracking().Where(w => !w.IsDeleted)
            .OrderBy(w => w.Id).Select(w => w.Id).FirstAsync();
        var customerId = await db.Customers.AsNoTracking().OrderBy(c => c.Id).Select(c => c.Id).FirstAsync();
        var itemIds = await db.Items.AsNoTracking().Where(i => !i.IsDeleted).OrderBy(i => i.Id)
            .Select(i => i.Id).ToListAsync();
        var probeIds = new[] { itemIds.First(), itemIds[itemIds.Count / 2], itemIds[^1] };

        // تسخين: أول استعلام بيدفع تكلفة فتح الاتصال وتجهيز الاستعلامات.
        await db.Items.AsNoTracking().Take(1).ToListAsync();

        // ١) شاشات الليستة اللي بتقرا الأصناف كلها في الذاكرة (تغيير الأسعار، منتقي كارت الصنف)
        await T("items-all", "read", "شاشة تغيير الأسعار: كل الأصناف بالاسم والسعر والتكلفة", async () =>
            (await db.Items.AsNoTracking().Where(i => !i.IsDeleted).OrderBy(i => i.Name)
                .Select(i => new { i.Id, i.Sku, i.Name, i.SalePrice, i.AvgCost }).ToListAsync()).Count);
        await T("items-take-500", "read", "منتقي الأصناف في كارت الصنف (أول ٥٠٠ صنف)", async () =>
            (await db.Items.AsNoTracking().Where(i => !i.IsDeleted).OrderBy(i => i.Sku).Take(500).ToListAsync()).Count);

        // ٢) كارت الصنف: أول صنف، النص، الآخر
        await T("item-card-first", "read", "كارت الصنف لأول صنف", async () =>
            (await inventory.ItemCardAsync(probeIds[0]))?.Movements.Count ?? 0);
        await T("item-card-middle", "read", "كارت الصنف لصنف في النص", async () =>
            (await inventory.ItemCardAsync(probeIds[1]))?.Movements.Count ?? 0);
        await T("item-card-last", "read", "كارت الصنف لآخر صنف", async () =>
            (await inventory.ItemCardAsync(probeIds[2]))?.Movements.Count ?? 0);

        // ٣) حركات المخزون: صفحة أولى، بحث، وصفحة على فترة ٩٠ يوم
        await T("stock-list-page1", "read", "حركات المخزون: الصفحة الأولى (٢٠٠ سطر)", async () =>
            (await inventory.LoadAsync(new InventoryFilter(null, null, null, 1, 200))).Rows.Count);
        await T("stock-list-search", "read", "حركات المخزون: بحث «ITM-1» صفحة أولى", async () =>
            (await inventory.LoadAsync(new InventoryFilter("ITM-1", null, null, 1, 200))).Rows.Count);
        await T("stock-list-page50", "read", "حركات المخزون: صفحة ٥٠ (ترقيم صفحات بعيد)", async () =>
            (await inventory.LoadAsync(new InventoryFilter(null, null, null, 50, 200))).Rows.Count);
        await T("movements-30d", "read", "حركة المخزون لآخر ٣٠ يوم (بدون بحث)", async () =>
            (await inventory.MovementsAsync(new MovementFilter(null, from30, today, null, 5000))).Rows.Count);
        await T("movements-search", "read", "حركة المخزون ٩٠ يوم + بحث «ITM-»", async () =>
            (await inventory.MovementsAsync(new MovementFilter(null, from90, today, "ITM-", 5000))).Rows.Count);

        // ٤) الجرد الفعلي
        await T("count-sheet", "read", "ورقة الجرد لمخزن (كل أصناف المخزن)", async () =>
            (await stock.BuildCountSheetAsync(warehouseId, false)).Count);

        // ٥) التقييم والتكلفة
        await T("stock-value", "read", "قيمة المخزون كلها (تقييم)", async () =>
            (await stock.StockValueAsync()) > 0m ? 1 : 0);
        await T("valuation-vs-last", "read", "تقييم الأرصدة مقابل آخر سعر شراء", async () =>
            (await inventory.ValuationVsLastPurchaseAsync()).Count);
        await T("stock-aging", "read", "أعمار المخزون والتغطية", async () =>
            (await inventory.StockAgingAsync()).Count);
        await T("dead-and-fast", "read", "الراكد والسريع (٩٠ يوم)", async () =>
        {
            var (dead, fast) = await inventory.DeadAndFastAsync(90);
            return dead.Count + fast.Count;
        });
        await T("reorder", "read", "اقتراحات إعادة الطلب", async () =>
            (await inventory.ReorderSuggestionsAsync()).Count);

        // ٦) شجرة المخازن وضبطها
        await T("warehouse-tree", "read", "شجرة المخازن (المركزي والفروع)", async () =>
            (await inventory.WarehouseTreeAsync()).Rows.Count);
        await T("tree-rows", "read", "ضبط الشجرة: كل المخازن وأبوها", async () =>
            (await tree.RowsAsync()).Count);

        // ٧) أمانة القماش
        await T("custody-table", "read", "جدول أمانة القماش (كل السجلات)", async () =>
            (await custody.TableAsync()).Count);
        await T("custody-totals", "read", "إجماليات الأمانة", async () =>
            (await custody.TotalsAsync()).Records);
        await T("custody-shortages", "read", "أوامر رصيد عميلها مش كافي", async () =>
            (await custody.ShortagesAsync()).Count);
        await T("custody-statement", "read", "كشف حساب عميل في الأمانة", async () =>
            (await custody.StatementAsync(customerId)).Count);
        await T("custody-vouchers", "read", "سندات الأمانة (٢٠٠ سند)", async () =>
            (await custody.VouchersAsync(null, 200)).Count);

        // ٨) النقل بين المخازن والعهد
        await T("dept-transfers", "read", "آخر التحويلات بين الأقسام (٥٠)", async () =>
            (await transfers.RecentAsync(50)).Count);
        await T("workshop-overdue", "read", "العهد المتأخرة في الورشة", async () =>
            (await stock.OverdueCustodiesAsync()).Count);

        // ٩) سجل تغيير الأسعار (٩٠ يوم)
        await T("price-log-90d", "read", "سجل تغيير الأسعار آخر ٩٠ يوم", async () =>
            (await prices.ChangedAsync(from90, today)).Count);

        var result = new BenchResult(profile.Name, dataset.Items, dataset.Warehouses, dataset.Customers,
            dataset.Suppliers, seedWatch.ElapsedMilliseconds, dbBytes, BudgetMs, measures);

        var json = JsonSerializer.Serialize(result, new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
        await File.WriteAllTextAsync(outPath, json);

        var md = Markdown(result);
        var mdPath = Path.ChangeExtension(outPath, ".md");
        await File.WriteAllTextAsync(mdPath, md);
        Console.WriteLine(md);

        var failed = measures.Count(m => !m.Ok);
        var slow = measures.Count(m => m.Ok && m.Ms > BudgetMs);
        Console.WriteLine($"RESULT {profile.Name}: {measures.Count - failed - slow}/{measures.Count} ok · {slow} slow · {failed} failed");
        Console.WriteLine($"wrote {outPath} and {mdPath}");
        return 0;
    }

    private static string Markdown(BenchResult result)
    {
        var text = new StringBuilder();
        text.AppendLine($"## مقياس {result.Scale}: {result.Items.ToString("N0", CultureInfo.InvariantCulture)} صنف · {result.Warehouses} مخزن · " +
                        $"{result.Customers.ToString("N0", CultureInfo.InvariantCulture)} عميل · {result.Suppliers.ToString("N0", CultureInfo.InvariantCulture)} مورد · قاعدة {(result.DbBytes / 1024 / 1024).ToString("N0", CultureInfo.InvariantCulture)} ميجا");
        text.AppendLine();
        text.AppendLine("| العملية | اللي بتقيسه | الزمن (مللي) | صفوف | الحالة |");
        text.AppendLine("|---|---|---|---|---|");
        foreach (var m in result.Measures)
        {
            var status = !m.Ok ? "فشل: " + m.Error : m.Ms > result.BudgetMs ? "أبطأ من الميزانية" : "عدّت";
            text.AppendLine($"| `{m.Name}` | {m.What} | {m.Ms.ToString("N0", CultureInfo.InvariantCulture)} | {m.Rows.ToString("N0", CultureInfo.InvariantCulture)} | {status} |");
        }

        return text.ToString();
    }

    private sealed class FixedClock : IClock
    {
        public DateOnly Today => new(2026, 12, 30);
        public DateTime Now => new(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc);
        public DateTime UtcNow => Now;
        public string Display(DateTime value) => value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
    }
}

// أداة القياس: كل جولة بتشغّل نفس العمليات على نفس القاعدة — الأرقام في docs/Inventory-Engine-Measured.md.

// جولة قياس بعد فهارس الأرصدة والحركات (main dbc367f).
