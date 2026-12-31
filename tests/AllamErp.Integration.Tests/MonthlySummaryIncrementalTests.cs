using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// الملخصات وهي بتتحدّث مع كل حركة وكل فاتورة (مش بإعادة بناء): بعد ١٠ آلاف حركة و١٠ آلاف
/// فاتورة، الملخص لازم يساوي التجميع الحقيقي من التفصيلي بالقرش — صفر فرق.
/// </summary>
public sealed class MonthlySummaryIncrementalTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-summary-live-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public MonthlySummaryIncrementalTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();
    }

    private AppDbContext Db() => _scope.ServiceProvider.GetRequiredService<AppDbContext>();

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { if (File.Exists(_path)) File.Delete(_path); } catch (IOException) { }
    }

    [Fact]
    public async Task عشر_آلاف_حركة_وفاتورة_الملخص_يساوي_التجميع_الحقيقي()
    {
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        var clock = _scope.ServiceProvider.GetRequiredService<IClock>();

        var warehouse = new Warehouse { Code = "SUM-WH", NameAr = "مخزن الملخص" };
        db.Warehouses.Add(warehouse);
        await db.SaveChangesAsync();
        var warehouseId = warehouse.Id;
        var items = Enumerable.Range(0, 20)
            .Select(i => new Item { Sku = $"SUM-{i:00}", Name = $"صنف ملخص {i}" })
            .ToList();
        db.Items.AddRange(items);

        var customers = Enumerable.Range(0, 10)
            .Select(i => new Customer { Code = $"SUM-C-{i:00}", Name = $"عميل ملخص {i}", CreatedAt = clock.UtcNow })
            .ToList();
        db.Customers.AddRange(customers);
        await db.SaveChangesAsync();

        // ١٠ آلاف حركة على ٢٤ شهر و٢٠ صنف — بتتحفظ على دفعات زي الشغل الحقيقي.
        var start = new DateTime(2025, 1, 1, 9, 0, 0, DateTimeKind.Utc);
        var movements = Enumerable.Range(0, 10_000).Select(i => new StockMovement
        {
            ItemId = items[i % items.Count].Id,
            WarehouseId = warehouseId,
            MovementType = i % 3 == 0 ? "in" : "out",
            Qty = (i % 40) + 1,
            UnitCost = 10m + (i % 7),
            TotalCost = ((i % 40) + 1) * (10m + (i % 7)),
            CreatedAt = start.AddDays(i % 720).AddMinutes(i % 600)
        }).ToList();

        foreach (var batch in movements.Chunk(1_000))
        {
            db.StockMovements.AddRange(batch);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
        }

        // ١٠ آلاف فاتورة + مرتجعات، على نفس العشر عملاء.
        var invoices = Enumerable.Range(0, 10_000).Select(i => new Invoice
        {
            InvoiceNumber = $"INV-SUM-{i:000000}",
            CustomerId = customers[i % customers.Count].Id,
            InvoiceDate = DateOnly.FromDateTime(start.AddDays(i % 720)),
            Status = "issued",
            Subtotal = 100m + i % 500,
            Total = 100m + i % 500,
            CreatedAt = clock.UtcNow
        }).ToList();

        foreach (var batch in invoices.Chunk(1_000))
        {
            db.Invoices.AddRange(batch);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
        }

        // التحصيل من سندات القبض — نفس مصدر كشف الحساب.
        var cashBox = new CashBox { Code = "SUM-BOX", Name = "خزنة الملخص" };
        db.CashBoxes.Add(cashBox);
        await db.SaveChangesAsync();

        var receipts = Enumerable.Range(0, 2_000).Select(i => new Voucher
        {
            VoucherNumber = $"RC-SUM-{i:00000}",
            VoucherType = "receipt",
            CashBoxId = cashBox.Id,
            PartyType = "customer",
            PartyId = invoices[i].CustomerId,
            Amount = 20m + i % 90,
            BaseAmount = 20m + i % 90,
            VoucherDate = invoices[i].InvoiceDate,
            Status = "posted"
        }).ToList();

        db.Vouchers.AddRange(receipts);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var creditNotes = Enumerable.Range(0, 500).Select(i => new CreditNote
        {
            NoteNumber = $"CN-SUM-{i:0000}",
            InvoiceId = invoices[i].Id,
            CustomerId = invoices[i].CustomerId,
            IssueDate = invoices[i].InvoiceDate,
            Total = 50m + i % 30,
            CreatedAt = clock.UtcNow
        }).ToList();

        db.CreditNotes.AddRange(creditNotes);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        // ===== المقارنة: الملخص ضد التجميع الحقيقي من التفصيلي =====
        var expectedFlow = (await db.StockMovements.AsNoTracking()
                .Select(m => new { m.CreatedAt, m.ItemId, m.WarehouseId, m.MovementType, m.Qty, m.TotalCost })
                .ToListAsync())
            .GroupBy(m => (Month: m.CreatedAt.ToString("yyyy-MM"), m.ItemId, m.WarehouseId))
            .Select(g => new
            {
                g.Key.Month, g.Key.ItemId, g.Key.WarehouseId,
                PurchasedQty = g.Where(x => x.MovementType == "in").Sum(x => Math.Abs(x.Qty)),
                PurchasedValue = g.Where(x => x.MovementType == "in").Sum(x => x.TotalCost),
                ConsumedQty = g.Where(x => x.MovementType != "in").Sum(x => Math.Abs(x.Qty)),
                ConsumedValue = g.Where(x => x.MovementType != "in").Sum(x => x.TotalCost)
            })
            .OrderBy(x => x.Month).ThenBy(x => x.ItemId).ThenBy(x => x.WarehouseId)
            .ToList();

        var actualFlow = (await db.MonthlyItemFlowSummaries.AsNoTracking().ToListAsync())
            .OrderBy(x => x.Month).ThenBy(x => x.ItemId).ThenBy(x => x.WarehouseId)
            .ToList();

        actualFlow.Should().HaveCount(expectedFlow.Count, "صف لكل شهر/صنف/مخزن — لا زيادة ولا ناقص");
        for (var i = 0; i < expectedFlow.Count; i++)
        {
            actualFlow[i].Month.Should().Be(expectedFlow[i].Month);
            actualFlow[i].ItemId.Should().Be(expectedFlow[i].ItemId);
            actualFlow[i].WarehouseId.Should().Be(expectedFlow[i].WarehouseId);
            actualFlow[i].PurchasedQty.Should().Be(expectedFlow[i].PurchasedQty);
            actualFlow[i].PurchasedValue.Should().Be(expectedFlow[i].PurchasedValue);
            actualFlow[i].ConsumedQty.Should().Be(expectedFlow[i].ConsumedQty);
            actualFlow[i].ConsumedValue.Should().Be(expectedFlow[i].ConsumedValue);
        }

        var expectedBalance = (await db.Invoices.AsNoTracking()
                .Select(i => new { i.InvoiceDate, i.CustomerId, i.Total }).ToListAsync())
            .GroupBy(i => (Month: i.InvoiceDate.ToString("yyyy-MM"), i.CustomerId))
            .Select(g => new
            {
                g.Key.Month, g.Key.CustomerId,
                Invoiced = g.Sum(x => x.Total),
                Documents = g.Count()
            })
            .ToList();

        var collected = (await db.Vouchers.AsNoTracking()
                .Where(v => v.VoucherType == "receipt" && v.PartyType == "customer" && v.Status != "cancelled")
                .Select(v => new { v.VoucherDate, v.PartyId, v.BaseAmount }).ToListAsync())
            .GroupBy(v => (Month: v.VoucherDate.ToString("yyyy-MM"), CustomerId: v.PartyId!.Value))
            .ToDictionary(g => g.Key, g => g.Sum(x => x.BaseAmount));

        var credits = (await db.CreditNotes.AsNoTracking()
                .Select(n => new { n.IssueDate, n.CustomerId, n.Total }).ToListAsync())
            .GroupBy(n => (Month: n.IssueDate.ToString("yyyy-MM"), n.CustomerId))
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Total));

        var actualBalance = await db.MonthlyCustomerBalanceSummaries.AsNoTracking().ToListAsync();
        actualBalance.Should().HaveCount(expectedBalance.Count, "صف لكل شهر/عميل");

        foreach (var expected in expectedBalance)
        {
            var row = actualBalance.SingleOrDefault(x => x.Month == expected.Month && x.CustomerId == expected.CustomerId);
            row.Should().NotBeNull($"لازم يكون فيه صف لشهر {expected.Month} والعميل {expected.CustomerId}");
            row!.Invoiced.Should().Be(expected.Invoiced);
            row.Collected.Should().Be(collected.TryGetValue((expected.Month, expected.CustomerId), out var paid) ? paid : 0m);
            row.Documents.Should().Be(expected.Documents);
            row.Credited.Should().Be(credits.TryGetValue((expected.Month, expected.CustomerId), out var credit) ? credit : 0m);
            row.Remaining.Should().Be(row.Invoiced - row.Collected - row.Credited);
        }
    }

    [Fact]
    public async Task حفظ_فاتورة_واحدة_بيفضل_تحت_١٠٠_مللي_بعد_ما_الملخص_كبر()
    {
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        var clock = _scope.ServiceProvider.GetRequiredService<IClock>();

        var warehouse = new Warehouse { Code = "SAVE-WH", NameAr = "مخزن سرعة الحفظ" };
        db.Warehouses.Add(warehouse);
        await db.SaveChangesAsync();
        var warehouseId = warehouse.Id;
        var item = new Item { Sku = "SAVE-1", Name = "صنف سرعة الحفظ" };
        var customer = new Customer { Code = "SAVE-C", Name = "عميل سرعة الحفظ", CreatedAt = clock.UtcNow };
        db.Items.Add(item);
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var customers = Enumerable.Range(0, 500)
            .Select(i => new Customer { Code = $"SAVE-C-{i:000}", Name = $"عميل {i}", CreatedAt = clock.UtcNow })
            .ToList();
        db.Customers.AddRange(customers);
        var items = Enumerable.Range(0, 20)
            .Select(i => new Item { Sku = $"SAVE-I-{i:00}", Name = $"صنف {i}" })
            .ToList();
        db.Items.AddRange(items);
        await db.SaveChangesAsync();

        // ملخص كبير: ٢٠ ألف حركة على ٢٤ شهر × ٢٠ صنف × ٣ مخازن، و٢٠ ألف فاتورة على ١٢ شهر × ٥٠٠ عميل.
        // الزرع بـSQL مباشر بدل ٤٠ ألف صف عن طريق EF: الإعداد مش هو اللي بيتقاس، ومش عايزينه
        // يبقى سبب فشل الاختبار على ماكينة بطيئة. الأعمدة العشرية مخزّنة ×١٠^٤ فالقيم
        // بتتكتب بوحدتها (١ ج.م = ١٠٠٠٠).
        await db.Database.ExecuteSqlRawAsync("""
            WITH RECURSIVE n(i) AS (SELECT 0 UNION ALL SELECT i + 1 FROM n WHERE i < 19999)
            INSERT INTO StockMovements (ItemId, WarehouseId, MovementType, Qty, UnitCost, TotalCost, CreatedAt)
            SELECT (SELECT Id FROM Items WHERE Sku = 'SAVE-I-' || printf('%02d', i % 20)),
                   {0},
                   CASE WHEN i % 2 = 0 THEN 'in' ELSE 'out' END,
                   ((i % 30) + 1) * 10000,
                   0,
                   ((i % 30) + 1) * 10000,
                   datetime('2025-01-01 09:00:00', '+' || (i % 720) || ' days')
            FROM n;
            """, warehouseId);

        await db.Database.ExecuteSqlRawAsync("""
            WITH RECURSIVE n(i) AS (SELECT 0 UNION ALL SELECT i + 1 FROM n WHERE i < 19999)
            INSERT INTO Invoices (InvoiceNumber, CustomerId, InvoiceDate, Status, Kind, DiscountKind, CurrencyCode,
                                  Subtotal, DiscountValue, DiscountAmount, AdditionAmount, VatAmount, VatRatePct,
                                  Total, PaidAmount, FxRate, BaseTotal, CogsAmount, CogsPosted, CommissionPosted,
                                  CommissionPct, CommissionAmount, InstallmentCount, CreatedAt, IsDeleted, RowVersion)
            SELECT 'INV-SAVE-' || printf('%06d', i),
                   (SELECT Id FROM Customers WHERE Code = 'SAVE-C-' || printf('%03d', i % 500)),
                   date('2025-01-01', '+' || (i % 360) || ' days'),
                   'issued', 'normal', 'none', 'EGP',
                   200 * 10000, 0, 0, 0, 0, 0,
                   200 * 10000, 0, 10000, 200 * 10000, 0, 0, 0,
                   0, 0, 0,
                   datetime('now'), 0, x'00000000'
            FROM n;
            """);

        // الملخص بيتعمل مرة واحدة من التفصيلي (زي التشغيل الحقيقي بعد الترقية) — والتوقيت
        // بعد كده على حفظ فاتورة واحدة بس.
        await _scope.ServiceProvider.GetRequiredService<MonthlySummaryService>().RebuildAsync();

        var single = new Invoice
        {
            InvoiceNumber = "INV-SAVE-SINGLE",
            CustomerId = customer.Id,
            InvoiceDate = new DateOnly(2026, 6, 15),
            Status = "issued",
            Subtotal = 500m,
            Total = 500m,
            PaidAmount = 100m,
            CreatedAt = clock.UtcNow
        };

        // الحفظ الأول بعد الزرع بيشيل تكلفة التهيئة (خطة الاستعلام + JIT) — بنقيس الحفظ
        // المستقر، زي ما بيحصل في الاستخدام العادي بعد أول عملية.
        var warmup = new Invoice
        {
            InvoiceNumber = "INV-SAVE-WARMUP",
            CustomerId = customer.Id,
            InvoiceDate = new DateOnly(2026, 6, 1),
            Status = "issued",
            Subtotal = 100m,
            Total = 100m,
            PaidAmount = 0m,
            CreatedAt = clock.UtcNow
        };
        db.Invoices.Add(warmup);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        db.Invoices.Add(single);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await db.SaveChangesAsync();
        watch.Stop();
        Console.WriteLine($"حفظ فاتورة واحدة: {watch.ElapsedMilliseconds}ms");

        watch.ElapsedMilliseconds.Should().BeLessThan(100,
            "حفظ فاتورة عادية لازم يفضل تحت ١٠٠ مللي حتى والملخص كبير — لو عدّى، الملخص يتحدّث بالـrebuild الدوري بدل كل حفظ");
    }

    [Fact]
    public async Task كشف_الحساب_بيعرض_رصيد_أول_وآخر_كل_شهر_مطابق_للملخص_وللتفصيلي()
    {
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        var clock = _scope.ServiceProvider.GetRequiredService<IClock>();

        var customer = new Customer { Code = "STMT-C", Name = "عميل الكشف", OpeningBalance = 500m, CreatedAt = clock.UtcNow };
        var cashBox = new CashBox { Code = "STMT-BOX", Name = "خزنة الكشف" };
        db.Customers.Add(customer);
        db.CashBoxes.Add(cashBox);
        await db.SaveChangesAsync();

        // ٣ شهور: فاتورة وتحصيل في كل شهر.
        var months = new[] { new DateOnly(2026, 1, 10), new DateOnly(2026, 2, 12), new DateOnly(2026, 3, 15) };
        for (var i = 0; i < months.Length; i++)
        {
            db.Invoices.Add(new Invoice
            {
                InvoiceNumber = $"INV-STMT-{i}",
                CustomerId = customer.Id,
                InvoiceDate = months[i],
                Status = "issued",
                Subtotal = 1_000m * (i + 1),
                Total = 1_000m * (i + 1),
                CreatedAt = clock.UtcNow
            });
            db.Vouchers.Add(new Voucher
            {
                VoucherNumber = $"RC-STMT-{i}",
                VoucherType = "receipt",
                CashBoxId = cashBox.Id,
                PartyType = "customer",
                PartyId = customer.Id,
                Amount = 400m,
                BaseAmount = 400m,
                VoucherDate = months[i],
                Status = "posted"
            });
            await db.SaveChangesAsync();
        }

        var service = new AllamErp.Application.Services.ReportsAnalyticsService(db, clock);
        var balances = await service.MonthlyBalancesAsync(customer.Id, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31));

        balances.SummaryBuilt.Should().BeTrue("الملخص بيتحدّث مع كل فاتورة وسند");
        balances.Rows.Should().HaveCount(3);

        // ٥٠٠ افتتاحي + ١٠٠٠ − ٤٠٠ = ١١٠٠ آخر يناير، + ٢٠٠٠ − ٤٠٠ = ٢٧٠٠ آخر فبراير، + ٣٠٠٠ − ٤٠٠ = ٥٣٠٠ آخر مارس.
        balances.Rows[0].Opening.Should().Be(500m);
        balances.Rows[0].Closing.Should().Be(1_100m);
        balances.Rows[1].Opening.Should().Be(1_100m);
        balances.Rows[1].Closing.Should().Be(2_700m);
        balances.Rows[2].Opening.Should().Be(2_700m);
        balances.Rows[2].Closing.Should().Be(5_300m);
        balances.Rows[2].Change.Should().Be(2_600m);

        // كشف الحساب نفسه لازم يوصل لنفس الرقم.
        var statement = await service.StatementAsync(customer.Id, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31));
        statement!.Balance.Should().Be(5_300m);

        // لو الملخص اتمسح: نفس الأرقام لكن الشاشة بتقول «الملخص مش مبني».
        await db.MonthlyCustomerBalanceSummaries.ExecuteDeleteAsync();
        var fromDetail = await service.MonthlyBalancesAsync(customer.Id, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31));

        fromDetail.SummaryBuilt.Should().BeFalse("مفيش صفوف ملخص — الشاشة بتقول اضغط إعادة البناء");
        fromDetail.Rows.Select(r => r.Closing).Should().Equal(balances.Rows.Select(r => r.Closing));
    }
}
