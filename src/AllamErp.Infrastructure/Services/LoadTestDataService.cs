using System.Diagnostics;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Infrastructure.Performance;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Services;

/// <summary>قياس شاشة/استعلام على بيانات كبيرة (بند ٨٤).</summary>
public sealed record LoadProbe(string Name, double Milliseconds, int Rows)
{
    public bool IsSlow => Milliseconds > 2000;

    public string Summary => $"{Name}: {(Milliseconds).ToString("N0", CultureInfo.InvariantCulture)}ms ({Rows} صف){(IsSlow ? " — أبطأ من ٢ ثانية" : string.Empty)}";
}

/// <summary>تقرير اختبار الحمل.</summary>
public sealed record LoadTestReport(int Invoices, int Movements, IReadOnlyList<LoadProbe> Probes, DateTime At)
{
    public IReadOnlyList<LoadProbe> Slow => Probes.Where(p => p.IsSlow).ToList();

    public string Summary => Slow.Count == 0
        ? $"كل الاستعلامات تحت ٢ ثانية ({Probes.Count} قياس)"
        : $"{Slow.Count} استعلام عدّى ٢ ثانية: " + string.Join(" · ", Slow.Select(p => p.Name));
}

/// <summary>
/// توليد بيانات حمل وقياس (بند ٨٤): ٥٠ ألف فاتورة و٢٠٠ ألف حركة مخزون،
/// وبعدها قياس زمن استعلامات الشاشات والتقارير — وكل شاشة تعدّي ٢ ثانية بتظهر بالاسم.
/// </summary>
public sealed class LoadTestDataService
{
    private readonly AppDbContext _db;
    private readonly IClock _clock;
    private readonly IPerformanceMonitor _monitor;

    public LoadTestDataService(AppDbContext db, IClock clock, IPerformanceMonitor monitor)
    {
        _db = db;
        _clock = clock;
        _monitor = monitor;
    }

    public async Task<Result<LoadTestReport>> RunAsync(int invoices = 50000, int movements = 200000,
        IProgress<OperationProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        var customers = await _db.Customers.AsNoTracking().Select(c => c.Id).Take(200).ToListAsync(cancellationToken);
        var items = await _db.Items.AsNoTracking().Select(i => i.Id).Take(500).ToListAsync(cancellationToken);
        var warehouses = await _db.Warehouses.AsNoTracking().Select(w => w.Id).ToListAsync(cancellationToken);

        if (customers.Count == 0 || items.Count == 0 || warehouses.Count == 0)
            return Result.Failure<LoadTestReport>(new Error("loadtest.data",
                "لازم يكون فيه عملاء وأصناف ومخازن قبل اختبار الحمل — شغّل بيانات التدريب الأول"));

        // الاستيراد والتوليد بطبيعته طويل: بنرفع حد الاستعلام عشان مايتقطعش (بند ٨٦).
        using var unlimited = QueryBudget.UnlimitedScope();
        var random = new Random(4321);
        var today = _clock.Today;

        var done = 0;
        var batch = new List<Domain.Entities.Invoice>(500);

        for (var i = 0; i < invoices; i++)
        {
            var customer = customers[random.Next(customers.Count)];
            var date = today.AddDays(-random.Next(0, 730));
            var total = 100m + random.Next(0, 9000);

            var invoice = new Domain.Entities.Invoice
            {
                InvoiceNumber = $"LT-{i + 1:000000}",
                CustomerId = customer,
                InvoiceDate = date,
                DueDate = date.AddDays(30),
                Status = i % 5 == 0 ? "partially_paid" : i % 7 == 0 ? "draft" : "posted",
                Subtotal = total,
                VatRatePct = 14m,
                VatAmount = Math.Round(total * 0.14m, 2),
                Total = Math.Round(total * 1.14m, 2),
                PaidAmount = i % 3 == 0 ? Math.Round(total * 1.14m, 2) : 0m,
                CreatedAt = _clock.UtcNow
            };

            invoice.Lines.Add(new Domain.Entities.InvoiceLine
            {
                LineNo = 1,
                ItemId = items[random.Next(items.Count)],
                Description = "بند اختبار حمل",
                Qty = 10 + random.Next(0, 500),
                UnitPrice = 25m,
                Net = total,
                VatRatePct = 14m,
                Vat = Math.Round(total * 0.14m, 2),
                Total = Math.Round(total * 1.14m, 2)
            });

            batch.Add(invoice);
            done++;

            if (batch.Count >= 500)
            {
                _db.Invoices.AddRange(batch);
                await _db.SaveChangesAsync(cancellationToken);
                batch.Clear();
                progress?.Report(OperationProgress.Of(done, invoices + movements, $"فواتير {(done).ToString("N0", CultureInfo.InvariantCulture)}"));
                cancellationToken.ThrowIfCancellationRequested();
            }
        }

        if (batch.Count > 0)
        {
            _db.Invoices.AddRange(batch);
            await _db.SaveChangesAsync(cancellationToken);
        }

        _db.ChangeTracker.Clear();

        var movementBatch = new List<Domain.Entities.StockMovement>(2000);
        for (var i = 0; i < movements; i++)
        {
            movementBatch.Add(new Domain.Entities.StockMovement
            {
                ItemId = items[random.Next(items.Count)],
                WarehouseId = warehouses[random.Next(warehouses.Count)],
                MovementType = i % 2 == 0 ? "in" : "out",
                Qty = 1 + random.Next(0, 100),
                UnitCost = 10m + random.Next(0, 200),
                TotalCost = 100m,
                CreatedAt = _clock.UtcNow.AddDays(-random.Next(0, 730)),
                Reason = "اختبار حمل"
            });

            done++;
            if (movementBatch.Count >= 2000)
            {
                _db.StockMovements.AddRange(movementBatch);
                await _db.SaveChangesAsync(cancellationToken);
                movementBatch.Clear();
                progress?.Report(OperationProgress.Of(done, invoices + movements, $"حركات {(done - invoices).ToString("N0", CultureInfo.InvariantCulture)}"));
                cancellationToken.ThrowIfCancellationRequested();
            }
        }

        if (movementBatch.Count > 0)
        {
            _db.StockMovements.AddRange(movementBatch);
            await _db.SaveChangesAsync(cancellationToken);
        }

        _db.ChangeTracker.Clear();
        progress?.Report(OperationProgress.Of(done, invoices + movements, "قياس الشاشات"));

        var probes = await MeasureAsync(cancellationToken);
        return Result.Success(new LoadTestReport(invoices, movements, probes, _clock.UtcNow));
    }

    /// <summary>قياس استعلامات الشاشات الأساسية — نفس شكل الاستعلامات اللي الشاشات بتستخدمه.</summary>
    public async Task<IReadOnlyList<LoadProbe>> MeasureAsync(CancellationToken cancellationToken = default)
    {
        var probes = new List<LoadProbe>();
        var today = _clock.Today;
        var from = today.AddMonths(-6);
        var utcRange1 = LocalDayRange.StartUtc(from);

        probes.Add(await ProbeAsync("قائمة الفواتير (صفحة أولى)", async () =>
            await _db.Invoices.AsNoTracking()
                .Where(i => !i.IsDeleted && i.InvoiceDate >= from)
                .OrderByDescending(i => i.InvoiceDate)
                .Skip(0).Take(50).CountAsync(cancellationToken), cancellationToken));

        probes.Add(await ProbeAsync("عدد فواتير الفترة", async () =>
            await _db.Invoices.AsNoTracking()
                .CountAsync(i => !i.IsDeleted && i.InvoiceDate >= from, cancellationToken), cancellationToken));

        probes.Add(await ProbeAsync("حركة المخزون بالفترة", async () =>
            await _db.StockMovements.AsNoTracking()
                .CountAsync(m => m.CreatedAt >= utcRange1, cancellationToken), cancellationToken));

        probes.Add(await ProbeAsync("أعمار ديون العملاء", async () =>
            await _db.Invoices.AsNoTracking()
                .Where(i => !i.IsDeleted && i.Status != "paid")
                .GroupBy(i => i.CustomerId)
                .CountAsync(cancellationToken), cancellationToken));

        probes.Add(await ProbeAsync("تقرير المبيعات الشهري", async () =>
            await _db.Invoices.AsNoTracking()
                .Where(i => !i.IsDeleted && i.InvoiceDate >= from)
                .GroupBy(i => i.InvoiceDate.Month)
                .Select(g => new { Month = g.Key, Total = g.Sum(i => i.Total) })
                .CountAsync(cancellationToken), cancellationToken));

        return probes;
    }

    private async Task<LoadProbe> ProbeAsync(string name, Func<Task<int>> query, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        var rows = await query();
        watch.Stop();

        _monitor.RecordQuery(name, watch.Elapsed.TotalMilliseconds);
        return new LoadProbe(name, Math.Round(watch.Elapsed.TotalMilliseconds, 1), rows);
    }

    /// <summary>عدد الصفوف الحالي — بيتعرض في تقرير الحمل.</summary>
    public async Task<string> CountsAsync(CancellationToken cancellationToken = default)
    {
        var invoices = await _db.Invoices.CountAsync(cancellationToken);
        var movements = await _db.StockMovements.CountAsync(cancellationToken);
        return $"فواتير {(invoices).ToString("N0", CultureInfo.InvariantCulture)} · حركات مخزون {(movements).ToString("N0", CultureInfo.InvariantCulture)}";
    }
}
