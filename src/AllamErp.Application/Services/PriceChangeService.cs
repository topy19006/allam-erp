using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record PriceChangeRow(int ItemId, string Sku, string Name, string Kind, decimal OldValue,
    decimal NewValue, string? ChangedByName, DateTime ChangedAt, string? Reason)
{
    public string KindLabel => Kind == "cost" ? "تكلفة" : "سعر بيع";
    /// <summary>فيه سعر قديم نقيس عليه؟ لو صفر، النسبة مش ٠٪ — مفيش أساس.</summary>
    public bool HasBaseline => OldValue != 0m;
    public decimal ChangePct => HasBaseline ? RoundingPolicy.Percent((NewValue - OldValue) / OldValue * 100m) : 0m;
}

/// <summary>
/// سجل تغيير الأسعار: أي تغيير في سعر البيع أو التكلفة بيتسجل بالقيمة القديمة والجديدة
/// ومين غيّرها وإمتى، وبيظهر في تقرير «أسعار اتغيرت الشهر ده».
/// </summary>
public sealed class PriceChangeService
{
    private readonly IAppDbContext _db;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public PriceChangeService(IAppDbContext db, IAuditWriter audit, ICurrentUser currentUser, IClock clock)
    {
        _db = db;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task RecordAsync(int itemId, string kind, decimal oldValue, decimal newValue, string? reason,
        CancellationToken cancellationToken = default)
    {
        if (RoundingPolicy.Money(oldValue) == RoundingPolicy.Money(newValue)) return;

        _db.PriceChangeLogs.Add(new PriceChangeLog
        {
            ItemId = itemId,
            Kind = kind,
            OldValue = RoundingPolicy.Money(oldValue),
            NewValue = RoundingPolicy.Money(newValue),
            Reason = reason,
            ChangedByUserId = _currentUser.UserId,
            ChangedByName = _currentUser.FullName ?? _currentUser.UserName,
            ChangedAt = _clock.UtcNow
        });
        await _db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>تعديل سعر بيع/تكلفة صنف مع تسجيل التغيير. أي تغيير من شاشة الأصناف لازم يعدي من هنا.</summary>
    /// <param name="allowBelowCost">
    /// تجاوز صريح لسعر بيع تحت التكلفة. الافتراضي رفض. المسار الجماعي (نسبة على أصناف كتير)
    /// بيفضل رافض دايمًا؛ التجاوز للصنف الواحد بعد ما المستخدم يشوف الفرق ويأكد.
    /// </param>
    public async Task<Result<Item>> UpdatePricesAsync(int itemId, decimal? salePrice, decimal? avgCost,
        string? reason, bool allowBelowCost = false, CancellationToken cancellationToken = default)
    {
        var item = await _db.Items.FirstOrDefaultAsync(i => i.Id == itemId && !i.IsDeleted, cancellationToken);
        if (item is null) return Result.Failure<Item>(new Error("price.item", "الصنف غير موجود"));

        if (salePrice is { } newSale && newSale < 0m)
            return Result.Failure<Item>(new Error("price.sale", "سعر البيع لا يكون سالبًا"));
        if (avgCost is { } newCost && newCost < 0m)
            return Result.Failure<Item>(new Error("price.cost", "التكلفة لا تكون سالبة"));

        var oldSale = item.SalePrice;
        var oldCost = item.AvgCost;

        // سعر بيع تحت التكلفة بيتمنع على شاشة التسعير: السعر بيمشي في فاتورة لعميل من غير
        // ما حد ياخد باله (FG-125: ٢٣١ مقابل تكلفة ٤١٠). المنع على مسار **سعر البيع** بس —
        // تصحيح التكلفة لازم يفضل ممكن حتى لو السعر الحالي أقل منها.
        if (!allowBelowCost && salePrice is { } requestedSale &&
            AllamErp.Domain.Calculators.PriceFloor.BelowCostMessage(
                RoundingPolicy.Money(requestedSale),
                avgCost is { } costWithSale ? RoundingPolicy.Money(costWithSale) : item.AvgCost) is { } belowCost)
            return Result.Failure<Item>(new Error("price.belowCost", belowCost));

        if (salePrice is { } sale) item.SalePrice = RoundingPolicy.Money(sale);
        if (avgCost is { } cost) item.AvgCost = RoundingPolicy.Money(cost);
        await _db.SaveChangesAsync(cancellationToken);

        if (salePrice is not null)
            await RecordAsync(item.Id, "sale", oldSale, item.SalePrice, reason, cancellationToken);
        if (avgCost is not null)
            await RecordAsync(item.Id, "cost", oldCost, item.AvgCost, reason, cancellationToken);

        await _audit.WriteAsync("price.update", nameof(Item), item.Id.ToString(),
            oldValueJson: $"sale={oldSale};cost={oldCost}", newValueJson: $"sale={item.SalePrice};cost={item.AvgCost}",
            reason: reason, cancellationToken: cancellationToken);
        return Result.Success(item);
    }

    public async Task<List<PriceChangeRow>> ChangedAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        // ChangedAt بيتسجل بـUTC، فلازم حدود الفترة تتحول لUTC كمان —
        // وإلا أي تغيير بعد نص الليل بالتوقيت المحلي (UTC+2) بيفوت من التقرير.
        var rangeStart = fromDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime();
        var rangeEnd = toDate.ToDateTime(TimeOnly.MaxValue, DateTimeKind.Local).ToUniversalTime();

        var rows = await (
            from change in _db.PriceChangeLogs.AsNoTracking()
            join item in _db.Items.AsNoTracking() on change.ItemId equals item.Id
            where change.ChangedAt >= rangeStart && change.ChangedAt <= rangeEnd
            orderby change.ChangedAt descending
            select new
            {
                change.ItemId, item.Sku, item.Name, change.Kind, change.OldValue, change.NewValue,
                change.ChangedByName, change.ChangedAt, change.Reason
            }).Take(500).ToListAsync(cancellationToken);

        return rows.Select(r => new PriceChangeRow(r.ItemId, r.Sku, r.Name, r.Kind, r.OldValue, r.NewValue,
            r.ChangedByName, r.ChangedAt, r.Reason)).ToList();
    }

    public async Task<List<PriceChangeRow>> ItemHistoryAsync(int itemId,
        CancellationToken cancellationToken = default)
    {
        var rows = await (
            from change in _db.PriceChangeLogs.AsNoTracking()
            join item in _db.Items.AsNoTracking() on change.ItemId equals item.Id
            where change.ItemId == itemId
            orderby change.ChangedAt descending
            select new
            {
                change.ItemId, item.Sku, item.Name, change.Kind, change.OldValue, change.NewValue,
                change.ChangedByName, change.ChangedAt, change.Reason
            }).Take(200).ToListAsync(cancellationToken);

        return rows.Select(r => new PriceChangeRow(r.ItemId, r.Sku, r.Name, r.Kind, r.OldValue, r.NewValue,
            r.ChangedByName, r.ChangedAt, r.Reason)).ToList();
    }
}
