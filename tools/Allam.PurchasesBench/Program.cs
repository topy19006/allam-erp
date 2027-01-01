using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.PurchasesBench;

/// <summary>
/// مقياس محرك المشتريات: بيبني قاعدة بيانات بحجم الإنتاج (موردين، أوامر شراء بسطورها، استلامات،
/// فواتير موردين، مرتجعات)، ويقيس كل عملية حقيقية في القسم — قراءة وكتابة — ويطلع JSON وجدول،
/// وبعدين يتحقق من صحة الأرقام مقابل حساب مستقل بـSQL.
/// الاستخدام: dotnet run --project tools/Allam.PurchasesBench -- large /tmp/purchases-bench.json [reuse]
/// </summary>
public static class Program
{
    private const int WarehouseId = 101;

    public static async Task<int> Main(string[] args)
    {
        var scale = args.ElementAtOrDefault(0) ?? "small";
        var outPath = args.ElementAtOrDefault(1) ?? $"/tmp/purchases-bench-{scale}.json";
        var profile = BenchProfile.Of(scale);
        var dbPath = $"/tmp/purchases-bench-{profile.Name}.db";
        var reuse = args.Contains("reuse") && File.Exists(dbPath);
        if (!reuse && File.Exists(dbPath)) File.Delete(dbPath);

        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={dbPath}").Options;
        var db = new AppDbContext(options);
        db.Database.EnsureCreated();

        var clock = new BenchClock();
        var sql = new SqlSeeder(db.Database.GetDbConnection());
        db.Database.OpenConnection();

        var seedWatch = Stopwatch.StartNew();
        if (!reuse)
        {
            await new DbSeeder(db, new Pbkdf2PasswordHasher(), clock).SeedAsync();
            db.ChangeTracker.Clear();
            var seeder = new PurchasesSeeder(sql, profile);
            seeder.Seed();
            SeedWarehouses(sql);
        }
        seedWatch.Stop();

        Console.WriteLine($"seed {profile.Name}: {seedWatch.ElapsedMilliseconds} ms — db {new FileInfo(dbPath).Length / 1024 / 1024} MB");
        Console.WriteLine($"orders {sql.Count("PurchaseOrders")}, lines {sql.Count("PurchaseOrderLines")}, bills {sql.Count("SupplierBills")}, returns {sql.Count("SupplierReturns")}");

        var measures = new List<MeasureRow>();
        var checks = new List<CheckRow>();

        var user = new FakeUser();
        var audit = new RecordingAudit();
        var numbers = new DocumentSequenceService(db);
        var settings = new SettingsService(db);
        var posting = new JournalPostingService(db, numbers, clock, user, audit);
        var approvals = new ApprovalService(db, user, audit, clock);
        var inventory = new InventoryService(db, posting, numbers, settings, audit, user, clock, approvals);
        var purchases = new PurchasesQueryService(db, clock);

        // القياس الحراري: كل قراءة بتتنفذ مرة تسخين (بناء خطة الاستعلام + كاش EF) وبعدها
        // بنقيس النداء التاني — ده اللي المستخدم بيحس بيه لما يفتح الشاشة تاني.
        if (args.Contains("check"))
        {
            var integrity = new PurchasesIntegrityService(db, audit, clock);
            var report = await integrity.CheckAsync();
            Console.WriteLine($"orders mismatched: {report.OrdersMismatched}/{report.OrdersChecked} ({report.OrdersMismatchPct}%) — impact {report.OrdersDifference.ToString("N2", CultureInfo.InvariantCulture)}");
            Console.WriteLine($"bills mismatched: {report.BillsMismatched}/{report.BillsChecked} ({report.BillsMismatchPct}%) — impact {report.BillsDifference.ToString("N2", CultureInfo.InvariantCulture)}");
            Console.WriteLine($"returns mismatched: {report.ReturnsMismatched}/{report.ReturnsChecked} ({report.ReturnsMismatchPct}%) — excess qty {report.ReturnsExcessQty.ToString("N2", CultureInfo.InvariantCulture)}");
            foreach (var sample in report.Samples.Take(10))
            {
                Console.WriteLine($"  {sample.Kind} {sample.Number}: header {sample.HeaderValue.ToString("N2", CultureInfo.InvariantCulture)} vs lines {sample.LinesValue.ToString("N2", CultureInfo.InvariantCulture)} (diff {sample.Difference.ToString("N2", CultureInfo.InvariantCulture)})");
            }
            return 0;
        }

        async Task Measure(string name, string path, Func<Task<int>> run, bool warmUp = true)
        {
            if (warmUp)
            {
                try { await run(); } catch { /* التسخين مش بيحسب */ }
                db.ChangeTracker.Clear();
            }

            var watch = Stopwatch.StartNew();
            try
            {
                var rows = await run();
                watch.Stop();
                measures.Add(new MeasureRow(name, path, watch.ElapsedMilliseconds, true, null, rows));
                Console.WriteLine($"{name}: {watch.ElapsedMilliseconds} ms ({rows} rows)");
            }
            catch (Exception ex)
            {
                watch.Stop();
                measures.Add(new MeasureRow(name, path, watch.ElapsedMilliseconds, false,
                    ex.GetType().Name + ": " + ex.Message, 0));
                Console.WriteLine($"{name}: FAILED after {watch.ElapsedMilliseconds} ms — {ex.GetType().Name}: {ex.Message}");
            }

            db.ChangeTracker.Clear();
        }

        // ===== ١) القراءة: الشاشات والتقارير =====
        var lastPage = Math.Max(1, sql.Count("PurchaseOrders") / 10);
        await Measure("screen:first-page", "PurchasesQueryService.ScreenAsync", async () =>
            (await purchases.ScreenAsync(new PurchaseScreenFilter(null, null, null, null, null, 1, 10))).Rows.Count);
        await Measure("screen:last-page", "PurchasesQueryService.ScreenAsync", async () =>
            (await purchases.ScreenAsync(new PurchaseScreenFilter(null, null, null, null, null, lastPage, 10))).Rows.Count);
        await Measure("screen:search-number", "PurchasesQueryService.ScreenAsync", async () =>
            (await purchases.ScreenAsync(new PurchaseScreenFilter("PUR-059999", null, null, null, null, 1, 10))).Rows.Count);
        await Measure("screen:search-supplier", "PurchasesQueryService.ScreenAsync", async () =>
            (await purchases.ScreenAsync(new PurchaseScreenFilter("مورد أقمشة 12", null, null, null, null, 1, 10))).Rows.Count);
        await Measure("screen:status-open", "PurchasesQueryService.ScreenAsync", async () =>
            (await purchases.ScreenAsync(new PurchaseScreenFilter(null, "open", null, null, null, 1, 10))).Rows.Count);
        await Measure("screen:supplier-filter", "PurchasesQueryService.ScreenAsync", async () =>
            (await purchases.ScreenAsync(new PurchaseScreenFilter(null, null, 1_005, null, null, 1, 10))).Rows.Count);
        await Measure("supplier-list", "PurchasesQueryService.SupplierListAsync", async () =>
            (await purchases.SupplierListAsync()).Count);
        await Measure("open-orders", "PurchasesQueryService.OpenOrdersAsync", async () =>
            (await purchases.OpenOrdersAsync()).Count);
        await Measure("open-lines", "PurchasesQueryService.OpenLinesAsync", async () =>
            (await purchases.OpenLinesAsync(1_001)).Count);
        await Measure("order-lines", "PurchasesQueryService.OrderLinesAsync", async () =>
            (await purchases.OrderLinesAsync(1_001)).Count);
        await Measure("supplier-statement", "PurchasesQueryService.SupplierStatementAsync", async () =>
            (await purchases.SupplierStatementAsync(1_005)).Rows.Count);
        await Measure("delivery-followup (capped 500)", "PurchasesQueryService.DeliveryFollowUpAsync", async () =>
            (await purchases.DeliveryFollowUpAsync()).Items.Count);
        await Measure("price-comparison (capped 500)", "PurchasesQueryService.SupplierPriceComparisonAsync", async () =>
            (await purchases.SupplierPriceComparisonAsync(null)).Items.Count);
        await Measure("export:delivery-all", "PurchasesQueryService.DeliveryFollowUpAsync(int.MaxValue)", async () =>
            (await purchases.DeliveryFollowUpAsync(int.MaxValue)).Items.Count);
        await Measure("export:price-all", "PurchasesQueryService.SupplierPriceComparisonAsync(int.MaxValue)", async () =>
            (await purchases.SupplierPriceComparisonAsync(null, int.MaxValue)).Items.Count);
        await Measure("printing-materials", "PurchasesQueryService.PrintingMaterialsAsync", async () =>
            (await purchases.PrintingMaterialsAsync(null)).Items.Count);
        await Measure("printing-materials:ink+search", "PrintingMaterialsAsync(ink, بحث)", async () =>
            (await purchases.PrintingMaterialsAsync("ink", "FAB-01")).Items.Count);
        await Measure("printing-materials:summary", "PrintingMaterialsSummaryAsync", async () =>
            (await purchases.PrintingMaterialsSummaryAsync(null)).LowCount);
        await Measure("printing-materials:export-all", "PrintingMaterialsAsync(int.MaxValue)", async () =>
            (await purchases.PrintingMaterialsAsync(null, null, int.MaxValue)).Items.Count);
        await Measure("requests", "PurchasesQueryService.RequestsAsync", async () =>
            (await purchases.RequestsAsync()).Count);

        // ===== ٢) الكتابة: الدورة الكاملة =====
        var supplier = 1_005;
        var lines = new List<(int ItemId, decimal Qty, decimal UnitPrice, decimal VatRatePct)>
        {
            (1_001, 100m, 25m, 14m), (1_002, 50m, 40m, 14m), (1_003, 25m, 80m, 14m),
            (1_004, 10m, 120m, 14m), (1_005, 5m, 300m, 14m)
        };

        PurchaseOrder? created = null;
        await Measure("create-order", "InventoryService.CreatePurchaseOrderAsync", async () =>
        {
            var result = await inventory.CreatePurchaseOrderAsync(supplier, clock.Today, clock.Today.AddDays(14),
                null, null, "open", lines);
            if (result.IsFailure) throw new InvalidOperationException(result.Error.Message);
            created = result.Value;
            return 1;
        }, warmUp: false);

        GoodsReceipt? receipt = null;
        if (created is not null)
        {
            var po = created;
            await Measure("receive-goods", "InventoryService.ReceiveAgainstPoAsync", async () =>
            {
                var poLines = await db.PurchaseOrderLines.AsNoTracking().Where(l => l.PoId == po.Id).ToListAsync();
                var request = poLines.Select(l => new PoReceiptLineRequest(l.Id, l.Qty, l.Qty, 0m, l.UnitPrice, null, null, null)).ToList();
                var result = await inventory.ReceiveAgainstPoAsync(po.Id, WarehouseId, clock.Today, 0m, request);
                if (result.IsFailure) throw new InvalidOperationException(result.Error.Message);
                receipt = result.Value;
                return request.Count;
            }, warmUp: false);
        }

        if (created is not null)
        {
            var po = created;
            await Measure("invoice-supplier", "InventoryService.CreateSupplierInvoiceAsync", async () =>
            {
                var result = await inventory.CreateSupplierInvoiceAsync(po.SupplierId, po.Id, "BENCH-" + Guid.NewGuid().ToString("N")[..12],
                    clock.Today, clock.Today.AddDays(30), po.Total);
                if (result.IsFailure) throw new InvalidOperationException(result.Error.Message);
                return 1;
            }, warmUp: false);
        }

        if (created is not null)
        {
            var po = created;
            await Measure("three-way-match", "InventoryService.ThreeWayMatchAsync", async () =>
            {
                var match = await inventory.ThreeWayMatchAsync(po.Id);
                return match?.Lines.Count ?? 0;
            });
        }

        if (receipt is not null)
        {
            var rec = receipt;
            await Measure("return-to-supplier", "InventoryService.CreateSupplierReturnAsync", async () =>
            {
                var line = await db.GoodsReceiptLines.AsNoTracking().FirstAsync(l => l.ReceiptId == rec.Id);
                var result = await inventory.CreateSupplierReturnAsync(rec.SupplierId, WarehouseId, rec.Id,
                    clock.Today, new[] { (line.ItemId, 5m, line.UnitPrice, "قياس") });
                if (result.IsFailure) throw new InvalidOperationException(result.Error.Message);
                return 1;
            }, warmUp: false);
        }

        await Measure("cancel-orders", "PurchasesQueryService.CancelOrdersAsync", async () =>
        {
            var ids = await db.PurchaseOrders.AsNoTracking().Where(p => p.Status == "open").Select(p => p.Id)
                .Skip(20_000).Take(20).ToListAsync();
            var result = await purchases.CancelOrdersAsync(ids);
            return result;
        }, warmUp: false);

        // ===== ٣) صحة الأرقام مقابل حساب مستقل =====
        checks.AddRange(await AccuracyAsync(db, sql, created, receipt));

        var payload = new
        {
            profile = profile.Name,
            seedMs = seedWatch.ElapsedMilliseconds,
            dbMb = new FileInfo(dbPath).Length / 1024 / 1024,
            counts = new
            {
                suppliers = sql.Count("Suppliers"),
                orders = sql.Count("PurchaseOrders"),
                lines = sql.Count("PurchaseOrderLines"),
                receipts = sql.Count("GoodsReceipts"),
                bills = sql.Count("SupplierBills"),
                returns = sql.Count("SupplierReturns")
            },
            measures,
            checks
        };

        await File.WriteAllTextAsync(outPath, JsonSerializer.Serialize(payload,
            new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));

        Console.WriteLine();
        Console.WriteLine("operation".PadRight(28) + "ms".PadLeft(9) + "  ok   rows");
        foreach (var m in measures)
        {
            Console.WriteLine(m.Operation.PadRight(28) + m.Ms.ToString(CultureInfo.InvariantCulture).PadLeft(9)
                + "  " + (m.Ok ? "yes" : "NO ") + "  " + m.Rows.ToString(CultureInfo.InvariantCulture)
                + (m.Ok ? string.Empty : "  " + m.Note));
        }

        Console.WriteLine();
        foreach (var c in checks)
        {
            Console.WriteLine((c.Pass ? "PASS " : "FAIL ") + c.Check + " — expected " + c.Expected + ", actual " + c.Actual);
        }

        var slow = measures.Where(m => !m.Ok || m.Ms > 2_000).ToList();
        Console.WriteLine();
        Console.WriteLine(slow.Count == 0
            ? "كل العمليات تحت ٢ ثانية."
            : "عمليات فوق ٢ ثانية أو فاشلة: " + string.Join(", ", slow.Select(m => m.Operation + " (" + m.Ms + " ms)")));
        Console.WriteLine($"wrote {outPath}");
        return 0;
    }

    private static void SeedWarehouses(SqlSeeder sql)
    {
        // DbSeeder بيدخل مخزن رئيسي بـId 1 — بنستخدم نطاق 101 عشان مايتلخبطش معاه.
        sql.Insert("Warehouses", 3, i => new Dictionary<string, object?>
        {
            ["Id"] = WarehouseId + i - 1,
            ["Code"] = $"BWH-{i}",
            ["NameAr"] = "مخزن قياس " + i,
            ["IsDeleted"] = false,
            ["CreatedAt"] = new DateTime(2024, 1, 1)
        });
    }

    private static async Task<List<CheckRow>> AccuracyAsync(AppDbContext db, SqlSeeder sql, PurchaseOrder? created,
        GoodsReceipt? receipt)
    {
        var checks = new List<CheckRow>();

        // ١) المطابقة الثلاثية: الفرق = قيمة الفاتورة − قيمة المستلم (كل صفوف المطابقة)
        var matchDiff = sql.Scalar(@"SELECT COUNT(*) FROM SupplierBillMatches
            WHERE ABS(CAST(PriceVariance AS REAL) - (CAST(InvoiceValue AS REAL) - CAST(ReceivedValue AS REAL))) > 0.01");
        checks.Add(new CheckRow("ثلاثية: الفرق = الفاتورة − المستلم", matchDiff == 0m, "0 صف مخالف",
            (matchDiff ?? -1).ToString(CultureInfo.InvariantCulture)));

        // ٢) إجمالي فاتورة المورد = الصافي + الضريبة
        var billCheck = sql.Scalar(
            "SELECT COUNT(*) FROM SupplierBills WHERE ABS(CAST(Total AS REAL) - (CAST(Subtotal AS REAL) + CAST(VatAmount AS REAL))) > 0.01");
        checks.Add(new CheckRow("فواتير: الإجمالي = الصافي + الضريبة", billCheck == 0m, "0 صف مخالف",
            (billCheck ?? -1).ToString(CultureInfo.InvariantCulture)));

        // ٣) المرتجع بيعكس مستحق المورد والمخزون
        if (receipt is not null)
        {
            var returned = sql.Scalar(
                $"SELECT IFNULL(SUM(CAST(Qty AS REAL) * CAST(UnitCost AS REAL)), 0) FROM SupplierReturns WHERE ReceiptId = {receipt.Id}");
            checks.Add(new CheckRow("مرتجع: قيمة المرتجع اتسجلت", (returned ?? 0m) > 0m, "> 0",
                (returned ?? 0m).ToString("N2", CultureInfo.InvariantCulture)));
        }

        // ٤) الاستلام مابيخليش المستلم أكبر من المطلوب على الأمر
        var over = sql.Scalar(
            "SELECT COUNT(*) FROM PurchaseOrderLines WHERE CAST(ReceivedQty AS REAL) > CAST(Qty AS REAL) + 0.001");
        checks.Add(new CheckRow("استلام: المستلم ≤ المطلوب", over == 0m, "0 سطر مخالف",
            (over ?? -1).ToString(CultureInfo.InvariantCulture)));

        // ٥) مفيش أمر شراء محذوف بيظهر في عدادات القسم
        var deleted = sql.Scalar("SELECT COUNT(*) FROM PurchaseOrders WHERE IsDeleted = 1");
        checks.Add(new CheckRow("أوامر: المحذوف معزول", deleted == 0m, "0 محذوف",
            (deleted ?? -1).ToString(CultureInfo.InvariantCulture)));

        return checks;
    }
}
