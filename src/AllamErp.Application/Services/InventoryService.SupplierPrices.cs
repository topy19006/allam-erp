using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>سعر مورد لصنف مع مقارنة بأرخص سعر مسجّل.</summary>
public sealed record ItemSupplierPriceRow(int SupplierId, string SupplierName, decimal UnitPrice, decimal MinQty,
    int? LeadTimeDays, DateTime PriceDate, bool IsLowest);

/// <summary>أفضل مورد لكل صنف: أرخص سعر وآخر سعر مدفوع ومتوسط السوق.</summary>
public sealed record BestSupplierRow(int ItemId, string ItemName, int? SupplierId, string? SupplierName,
    decimal? BestPrice, decimal? LastPrice, decimal? AveragePrice, int SupplierCount)
{
    public decimal? SavingVsAverage => BestPrice is null || AveragePrice is null
        ? null
        : RoundingPolicy.Money(AveragePrice.Value - BestPrice.Value);
}

/// <summary>
/// تسعير الموردين ومقارنة الأسعار (بند ٩٩): سعر كل مورد لكل صنف بتاريخه،
/// وأفضل مورد، ومقارنة آخر ٣ أسعار.
/// </summary>
public sealed partial class InventoryService
{
    public async Task<Result<SupplierItemPrice>> SaveSupplierPriceAsync(int supplierId, int itemId, decimal unitPrice,
        decimal minQty = 0m, int? leadTimeDays = null, string? notes = null,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Purchases, PermissionAction.Edit))
            return Result.Failure<SupplierItemPrice>(new Error("price.permission", "لا تملك صلاحية تعديل أسعار الموردين"));
        if (unitPrice <= 0m)
            return Result.Failure<SupplierItemPrice>(new Error("price.value", "السعر لازم يكون أكبر من صفر"));

        var supplier = await _db.Suppliers.FirstOrDefaultAsync(s => s.Id == supplierId && !s.IsDeleted, cancellationToken);
        if (supplier is null)
            return Result.Failure<SupplierItemPrice>(new Error("price.supplier", "المورد غير موجود"));
        var item = await _db.Items.FirstOrDefaultAsync(i => i.Id == itemId && !i.IsDeleted, cancellationToken);
        if (item is null) return Result.Failure<SupplierItemPrice>(new Error("price.item", "الصنف غير موجود"));

        var price = await _db.SupplierItemPrices
            .FirstOrDefaultAsync(p => p.SupplierId == supplierId && p.ItemId == itemId, cancellationToken);
        if (price is null)
        {
            price = new SupplierItemPrice { SupplierId = supplierId, ItemId = itemId };
            _db.SupplierItemPrices.Add(price);
        }

        price.UnitPrice = RoundingPolicy.Money(unitPrice);
        price.MinQty = RoundingPolicy.Quantity(minQty);
        price.LeadTimeDays = leadTimeDays;
        price.Notes = notes;
        price.PriceDate = _clock.UtcNow;
        price.UpdatedAt = _clock.UtcNow;
        price.UpdatedByUserId = _currentUser.UserId;

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("purchase.supplierPrice.save", nameof(SupplierItemPrice), price.Id.ToString(),
            newValueJson: $"supplier={supplierId};item={itemId};price={price.UnitPrice}",
            cancellationToken: cancellationToken);

        return Result.Success(price);
    }

    /// <summary>أسعار كل الموردين لصنف واحد مرتبة من الأرخص، مع تعليم الأرخص.</summary>
    public async Task<IReadOnlyList<ItemSupplierPriceRow>> SupplierPricesAsync(int itemId,
        CancellationToken cancellationToken = default)
    {
        var rows = await (from price in _db.SupplierItemPrices.AsNoTracking()
                          join supplier in _db.Suppliers.AsNoTracking() on price.SupplierId equals supplier.Id
                          where price.ItemId == itemId && !supplier.IsDeleted
                          orderby price.UnitPrice
                          select new { price.SupplierId, supplier.Name, price.UnitPrice, price.MinQty,
                              price.LeadTimeDays, price.PriceDate }).ToListAsync(cancellationToken);

        if (rows.Count == 0) return Array.Empty<ItemSupplierPriceRow>();
        var lowest = rows.Min(r => r.UnitPrice);
        return rows.Select(row => new ItemSupplierPriceRow(row.SupplierId, row.Name, row.UnitPrice, row.MinQty,
            row.LeadTimeDays, row.PriceDate, row.UnitPrice == lowest)).ToList();
    }

    /// <summary>أفضل مورد لكل صنف: أرخص سعر مسجّل، وآخر سعر مدفوع فعلاً من أوامر الشراء.</summary>
    public async Task<IReadOnlyList<BestSupplierRow>> BestSupplierPerItemAsync(int? take = null,
        CancellationToken cancellationToken = default)
    {
        var prices = await (from price in _db.SupplierItemPrices.AsNoTracking()
                            join supplier in _db.Suppliers.AsNoTracking() on price.SupplierId equals supplier.Id
                            where !supplier.IsDeleted
                            select new { price.ItemId, price.SupplierId, supplier.Name, price.UnitPrice, price.PriceDate })
            .ToListAsync(cancellationToken);

        var items = await _db.Items.AsNoTracking().Where(i => !i.IsDeleted && i.IsActive)
            .Select(i => new { i.Id, i.Name }).ToListAsync(cancellationToken);

        var lastPaid = await (
            from line in _db.PurchaseOrderLines.AsNoTracking()
            join po in _db.PurchaseOrders.AsNoTracking() on line.PoId equals po.Id
            where !po.IsDeleted && po.Status != "cancelled"
            orderby po.OrderDate descending, po.Id descending
            select new { line.ItemId, line.UnitPrice }).ToListAsync(cancellationToken);

        var rows = new List<BestSupplierRow>();
        foreach (var item in items)
        {
            var itemPrices = prices.Where(p => p.ItemId == item.Id).OrderBy(p => p.UnitPrice).ToList();
            if (itemPrices.Count == 0) continue;

            var best = itemPrices[0];
            var average = RoundingPolicy.Money(itemPrices.Average(p => p.UnitPrice));
            var last = lastPaid.FirstOrDefault(p => p.ItemId == item.Id)?.UnitPrice;

            rows.Add(new BestSupplierRow(item.Id, item.Name, best.SupplierId, best.Name, best.UnitPrice, last,
                average, itemPrices.Count));
        }

        var ordered = rows.OrderByDescending(r => r.SavingVsAverage ?? 0m).ToList();
        return take is null ? ordered : ordered.Take(take.Value).ToList();
    }

    /// <summary>مقارنة آخر ٣ أسعار مدفوعة للصنف من أوامر الشراء (الأحدث الأول).</summary>
    public async Task<IReadOnlyList<(DateOnly OrderDate, string PoNumber, string SupplierName, decimal UnitPrice)>>
        LastPurchasePricesAsync(int itemId, int take = 3, CancellationToken cancellationToken = default)
    {
        var rows = await (
            from line in _db.PurchaseOrderLines.AsNoTracking()
            join po in _db.PurchaseOrders.AsNoTracking() on line.PoId equals po.Id
            join supplier in _db.Suppliers.AsNoTracking() on po.SupplierId equals supplier.Id
            where line.ItemId == itemId && !po.IsDeleted && po.Status != "cancelled"
            orderby po.OrderDate descending, po.Id descending
            select new { po.OrderDate, po.PoNumber, supplier.Name, line.UnitPrice })
            .Take(take).ToListAsync(cancellationToken);

        return rows.Select(r => (r.OrderDate, r.PoNumber, r.Name, r.UnitPrice)).ToList();
    }
}
