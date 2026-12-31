using AllamErp.Shared;
using AllamErp.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>سطر حركة مخزون في شاشة الحركات: مين اتحرك، إمتى، داخل ولا خارج، وبكام.</summary>
public sealed record MovementRow(int Id, DateTime At, string Sku, string Name, string Warehouse, string TypeLabel,
    decimal InQty, decimal OutQty, decimal Value, string Reference, string? Reason)
{
    public bool IsIn => InQty > 0m;
}

/// <summary>إجماليات الفترة المختارة: الوارد والصادر وصافي الحركة.</summary>
public sealed record MovementTotals(decimal InQty, decimal OutQty, decimal InValue, decimal OutValue, int Count)
{
    public decimal NetQty => InQty - OutQty;
    public decimal NetValue => InValue - OutValue;
}

public sealed record MovementsPage(IReadOnlyList<MovementRow> Rows, MovementTotals Totals);

/// <summary>فلاتر شاشة حركات المخزون: المخزن والفترة والصنف.</summary>
public sealed record MovementFilter(int? WarehouseId, DateOnly From, DateOnly To, string? Search, int Take = 5000);

/// <summary>
/// حركات المخزون كقائمة بفترة: الشاشة بتعرض الحركة في الفترة المختارة،
/// والفوتر بيجمع الوارد والصادر والصافي لنفس الفترة (مش للصفوف المعروضة بس).
/// </summary>
public sealed partial class InventoryQueryService
{
    public async Task<MovementsPage> MovementsAsync(MovementFilter filter,
        CancellationToken cancellationToken = default)
    {
        var fromDate = LocalDayRange.StartUtc(filter.From);
        var toDate = LocalDayRange.StartUtc(filter.To.AddDays(1));

        var query =
            from movement in _db.StockMovements.AsNoTracking()
            join item in _db.Items.AsNoTracking() on movement.ItemId equals item.Id
            join warehouse in _db.Warehouses.AsNoTracking() on movement.WarehouseId equals warehouse.Id
            where movement.CreatedAt >= fromDate && movement.CreatedAt < toDate
                  && !item.IsDeleted && !warehouse.IsDeleted
            select new
            {
                movement.Id,
                movement.CreatedAt,
                item.Sku,
                item.Name,
                Warehouse = warehouse.NameAr,
                movement.MovementType,
                movement.Qty,
                movement.UnitCost,
                movement.ReferenceType,
                movement.ReferenceId,
                movement.Reason,
                movement.TotalCost,
                movement.WarehouseId
            };

        if (filter.WarehouseId is > 0)
        {
            query = query.Where(x => x.WarehouseId == filter.WarehouseId);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim();
            query = query.Where(x => x.Name.Contains(term) || x.Sku.Contains(term));
        }

        var raw = await query.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Take(Math.Max(1, filter.Take)).ToListAsync(cancellationToken);

        // استهلاك عهدة الورشة مش خارج تاني من المخزن: الخامة خرجت مرة واحدة وقت العهدة،
        // فالسطر بيتعرض بقيمته من غير كمية — قبل كده كان بيتخصم تاني فيظهر صادر أكبر من الحقيقي.
        static bool IsWorkshopConsumption(string? type) => type == "custody_consume";

        var rows = raw.Select(x => new MovementRow(x.Id, x.CreatedAt, x.Sku, x.Name, x.Warehouse,
            Label(x.MovementType),
            x.Qty > 0m ? RoundingPolicy.Quantity(x.Qty) : 0m,
            x.Qty < 0m && !IsWorkshopConsumption(x.MovementType) ? RoundingPolicy.Quantity(-x.Qty) : 0m,
            RoundingPolicy.Money(Math.Abs(x.TotalCost != 0m ? x.TotalCost : x.Qty * x.UnitCost)),
            Reference(x.ReferenceType, x.ReferenceId),
            x.Reason)).ToList();

        // الإجماليات من كل حركات الفترة، مش من الصفحة المعروضة بس.
        // معامل التخزين من الـprovider — لازم يتقرا برّه الاستعلام (شوف MoneySumScale).
        var moneyScale = MoneySumScale.For(_db);
        var totals = await query.GroupBy(_ => 1).Select(g => new
        {
            InQty = g.Sum(x => x.Qty > 0m ? x.Qty : 0m),
            OutQty = g.Sum(x => x.Qty < 0m && x.MovementType != "custody_consume" ? -x.Qty : 0m),
            // ضرب عمودين عشريين في SQL: كل عامل ÷معامل التخزين الأول (شوف MoneySumScale).
            InValue = g.Sum(x => x.Qty > 0m
                ? ((double)x.Qty / moneyScale) * ((double)x.UnitCost / moneyScale)
                : 0.0),
            OutValue = g.Sum(x => x.Qty < 0m && x.MovementType != "custody_consume"
                ? -((double)x.Qty / moneyScale) * ((double)x.UnitCost / moneyScale)
                : 0.0),
            Count = g.Count()
        }).FirstOrDefaultAsync(cancellationToken);

        var summary = totals is null
            ? new MovementTotals(0m, 0m, 0m, 0m, 0)
            : new MovementTotals(RoundingPolicy.Quantity(totals.InQty), RoundingPolicy.Quantity(totals.OutQty),
                RoundingPolicy.Money((decimal)totals.InValue), RoundingPolicy.Money((decimal)totals.OutValue), totals.Count);

        return new MovementsPage(rows, summary);
    }

    private static string Reference(string? type, int? id) =>
        string.IsNullOrWhiteSpace(type) ? "—" : id is { } number ? $"{type} #{number}" : type!;
}
