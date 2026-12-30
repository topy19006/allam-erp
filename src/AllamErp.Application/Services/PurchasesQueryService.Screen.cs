using AllamErp.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>سطر أمر شراء في شاشة المشتريات: معاه المتبقي للتوريد وعلامة التأخير.</summary>
public sealed record PurchaseScreenRow(int Id, string Number, string Supplier, DateOnly OrderDate,
    DateOnly? ExpectedDate, decimal Total, string Status, int Lines, decimal RemainingQty, decimal RemainingValue,
    bool IsLate, bool IsOpen)
{
    public bool IsPartiallySupplied => RemainingValue > 0m && IsOpen;
}

/// <summary>فلاتر المشتريات: المورد والحالة والفترة والبحث.</summary>
public sealed record PurchaseScreenFilter(string? Search, string? Status, int? SupplierId, DateOnly? From,
    DateOnly? To, int Page, int PageSize);

/// <summary>ملخص شاشة المشتريات: الشهر والمستحق للموردين والأوامر المفتوحة.</summary>
public sealed record PurchaseScreenPage(IReadOnlyList<PurchaseScreenRow> Rows, int TotalCount,
    decimal MonthTotal, int MonthCount, decimal SupplierPayable, int OpenCount, decimal OpenValue,
    int LateCount, DateOnly? NextArrival);

/// <summary>
/// قراءة شاشة المشتريات بفلاتر المورد والفترة والحالة، ومعاها المتبقي لكل أمر
/// والمستحق للموردين والأوامر المفتوحة — كله من قاعدة البيانات مرة واحدة.
/// </summary>
public sealed partial class PurchasesQueryService
{
    public async Task<PurchaseScreenPage> ScreenAsync(PurchaseScreenFilter filter,
        CancellationToken cancellationToken = default)
    {
        var today = _clock.Today;

        var baseQuery =
            from po in _db.PurchaseOrders.AsNoTracking()
            join supplier in _db.Suppliers.AsNoTracking() on po.SupplierId equals supplier.Id
            where !po.IsDeleted
            select new
            {
                po.Id,
                po.PoNumber,
                Supplier = supplier.Name,
                po.SupplierId,
                po.OrderDate,
                po.ExpectedDate,
                po.Total,
                po.Status,
                Lines = po.Lines.Count,
                RemainingQty = po.Lines.Sum(l => l.Qty - l.ReceivedQty),
                RemainingValue = po.Lines.Sum(l => (l.Qty - l.ReceivedQty) * l.UnitPrice)
            };

        var query = baseQuery;

        if (!string.IsNullOrWhiteSpace(filter.Status) && filter.Status != "all")
        {
            query = query.Where(x => x.Status == filter.Status);
        }

        if (filter.SupplierId is > 0)
        {
            query = query.Where(x => x.SupplierId == filter.SupplierId);
        }

        if (filter.From is { } from) query = query.Where(x => x.OrderDate >= from);
        if (filter.To is { } to) query = query.Where(x => x.OrderDate <= to);

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim();
            query = query.Where(x => x.PoNumber.Contains(term) || x.Supplier.Contains(term));
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var pageSize = Math.Max(1, filter.PageSize);
        var page = Math.Max(1, filter.Page);
        var raw = await query.OrderByDescending(x => x.OrderDate).ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);

        var rows = raw.Select(x =>
        {
            var open = x.Status is "draft" or "issued" or "partially_received";
            var late = x.ExpectedDate is { } due && due < today && x.Status != "received" && x.Status != "cancelled";

            // المتبقي بيتحسب من السطور والقيمة من ترويسة الأمر. لو السطور اتعدلت بعد ما
            // الإجمالي اتحسب، مجموع السطور بيبقى أكبر من الترويسة و«المتبقي» كان بيطلع
            // أكبر من «القيمة» — رقم مستحيل في الشاشة. بنحده بالقيمة وبالصفر من تحت.
            var remaining = Math.Min(RoundingPolicy.Money(x.RemainingValue), x.Total);
            if (remaining < 0m) remaining = 0m;

            return new PurchaseScreenRow(x.Id, x.PoNumber, x.Supplier, x.OrderDate, x.ExpectedDate, x.Total,
                x.Status, x.Lines, RoundingPolicy.Quantity(x.RemainingQty), remaining,
                late, open);
        }).ToList();

        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var monthEnd = monthStart.AddMonths(1);

        var month = await baseQuery.Where(x => x.OrderDate >= monthStart && x.OrderDate < monthEnd)
            .Select(x => new { x.Total }).ToListAsync(cancellationToken);

        // المستحق للموردين: أرصدة الموردين الدائنة كلها (مش مرتبطة بفلتر الشاشة).
        var payable = await _db.Suppliers.AsNoTracking().Where(s => !s.IsDeleted)
            .Select(s => (decimal?)s.Balance).SumAsync(cancellationToken) ?? 0m;

        var openOrders = await baseQuery.Where(x => x.Status == "draft" || x.Status == "issued" || x.Status == "partially_received")
            .Select(x => new { x.Total, x.ExpectedDate }).ToListAsync(cancellationToken);

        var lateCount = rows.Count(r => r.IsLate);
        var nextArrival = openOrders.Where(x => x.ExpectedDate is not null)
            .Select(x => x.ExpectedDate).DefaultIfEmpty().Min();

        return new PurchaseScreenPage(rows, totalCount, RoundingPolicy.Money(month.Sum(x => x.Total)), month.Count,
            RoundingPolicy.Money(payable), openOrders.Count, RoundingPolicy.Money(openOrders.Sum(x => x.Total)),
            lateCount, nextArrival);
    }
}

/// <summary>سطر في أمر شراء للطباعة.</summary>
public sealed record PurchaseLineRow(string Sku, string Name, decimal Qty, decimal UnitPrice, decimal Total);

/// <summary>مورد في فلتر المشتريات.</summary>
public sealed record SupplierOption(int Id, string Name);

/// <summary>قراءات وإجراءات شاشة المشتريات اللي محتاجة قاعدة البيانات.</summary>
public sealed partial class PurchasesQueryService
{
    public async Task<IReadOnlyList<SupplierOption>> SupplierListAsync(CancellationToken cancellationToken = default) =>
        await _db.Suppliers.AsNoTracking().Where(s => !s.IsDeleted).OrderBy(s => s.Name)
            .Select(s => new SupplierOption(s.Id, s.Name)).ToListAsync(cancellationToken);

    /// <summary>سطور أمر شراء واحد — للطباعة والإرسال للمورد.</summary>
    public async Task<IReadOnlyList<PurchaseLineRow>> OrderLinesAsync(int poId,
        CancellationToken cancellationToken = default)
    {
        var rows = await (
            from line in _db.PurchaseOrderLines.AsNoTracking()
            join item in _db.Items.AsNoTracking() on line.ItemId equals item.Id
            where line.PoId == poId
            orderby item.Sku
            select new { item.Sku, item.Name, line.Qty, line.UnitPrice }).ToListAsync(cancellationToken);

        return rows.Select(r => new PurchaseLineRow(r.Sku, r.Name, RoundingPolicy.Quantity(r.Qty),
            RoundingPolicy.Money(r.UnitPrice), RoundingPolicy.Money(r.Qty * r.UnitPrice))).ToList();
    }

    /// <summary>إلغاء أوامر شراء مفتوحة — المستلم والملغي بيتسابوا زي ما هم، وبيرجع عدد اللي اتلغى فعلًا.</summary>
    public async Task<int> CancelOrdersAsync(IReadOnlyList<int> ids, CancellationToken cancellationToken = default)
    {
        if (ids.Count == 0) return 0;

        var orders = await _db.PurchaseOrders.Where(p => ids.Contains(p.Id) && !p.IsDeleted).ToListAsync(cancellationToken);
        var cancelled = 0;
        foreach (var order in orders)
        {
            if (order.Status is "received" or "cancelled") continue;
            order.Status = "cancelled";
            cancelled++;
        }

        if (cancelled > 0) await _db.SaveChangesAsync(cancellationToken);
        return cancelled;
    }
}
