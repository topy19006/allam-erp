using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.ReportsBench;

/// <summary>
/// بيبني أقسام أي تقرير من الفهرس من نفس الداتا اللي في القاعدة — عشان التصدير الموحد
/// والتقارير المجدولة وحزمة الشهر كلهم يطلعوا من نفس المصدر.
/// </summary>
public sealed class BaselineBuilder
{
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    private readonly AppDbContext _db;
    private readonly IClock _clock;
    private readonly ReportsAnalyticsService _analytics;

    public BaselineBuilder(AppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
        _analytics = new ReportsAnalyticsService(db, clock);
    }

    private static string Money(decimal value) => value.ToString("N2", Culture);
    private static string Qty(decimal value) => value.ToString("N2", Culture);

    public async Task<IReadOnlyList<ExportSection>> BuildAsync(string reportKey, DateOnly from, DateOnly to,
        CancellationToken cancellationToken = default)
    {
        switch (reportKey)
        {
            case "sales":
                return await SalesAsync(from, to, cancellationToken);
            case "stock":
                return await StockAsync(from, to, cancellationToken);
            case "purchases":
                return await PurchasesAsync(from, to, cancellationToken);
            case "profit":
                return await ProfitAsync(from, to, cancellationToken);
            case "productivity":
                return await ProductivityAsync(from, to, cancellationToken);
            case "waste":
                return await WasteAsync(from, to, cancellationToken);
            case "idle":
                return await IdleAsync(cancellationToken);
            case "compare":
                return await CompareAsync(from, to, cancellationToken);
            case "quality":
                return await QualityAsync(from, to, cancellationToken);
            case "jobs":
                return await JobsAsync(from, to, cancellationToken);
            case "payroll":
                return await PayrollAsync(from, to, cancellationToken);
            case "trial":
                return await TrialAsync(to, cancellationToken);
            default:
                return new[] { ExportSection.Empty("التقرير") };
        }
    }

    private async Task<IReadOnlyList<ExportSection>> SalesAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var invoices = await _db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.InvoiceDate >= from && i.InvoiceDate <= to)
            .Select(i => new { i.InvoiceNumber, i.InvoiceDate, i.CustomerId, i.Total, i.PaidAmount })
            .ToListAsync(ct);
        var customers = await _db.Customers.ToDictionaryAsync(c => c.Id, c => c.Name, ct);

        var rows = invoices.OrderBy(i => i.InvoiceDate).Select(i => (IReadOnlyList<string>)new[]
        {
            i.InvoiceDate.ToString("dd/MM/yyyy", Culture),
            i.InvoiceNumber,
            customers.TryGetValue(i.CustomerId, out var name) ? name : "عميل",
            Money(i.Total),
            Money(i.PaidAmount),
            Money(i.Total - i.PaidAmount)
        }).ToList();

        return new[]
        {
            new ExportSection("فواتير الفترة",
                new[] { new ExportColumn("التاريخ", 1f), new ExportColumn("الفاتورة", 1.2f), new ExportColumn("العميل", 2f), new ExportColumn("الإجمالي", 1.2f, true), new ExportColumn("المدفوع", 1.2f, true), new ExportColumn("الباقي", 1.2f, true) },
                rows,
                new[]
                {
                    $"{invoices.Count.ToString("N0", CultureInfo.InvariantCulture)} فاتورة",
                    $"الإجمالي {Money(invoices.Sum(i => i.Total))}",
                    $"المتبقي {Money(invoices.Sum(i => i.Total - i.PaidAmount))}"
                })
        };
    }

    private async Task<IReadOnlyList<ExportSection>> StockAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var start = LocalDayRange.StartUtc(from);
        var end = LocalDayRange.EndUtcInclusive(to);
        var movements = await _db.StockMovements.AsNoTracking()
            .Where(m => m.CreatedAt >= start && m.CreatedAt <= end)
            .Select(m => new { m.ItemId, m.MovementType, m.Qty, m.TotalCost, m.CreatedAt })
            .ToListAsync(ct);
        var items = await _db.Items.ToDictionaryAsync(i => i.Id, i => i.Name, ct);

        var rows = movements
            .GroupBy(m => m.ItemId)
            .Select(g => (IReadOnlyList<string>)new[]
            {
                items.TryGetValue(g.Key, out var name) ? name : $"صنف #{g.Key}",
                Qty(g.Where(x => x.MovementType == "in").Sum(x => x.Qty)),
                Qty(g.Where(x => x.MovementType == "out").Sum(x => x.Qty)),
                Money(g.Sum(x => x.TotalCost))
            })
            .ToList();

        return new[]
        {
            new ExportSection("حركة المخزون",
                new[] { new ExportColumn("الصنف", 2.4f), new ExportColumn("الوارد", 1f, true), new ExportColumn("المنصرف", 1f, true), new ExportColumn("القيمة", 1.2f, true) },
                rows, new[] { $"{movements.Count.ToString("N0", CultureInfo.InvariantCulture)} حركة في الفترة" })
        };
    }

    private async Task<IReadOnlyList<ExportSection>> PurchasesAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var orders = await _db.PurchaseOrders.AsNoTracking()
            .Where(p => !p.IsDeleted && p.OrderDate >= from && p.OrderDate <= to)
            .Select(p => new { p.PoNumber, p.OrderDate, p.SupplierId, p.Status, p.Total })
            .ToListAsync(ct);
        var suppliers = await _db.Suppliers.ToDictionaryAsync(s => s.Id, s => s.Name, ct);

        var rows = orders.OrderBy(p => p.OrderDate).Select(p => (IReadOnlyList<string>)new[]
        {
            p.OrderDate.ToString("dd/MM/yyyy", Culture), p.PoNumber,
            suppliers.TryGetValue(p.SupplierId, out var name) ? name : "مورد", p.Status, Money(p.Total)
        }).ToList();

        return new[]
        {
            new ExportSection("أوامر الشراء",
                new[] { new ExportColumn("التاريخ", 1f), new ExportColumn("الأمر", 1.2f), new ExportColumn("المورد", 2f), new ExportColumn("الحالة", 1f), new ExportColumn("الإجمالي", 1.2f, true) },
                rows, new[] { $"{orders.Count.ToString("N0", CultureInfo.InvariantCulture)} أمر", $"الإجمالي {Money(orders.Sum(p => p.Total))}" })
        };
    }

    private async Task<IReadOnlyList<ExportSection>> ProfitAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var report = await _analytics.ProfitabilityAsync(from, to, ct);
        var rows = report.Rows.Select(r => (IReadOnlyList<string>)new[]
        {
            r.OrderNumber, r.Customer, r.Qty.ToString("N0", Culture), Money(r.Revenue), Money(r.Materials),
            Money(r.Labor), Money(r.Waste), Money(r.Cost), Money(r.Profit),
            r.MarginPct is { } margin ? margin.ToString("0.0", Culture) + "٪" : "—", Money(r.ProfitPerPiece)
        }).ToList();

        return new[]
        {
            new ExportSection("ربحية كل أمر",
                new[] { new ExportColumn("الأمر", 1.2f), new ExportColumn("العميل", 1.8f), new ExportColumn("الكمية", 0.8f, true), new ExportColumn("الإيراد", 1f, true), new ExportColumn("خامات", 1f, true), new ExportColumn("عمالة", 1f, true), new ExportColumn("هالك", 0.9f, true), new ExportColumn("التكلفة", 1f, true), new ExportColumn("الربح", 1f, true), new ExportColumn("النسبة", 0.8f, true), new ExportColumn("ربح القطعة", 1f, true) },
                rows,
                new[] { $"الإيراد {Money(report.Revenue)}", $"التكلفة {Money(report.Cost)}", $"الربح {Money(report.Profit)}" })
        };
    }

    private async Task<IReadOnlyList<ExportSection>> ProductivityAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var report = await _analytics.ProductivityAsync(from, to, ct);
        var stages = report.Stages.Select(s => (IReadOnlyList<string>)new[]
        {
            s.Stage, s.Qty.ToString("N0", Culture), s.Defect.ToString("N0", Culture),
            s.PerDay.ToString("0.0", Culture), s.PrevPerDay.ToString("0.0", Culture),
            s.DeltaPct.ToString("0.0", Culture) + "٪"
        }).ToList();

        return new[]
        {
            new ExportSection("إنتاجية المراحل",
                new[] { new ExportColumn("المرحلة", 2f), new ExportColumn("سليم", 1f, true), new ExportColumn("هالك", 1f, true), new ExportColumn("قطعة/يوم", 1.2f, true), new ExportColumn("السابقة", 1.2f, true), new ExportColumn("الفرق", 1f, true) },
                stages,
                new[] { $"الورشة {report.TotalPerDay:0.0} قطعة/يوم", $"الفترة السابقة {report.PreviousPerDay:0.0}" })
        };
    }

    private async Task<IReadOnlyList<ExportSection>> WasteAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var report = await _analytics.WasteAsync(from, to, ct);
        var reasons = report.Reasons.Select(r => (IReadOnlyList<string>)new[]
        {
            r.Reason, r.Stage, r.Qty.ToString("N0", Culture), Money(r.Value),
            r.Share.ToString("0.0", Culture) + "٪"
        }).ToList();

        return new[]
        {
            new ExportSection("أسباب الهالك مرتبة",
                new[] { new ExportColumn("السبب", 2.2f), new ExportColumn("المرحلة", 1.4f), new ExportColumn("الكمية", 0.9f, true), new ExportColumn("القيمة", 1.2f, true), new ExportColumn("النسبة", 0.9f, true) },
                reasons,
                new[] { $"الكمية {report.TotalQty.ToString("N0", CultureInfo.InvariantCulture)}", $"القيمة {Money(report.TotalValue)}" })
        };
    }

    private async Task<IReadOnlyList<ExportSection>> IdleAsync(CancellationToken ct)
    {
        var report = await _analytics.IdleStockAsync(ct);
        var rows = report.Idle90.Concat(report.Idle60).Select(r => (IReadOnlyList<string>)new[]
        {
            r.Sku, r.Name, Qty(r.Qty), Money(r.Value), r.LastMovement,
            r.DaysIdle >= 999 ? "—" : r.DaysIdle.ToString("N0", Culture)
        }).ToList();

        return new[]
        {
            new ExportSection("المخزون الراكد",
                new[] { new ExportColumn("الكود", 1f), new ExportColumn("الصنف", 2.4f), new ExportColumn("الرصيد", 1f, true), new ExportColumn("القيمة", 1.2f, true), new ExportColumn("آخر حركة", 1.2f, true), new ExportColumn("أيام", 0.9f, true) },
                rows, new[] { $"القيمة المحبوسة {Money(report.IdleValue)}" })
        };
    }

    private async Task<IReadOnlyList<ExportSection>> CompareAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var period = to.DayNumber - from.DayNumber + 1;
        var previousTo = from.AddDays(-1);
        var previousFrom = previousTo.AddDays(-(period - 1));
        var comparison = await _analytics.CompareAsync(from, to, previousFrom, previousTo, "department", ct);

        var rows = comparison.Rows.Select(r => (IReadOnlyList<string>)new[]
        {
            r.Label, Money(r.First), Money(r.Second), Money(r.Diff),
            r.DiffPct.ToString("0.0", Culture) + "٪"
        }).ToList();

        return new[]
        {
            new ExportSection("مقارنة الفترة بالفترة اللي قبلها",
                new[] { new ExportColumn("البند", 2.4f), new ExportColumn("الفترة", 1.2f, true), new ExportColumn("السابقة", 1.2f, true), new ExportColumn("الفرق", 1.2f, true), new ExportColumn("النسبة", 1f, true) },
                rows,
                new[] { $"الفترة {Money(comparison.FirstTotal)}", $"السابقة {Money(comparison.SecondTotal)}" })
        };
    }

    private async Task<IReadOnlyList<ExportSection>> QualityAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var report = await _analytics.QualityAsync(from, to, ct);
        var rows = report.Issues.Select(i => (IReadOnlyList<string>)new[]
        {
            i.Date.ToString("dd/MM/yyyy", Culture), i.Customer, i.Design, i.IssueType,
            i.Qty.ToString("N0", Culture), Money(i.Cost), i.Reason
        }).ToList();

        return new[]
        {
            new ExportSection("المشاكل والمرتجعات",
                new[] { new ExportColumn("التاريخ", 1f, true), new ExportColumn("العميل", 1.8f), new ExportColumn("التصميم", 1.6f), new ExportColumn("النوع", 1.2f), new ExportColumn("الكمية", 0.8f, true), new ExportColumn("التكلفة", 1f, true), new ExportColumn("السبب", 2f) },
                rows,
                new[] { $"{report.TotalIssues.ToString("N0", CultureInfo.InvariantCulture)} مشكلة", $"{report.TotalQty.ToString("N0", CultureInfo.InvariantCulture)} قطعة", $"التكلفة {Money(report.TotalCost)}" })
        };
    }

    private async Task<IReadOnlyList<ExportSection>> JobsAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var start = LocalDayRange.StartUtc(from);
        var end = LocalDayRange.EndUtcInclusive(to);
        var jobs = await _db.PrintingJobs.AsNoTracking()
            .Where(j => !j.IsDeleted && j.CreatedAt >= start && j.CreatedAt <= end)
            .Select(j => new { j.JobNumber, j.DesignName, j.CustomerId, j.QtyRequired, j.QtyPrinted, j.DefectQty, j.Status })
            .ToListAsync(ct);
        var customers = await _db.Customers.ToDictionaryAsync(c => c.Id, c => c.Name, ct);

        var rows = jobs.Select(j => (IReadOnlyList<string>)new[]
        {
            j.JobNumber, string.IsNullOrWhiteSpace(j.DesignName) ? "—" : j.DesignName!,
            customers.TryGetValue(j.CustomerId, out var name) ? name : "عميل",
            j.QtyRequired.ToString("N0", Culture), j.QtyPrinted.ToString("N0", Culture),
            j.DefectQty.ToString("N0", Culture), j.Status
        }).ToList();

        return new[]
        {
            new ExportSection("أوامر الطباعة",
                new[] { new ExportColumn("الأمر", 1.2f), new ExportColumn("التصميم", 1.8f), new ExportColumn("العميل", 1.8f), new ExportColumn("مطلوب", 0.9f, true), new ExportColumn("مطبوع", 0.9f, true), new ExportColumn("تالف", 0.8f, true), new ExportColumn("الحالة", 1f) },
                rows, new[] { $"{jobs.Count.ToString("N0", CultureInfo.InvariantCulture)} أمر" })
        };
    }

    private async Task<IReadOnlyList<ExportSection>> PayrollAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var month = from.ToString("yyyy-MM", Culture);
        var runs = await _db.PayrollRuns.AsNoTracking()
            .Where(r => r.Month == month)
            .Select(r => new { r.Id, r.Month, r.Status, r.TotalNet })
            .ToListAsync(ct);
        var runIds = runs.Select(r => r.Id).ToList();
        var lines = await _db.PayrollLines.AsNoTracking()
            .Where(l => runIds.Contains(l.PayrollRunId))
            .Select(l => new { l.PayrollRunId, l.EmployeeId, l.NetPay })
            .ToListAsync(ct);
        var employees = await _db.Employees.ToDictionaryAsync(e => e.Id, e => e.FullName, ct);

        var rows = lines.Select(l => (IReadOnlyList<string>)new[]
        {
            runs.FirstOrDefault(r => r.Id == l.PayrollRunId)?.Month ?? month,
            employees.TryGetValue(l.EmployeeId, out var name) ? name : $"موظف #{l.EmployeeId}",
            Money(l.NetPay)
        }).ToList();

        return new[]
        {
            new ExportSection("الأجور والمستحقات",
                new[] { new ExportColumn("الشهر", 1f, true), new ExportColumn("الموظف", 2.4f), new ExportColumn("الصافي", 1.4f, true) },
                rows, new[] { $"{lines.Count.ToString("N0", CultureInfo.InvariantCulture)} سطر", $"الإجمالي {Money(runs.Sum(r => r.TotalNet))}" })
        };
    }

    private async Task<IReadOnlyList<ExportSection>> TrialAsync(DateOnly to, CancellationToken ct)
    {
        var lines = await _db.JournalLines.AsNoTracking()
            .Where(l => _db.JournalEntries.Any(e => e.Id == l.JournalEntryId && e.EntryDate <= to))
            .Select(l => new { l.AccountId, l.Debit, l.Credit })
            .ToListAsync(ct);
        var accounts = await _db.Accounts.ToDictionaryAsync(a => a.Id, a => new { a.Code, a.Name }, ct);

        var rows = lines.GroupBy(l => l.AccountId).Select(g =>
        {
            var account = accounts.TryGetValue(g.Key, out var found) ? found : null;
            var debit = g.Sum(x => x.Debit);
            var credit = g.Sum(x => x.Credit);
            return (IReadOnlyList<string>)new[]
            {
                account?.Code ?? g.Key.ToString(Culture), account?.Name ?? "حساب", Money(debit), Money(credit),
                Money(debit - credit)
            };
        }).ToList();

        return new[]
        {
            new ExportSection("ميزان المراجعة",
                new[] { new ExportColumn("الكود", 1f), new ExportColumn("الحساب", 2.4f), new ExportColumn("مدين", 1.2f, true), new ExportColumn("دائن", 1.2f, true), new ExportColumn("الرصيد", 1.2f, true) },
                rows,
                new[] { $"مدين {Money(lines.Sum(l => l.Debit))}", $"دائن {Money(lines.Sum(l => l.Credit))}" })
        };
    }
}
