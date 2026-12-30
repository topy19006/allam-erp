using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record PartyRow(int Id, string Code, string Name, string Phone, string Address, string LastDocument,
    decimal Balance, bool IsActive);

public sealed record PartySummary(int Total, int WithBalance, decimal TotalBalance);

public sealed record PartiesPage(IReadOnlyList<PartyRow> Rows, PartySummary Summary, int TotalCount);

/// <summary>
/// فلتر شاشة الأطراف: البحث العادي + فلتر متقدم (مدى الرصيد، ومن غير تليفون).
/// القيم الاختيارية (null) معناها «مش مفلتر».
/// </summary>
public sealed record PartiesFilter(string Kind, string? Search, bool OnlyWithBalance, int Page, int PageSize,
    decimal? MinBalance = null, decimal? MaxBalance = null, bool WithoutPhone = false);

/// <summary>Customers and suppliers: their balances and the last document on each account.</summary>
public sealed partial class PartiesQueryService
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private readonly ICurrentUser _currentUser;
    private readonly IAuditWriter _audit;

    public PartiesQueryService(IAppDbContext db, IClock clock, ICurrentUser currentUser, IAuditWriter audit)
    {
        _db = db;
        _clock = clock;
        _currentUser = currentUser;
        _audit = audit;
    }

    public async Task<PartiesPage> LoadAsync(PartiesFilter filter, CancellationToken cancellationToken = default)
    {
        var pageSize = Math.Max(1, filter.PageSize);
        var page = Math.Max(1, filter.Page);

        if (filter.Kind == "supplier")
        {
            var suppliers = _db.Suppliers.Where(s => !s.IsDeleted);
            if (!string.IsNullOrWhiteSpace(filter.Search))
            {
                var term = filter.Search.Trim();
                suppliers = suppliers.Where(s => s.Name.Contains(term) || s.Code.Contains(term)
                                                 || (s.Phone != null && s.Phone.Contains(term)));
            }

            if (filter.OnlyWithBalance) suppliers = suppliers.Where(s => s.Balance != 0);
            if (filter.MinBalance is decimal minSupplierBalance)
                suppliers = suppliers.Where(s => s.Balance - minSupplierBalance >= 0m);
            if (filter.MaxBalance is decimal maxSupplierBalance)
                suppliers = suppliers.Where(s => s.Balance - maxSupplierBalance <= 0m);
            if (filter.WithoutPhone)
                suppliers = suppliers.Where(s => s.Phone == null || s.Phone == "");

            var total = await suppliers.CountAsync(cancellationToken);
            var rows = await suppliers.OrderBy(s => s.Code).Skip((page - 1) * pageSize).Take(pageSize)
                .Select(s => new PartyRow(s.Id, s.Code, s.Name, s.Phone ?? "—", s.Address ?? "—",
                    _db.PurchaseOrders.Where(p => p.SupplierId == s.Id && !p.IsDeleted)
                        .OrderByDescending(p => p.OrderDate).Select(p => p.PoNumber).FirstOrDefault() ?? "—",
                    s.Balance, true))
                .ToListAsync(cancellationToken);

            var all = await suppliers.Select(s => s.Balance).ToListAsync(cancellationToken);
            var summary = new PartySummary(total, all.Count(b => b != 0), all.Sum());
            return new PartiesPage(rows, summary, total);
        }

        var customers = _db.Customers.Where(c => !c.IsDeleted);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim();
            customers = customers.Where(c => c.Name.Contains(term) || c.Code.Contains(term)
                                             || (c.Phone != null && c.Phone.Contains(term)));
        }

        if (filter.OnlyWithBalance) customers = customers.Where(c => c.Balance != 0);
        if (filter.MinBalance is decimal minCustomerBalance)
            customers = customers.Where(c => c.Balance - minCustomerBalance >= 0m);
        if (filter.MaxBalance is decimal maxCustomerBalance)
            customers = customers.Where(c => c.Balance - maxCustomerBalance <= 0m);
        if (filter.WithoutPhone)
            customers = customers.Where(c => c.Phone == null || c.Phone == "");

        var customerTotal = await customers.CountAsync(cancellationToken);
        var customerRows = await customers.OrderBy(c => c.Code).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(c => new PartyRow(c.Id, c.Code, c.Name, c.Phone ?? "—", c.Address ?? "—",
                _db.Invoices.Where(i => i.CustomerId == c.Id && !i.IsDeleted)
                    .OrderByDescending(i => i.InvoiceDate).Select(i => i.InvoiceNumber).FirstOrDefault() ?? "—",
                c.Balance, true))
            .ToListAsync(cancellationToken);

        var balances = await customers.Select(c => c.Balance).ToListAsync(cancellationToken);
        var customerSummary = new PartySummary(customerTotal, balances.Count(b => b != 0), balances.Sum());
        return new PartiesPage(customerRows, customerSummary, customerTotal);
    }
}
