using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record DashboardKpis(decimal StockValue, decimal MonthSales, int LateOrders, int OpenOrders,
    int ItemsBelowMinimum, IReadOnlyList<double> SalesSpark, IReadOnlyList<double> OrdersSpark);

public sealed record AttentionRow(string Document, string Party, string Issue, string? DueDate, string Status,
    string StatusTone);

public sealed record ProductionDay(string Day, int Qty, string DateLabel);

public sealed record ShortageRow(string Item, string Detail, string Level);

public sealed record ActiveOrderRow(string Document, string Customer, string Product, int Qty, string Stage,
    string Due, string Status, string Tone);

public sealed record OrderTotals(int Orders, int Customers, int Qty, decimal Value);

public sealed record DashboardSnapshot(DashboardKpis Kpis, IReadOnlyList<ActiveOrderRow> Orders,
    OrderTotals Totals, IReadOnlyList<ProductionDay> ProductionWeek, IReadOnlyList<ShortageRow> Shortages,
    int AttentionTotal);

/// <summary>Read model for the dashboard: indicators, active orders, weekly production and shortages.</summary>
public sealed class DashboardService
{
    private readonly IAppDbContext _db;
    private readonly AllamErp.Shared.IClock _clock;

    public DashboardService(IAppDbContext db, AllamErp.Shared.IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task<DashboardSnapshot> LoadAsync(CancellationToken cancellationToken = default)
    {
        var today = _clock.Today;
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var weekStart = today.AddDays(-6);

        var stockRows = await (
            from balance in _db.StockBalances
            join item in _db.Items on balance.ItemId equals item.Id
            select new { balance.Qty, ItemAvgCost = item.AvgCost, WarehouseAvgCost = balance.AvgCost, item.MinQty, item.Name }).ToListAsync(cancellationToken);

        var stockValue = RoundingPolicy.Money(stockRows.Sum(r => r.Qty * (r.WarehouseAvgCost ?? r.ItemAvgCost)));
        var belowMinimum = stockRows.Count(r => r.MinQty > 0 && r.Qty < r.MinQty);

        // «مبيعات الشهر» بنفس قاعدة القيد اللي بيرحّل الفاتورة: الأساس + الإضافات قبل الضريبة،
        // وبالعملة الأساسية (× سعر الصرف). قبل كده كان بيجمع `Total`، فكان بيشمل الضريبة
        // وفواتير العملة الأجنبية كانت بتتحسب بعملتها هي — يعني رقم الرئيسية غير رقم إيراد الدفتر.
        var monthInvoices = await _db.Invoices
            .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.InvoiceDate >= monthStart && i.InvoiceDate <= today)
            .Select(i => new { i.Subtotal, i.AdditionAmount, i.FxRate })
            .ToListAsync(cancellationToken);
        var monthSales = monthInvoices.Sum(i => RevenueBase(i.Subtotal, i.AdditionAmount, i.FxRate));

        var openStatuses = new[] { "completed", "delivered", "cancelled" };

        var openOrders = await _db.ProductionOrders
            .CountAsync(o => !o.IsDeleted && !openStatuses.Contains(o.Status), cancellationToken);

        var lateOrders = await _db.ProductionOrders
            .CountAsync(o => !o.IsDeleted && o.DueDate < today && !openStatuses.Contains(o.Status), cancellationToken);

        var active = await _db.ProductionOrders
            .Where(o => !o.IsDeleted && !openStatuses.Contains(o.Status))
            .OrderBy(o => o.DueDate)
            .Take(5)
            .ToListAsync(cancellationToken);

        // عميل واحد لكل أمر = ٥ رحلات لقاعدة البيانات في أول شاشة بتتفتح.
        // استعلام واحد لأسماء العملاء كلهم.
        var customerIds = active.Select(o => o.CustomerId).Distinct().ToList();
        var customerNames = await _db.Customers
            .Where(c => customerIds.Contains(c.Id))
            .Select(c => new { c.Id, c.Name })
            .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

        var orders = new List<ActiveOrderRow>();
        foreach (var order in active)
        {
            customerNames.TryGetValue(order.CustomerId, out var customer);
            var stage = order.Department == "printing" ? "طباعة" : "خياطة";
            var tone = order.DueDate < today ? "danger"
                : order.Status is "paused" or "onhold" ? "warning" : "info";
            var statusText = order.DueDate < today ? "متأخر"
                : order.Status is "paused" or "onhold" ? "متوقف" : "قيد التنفيذ";
            orders.Add(new ActiveOrderRow(order.OrderNumber, customer ?? "-",
                string.IsNullOrWhiteSpace(order.ProductName) ? "—" : order.ProductName!,
                order.Qty, stage, order.DueDate.ToString("dd/MM/yyyy"), statusText, tone));
        }

        var allActive = await _db.ProductionOrders
            .Where(o => !o.IsDeleted && !openStatuses.Contains(o.Status))
            .Select(o => new { o.CustomerId, o.Qty, o.SalePrice })
            .ToListAsync(cancellationToken);

        var totals = new OrderTotals(allActive.Count, allActive.Select(o => o.CustomerId).Distinct().Count(),
            allActive.Sum(o => o.Qty), RoundingPolicy.Money(allActive.Sum(o => o.Qty * o.SalePrice)));

        var logs = await _db.ProductionLogs
            .Where(l => l.WorkDate >= weekStart && l.WorkDate <= today)
            .GroupBy(l => l.WorkDate)
            .Select(g => new { Day = g.Key, Qty = g.Sum(x => x.QtyGood) })
            .ToListAsync(cancellationToken);

        var salesByDay = (await _db.Invoices
                .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.InvoiceDate >= weekStart
                            && i.InvoiceDate <= today)
                .Select(i => new { i.InvoiceDate, i.Subtotal, i.AdditionAmount, i.FxRate })
                .ToListAsync(cancellationToken))
            .GroupBy(i => i.InvoiceDate)
            .Select(g => new
            {
                Day = g.Key,
                Total = g.Sum(x => RevenueBase(x.Subtotal, x.AdditionAmount, x.FxRate))
            })
            .ToList();

        var createdByDay = await _db.ProductionOrders
            .Where(o => !o.IsDeleted && o.OrderDate >= weekStart && o.OrderDate <= today)
            .GroupBy(o => o.OrderDate)
            .Select(g => new { Day = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);

        var productionWeek = new List<ProductionDay>();
        var salesSpark = new List<double>();
        var ordersSpark = new List<double>();
        var culture = new System.Globalization.CultureInfo("ar-EG");
        for (var i = 6; i >= 0; i--)
        {
            var day = today.AddDays(-i);
            var qty = logs.FirstOrDefault(l => l.Day == day)?.Qty ?? 0;
            productionWeek.Add(new ProductionDay(day.ToString("dddd", culture), qty, day.ToString("dd/MM")));
            salesSpark.Add((double)(salesByDay.FirstOrDefault(x => x.Day == day)?.Total ?? 0m));
            ordersSpark.Add(createdByDay.FirstOrDefault(x => x.Day == day)?.Count ?? 0);
        }

        var shortages = stockRows
            .Where(r => r.MinQty > 0 && r.Qty < r.MinQty)
            .OrderBy(r => r.Qty / r.MinQty)
            .Take(5)
            .Select(r => new ShortageRow(r.Name,
                $"متاح {r.Qty:0.##} — الحد الأدنى {r.MinQty:0.##}",
                r.Qty <= 0 ? "حد" : r.Qty < r.MinQty / 2 ? "منخفض" : "متوسط"))
            .ToList();

        // المتأخرات بنفس مصدر باقي الشاشات (`InvoicePaymentLedger`): المتبقي بعد الدفعات
        // وسندات القبض والإشعارات الدائنة. قبل كده كانت الرئيسية بتعدّ `Total - PaidAmount`،
        // فكانت بتعدّ فواتير مسددة بسند قبض أو بإشعار دائن على إنها متأخرة.
        var overdueInvoices = await InvoicePaymentLedger.OpenInvoicesAsync(_db, today, cancellationToken,
            dueBefore: today);
        var attentionTotal = lateOrders + belowMinimum + overdueInvoices.Count;

        var kpis = new DashboardKpis(stockValue, RoundingPolicy.Money(monthSales), lateOrders, openOrders,
            belowMinimum, salesSpark, ordersSpark);

        return new DashboardSnapshot(kpis, orders, totals, productionWeek, shortages, attentionTotal);
    }

    /// <summary>إيراد الفاتورة بالعملة الأساسية: (الأساس + الإضافات) × سعر الصرف — نفس حساب القيد.</summary>
    private static decimal RevenueBase(decimal subtotal, decimal addition, decimal fxRate)
    {
        var fx = fxRate <= 0m ? 1m : fxRate;
        return RoundingPolicy.Money((subtotal + addition) * fx);
    }
}
