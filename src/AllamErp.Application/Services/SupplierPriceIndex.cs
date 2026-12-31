using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// ملخص «آخر سعر» لكل (مورد، صنف). بيتحدّث مع كل أمر شراء جديد، وبيتبني من الأول
/// لما أمر يتلغى أو يتشال — عشان شاشة مقارنة الأسعار تقرا من جدول صغير بدل ما تجمّع
/// كل سطور أوامر الشراء في كل مرة.
/// </summary>
public sealed class SupplierPriceIndex
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    public SupplierPriceIndex(IAppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    /// <summary>
    /// بيسجّل سطور أمر شراء جديد في الملخص: الأحدث (تاريخ الأمر، وبعدين رقم السطر) هو اللي بيغلب.
    /// </summary>
    public async Task ApplyAsync(int supplierId, DateOnly orderDate,
        IEnumerable<(int ItemId, decimal UnitPrice, int LineId)> lines, CancellationToken cancellationToken = default)
    {
        var list = lines.ToList();
        if (list.Count == 0) return;

        var itemIds = list.Select(l => l.ItemId).Distinct().ToList();
        var existing = await _db.SupplierItemLastPrices
            .Where(p => p.SupplierId == supplierId && itemIds.Contains(p.ItemId))
            .ToListAsync(cancellationToken);

        foreach (var group in list.GroupBy(l => l.ItemId))
        {
            var newest = group.OrderByDescending(l => l.LineId).First();
            var row = existing.FirstOrDefault(p => p.ItemId == group.Key);

            if (row is null)
            {
                _db.SupplierItemLastPrices.Add(new SupplierItemLastPrice
                {
                    SupplierId = supplierId,
                    ItemId = group.Key,
                    LastPrice = newest.UnitPrice,
                    LastDate = orderDate,
                    LastPoLineId = newest.LineId,
                    UpdatedAt = _clock.UtcNow
                });
                continue;
            }

            if (orderDate < row.LastDate) continue;
            if (orderDate == row.LastDate && newest.LineId <= row.LastPoLineId) continue;

            row.LastPrice = newest.UnitPrice;
            row.LastDate = orderDate;
            row.LastPoLineId = newest.LineId;
            row.UpdatedAt = _clock.UtcNow;
        }
    }

    /// <summary>
    /// بيعيد بناء ملخص مورد واحد من سطور أوامره الحالية — بعد إلغاء أو حذف أمر،
    /// عشان «آخر سعر» يرجع لآخر أمر ساري بدل أمر ملغي.
    /// </summary>
    public async Task RebuildForSupplierAsync(int supplierId, CancellationToken cancellationToken = default)
    {
        var stale = await _db.SupplierItemLastPrices
            .Where(p => p.SupplierId == supplierId)
            .ToListAsync(cancellationToken);
        if (stale.Count > 0) _db.SupplierItemLastPrices.RemoveRange(stale);

        var latest =
            from line in _db.PurchaseOrderLines.AsNoTracking()
            join po in _db.PurchaseOrders.AsNoTracking() on line.PoId equals po.Id
            where !po.IsDeleted && po.Status != "cancelled" && po.SupplierId == supplierId
            group new { line, po } by line.ItemId into g
            select new
            {
                ItemId = g.Key,
                LineId = g.Max(x => x.line.Id)
            };

        var rows = await latest.ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            if (stale.Count > 0) await _db.SaveChangesAsync(cancellationToken);
            return;
        }

        var lineIds = rows.Select(r => r.LineId).ToList();
        var lines = await (
            from line in _db.PurchaseOrderLines.AsNoTracking()
            join po in _db.PurchaseOrders.AsNoTracking() on line.PoId equals po.Id
            where lineIds.Contains(line.Id)
            select new { line.Id, line.ItemId, line.UnitPrice, po.OrderDate }).ToListAsync(cancellationToken);

        foreach (var line in lines)
        {
            _db.SupplierItemLastPrices.Add(new SupplierItemLastPrice
            {
                SupplierId = supplierId,
                ItemId = line.ItemId,
                LastPrice = line.UnitPrice,
                LastDate = line.OrderDate,
                LastPoLineId = line.Id,
                UpdatedAt = _clock.UtcNow
            });
        }

        await _db.SaveChangesAsync(cancellationToken);
    }
}
