using AllamErp.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record PurchaseRow(int Id, string Number, string Supplier, DateOnly OrderDate, DateOnly? ExpectedDate,
    decimal Total, string Status, int Lines, bool IsLate, bool AwaitingReceipt);

public sealed record PurchaseSummary(decimal MonthTotal, int MonthCount, int PendingCount, decimal PendingValue,
    decimal ReceivedValue, DateOnly? NextArrival);

public sealed record PurchasesPage(IReadOnlyList<PurchaseRow> Rows, IReadOnlyList<PurchaseRow> Pending,
    PurchaseSummary Summary, int TotalCount);

public sealed record PurchasesFilter(string? Search, string? Status, int Page, int PageSize);

/// <summary>Read model for the purchases screen: orders, the awaiting-receipt list and month figures.</summary>
public sealed partial class PurchasesQueryService
{
    private readonly IAppDbContext _db;
    private readonly AllamErp.Shared.IClock _clock;

    public PurchasesQueryService(IAppDbContext db, AllamErp.Shared.IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task<PurchasesPage> LoadAsync(PurchasesFilter filter, CancellationToken cancellationToken = default)
    {
        var today = _clock.Today;
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var monthEnd = monthStart.AddMonths(1);

        var query =
            from po in _db.PurchaseOrders
            join supplier in _db.Suppliers on po.SupplierId equals supplier.Id
            where !po.IsDeleted
            select new
            {
                po.Id,
                po.PoNumber,
                SupplierName = supplier.Name,
                po.OrderDate,
                po.ExpectedDate,
                po.Total,
                po.Status,
                Lines = po.Lines.Count
            };

        if (!string.IsNullOrWhiteSpace(filter.Status) && filter.Status != "all")
        {
            query = query.Where(x => x.Status == filter.Status);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim();
            query = query.Where(x => x.PoNumber.Contains(term) || x.SupplierName.Contains(term));
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var pageSize = Math.Max(1, filter.PageSize);
        var page = Math.Max(1, filter.Page);
        var raw = await query.OrderByDescending(x => x.OrderDate).ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);

        var rows = raw.Select(x => new PurchaseRow(x.Id, x.PoNumber, x.SupplierName, x.OrderDate, x.ExpectedDate,
            x.Total, x.Status, x.Lines,
            x.ExpectedDate is { } due && due < today && x.Status != "received" && x.Status != "cancelled",
            x.Status is "draft" or "issued" or "partially_received")).ToList();

        var monthOrders = await (
            from po in _db.PurchaseOrders
            join supplier in _db.Suppliers on po.SupplierId equals supplier.Id
            where !po.IsDeleted && po.OrderDate >= monthStart && po.OrderDate < monthEnd
            select new { po.Id, po.PoNumber, SupplierName = supplier.Name, po.OrderDate, po.ExpectedDate, po.Total, po.Status })
            .ToListAsync(cancellationToken);

        var monthTotal = monthOrders.Sum(x => x.Total);
        var receivedValue = monthOrders.Where(x => x.Status == "received").Sum(x => x.Total);
        var pending = monthOrders
            .Where(x => x.Status is "draft" or "issued" or "partially_received")
            .OrderBy(x => x.ExpectedDate ?? DateOnly.MaxValue)
            .Select(x => new PurchaseRow(x.Id, x.PoNumber, x.SupplierName, x.OrderDate, x.ExpectedDate, x.Total,
                x.Status, 0, x.ExpectedDate is { } due && due < today, true))
            .ToList();

        var nextArrival = pending.Where(x => x.ExpectedDate is not null).Select(x => x.ExpectedDate).Min();

        var summary = new PurchaseSummary(monthTotal, monthOrders.Count, pending.Count, pending.Sum(x => x.Total),
            receivedValue, nextArrival);

        return new PurchasesPage(rows, pending, summary, totalCount);
    }
}
