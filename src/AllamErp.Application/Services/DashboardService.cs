using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record DashboardKpis(decimal StockValue, decimal MonthSales, int LateOrders, int OpenOrders,
    int ItemsBelowMinimum);

public sealed record AttentionRow(string Document, string Party, string Issue, string? DueDate, string Status,
    string StatusTone);

public sealed record ProductionDay(string Day, int Qty);

public sealed record ShortageRow(string Item, string Detail, string Level);

public sealed record DashboardSnapshot(DashboardKpis Kpis, IReadOnlyList<AttentionRow> Attention,
    IReadOnlyList<ProductionDay> ProductionWeek, IReadOnlyList<ShortageRow> Shortages, int AttentionTotal);

/// <summary>Read model for the dashboard: indicators, what needs attention, last week production and shortages.</summary>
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

        var stockRows = await (
            from balance in _db.StockBalances
            join item in _db.Items on balance.ItemId equals item.Id
            select new { balance.Qty, item.AvgCost, item.MinQty, item.Name }).ToListAsync(cancellationToken);

        var stockValue = RoundingPolicy.Money(stockRows.Sum(r => r.Qty * r.AvgCost));

        var monthSales = await _db.Invoices
            .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.InvoiceDate >= monthStart && i.InvoiceDate <= today)
            .SumAsync(i => i.Total, cancellationToken);

        var openOrders = await _db.ProductionOrders
            .CountAsync(o => !o.IsDeleted && o.Status != "completed" && o.Status != "delivered" && o.Status != "cancelled",
                cancellationToken);

        var lateOrders = await _db.ProductionOrders
            .CountAsync(o => !o.IsDeleted && o.DueDate < today && o.Status != "completed" && o.Status != "delivered"
                             && o.Status != "cancelled", cancellationToken);

        var shortages = stockRows
            .Where(r => r.MinQty > 0 && r.Qty < r.MinQty)
            .OrderBy(r => r.Qty / r.MinQty)
            .Take(5)
            .Select(r => new ShortageRow(r.Name,
                $"متاح {r.Qty:0.##} — الحد الأدنى {r.MinQty:0.##}",
                r.Qty <= 0 ? "حد" : r.Qty < r.MinQty / 2 ? "منخفض" : "متوسط"))
            .ToList();

        var attention = new List<AttentionRow>();

        var late = await _db.ProductionOrders
            .Where(o => !o.IsDeleted && o.DueDate < today && o.Status != "completed" && o.Status != "delivered"
                        && o.Status != "cancelled")
            .OrderBy(o => o.DueDate)
            .Take(6)
            .ToListAsync(cancellationToken);

        foreach (var order in late)
        {
            var customer = await _db.Customers.Where(c => c.Id == order.CustomerId)
                .Select(c => c.Name).FirstOrDefaultAsync(cancellationToken);
            attention.Add(new AttentionRow(order.OrderNumber, customer ?? "-",
                "تأخر عن موعد التسليم", order.DueDate.ToString("yyyy/MM/dd"), "متأخر", "danger"));
        }

        var overdueInvoices = await _db.Invoices
            .Where(i => !i.IsDeleted && i.DueDate != null && i.DueDate < today && i.PaidAmount < i.Total
                        && i.Status != "cancelled")
            .OrderBy(i => i.DueDate)
            .Take(4)
            .ToListAsync(cancellationToken);

        foreach (var invoice in overdueInvoices)
        {
            var customer = await _db.Customers.Where(c => c.Id == invoice.CustomerId)
                .Select(c => c.Name).FirstOrDefaultAsync(cancellationToken);
            attention.Add(new AttentionRow(invoice.InvoiceNumber, customer ?? "-",
                $"متبقي {RoundingPolicy.Money(invoice.Total - invoice.PaidAmount):0.##} ج.م",
                invoice.DueDate?.ToString("yyyy/MM/dd"), "مالي", "info"));
        }

        foreach (var shortage in shortages.Take(3))
        {
            attention.Add(new AttentionRow(shortage.Item, "المخزون", "الرصيد أقل من الحد الأدنى", null, "نقص مخزون", "warning"));
        }

        var weekStart = today.AddDays(-6);
        var logs = await _db.ProductionLogs
            .Where(l => l.WorkDate >= weekStart && l.WorkDate <= today)
            .GroupBy(l => l.WorkDate)
            .Select(g => new { Day = g.Key, Qty = g.Sum(x => x.QtyGood) })
            .ToListAsync(cancellationToken);

        var productionWeek = new List<ProductionDay>();
        var culture = new System.Globalization.CultureInfo("ar-EG");
        for (var i = 6; i >= 0; i--)
        {
            var day = today.AddDays(-i);
            var qty = logs.FirstOrDefault(l => l.Day == day)?.Qty ?? 0;
            productionWeek.Add(new ProductionDay(day.ToString("dddd", culture), qty));
        }

        var kpis = new DashboardKpis(stockValue, RoundingPolicy.Money(monthSales), lateOrders, openOrders,
            stockRows.Count(r => r.MinQty > 0 && r.Qty < r.MinQty));

        return new DashboardSnapshot(kpis, attention.Take(10).ToList(), productionWeek, shortages, attention.Count);
    }
}
