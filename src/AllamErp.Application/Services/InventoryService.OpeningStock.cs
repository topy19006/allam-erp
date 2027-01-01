using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AllamErp.Application.Services;

/// <summary>سطر رصيد افتتاحي لصنف في مخزن: الكمية وتكلفة الوحدة.</summary>
public sealed record OpeningStockLine(int ItemId, int WarehouseId, decimal Qty, decimal UnitCost);

/// <summary>
/// الأرصدة الافتتاحية للمخزون: الكمية بتتسجل كرصيد صنف في مخزنه + حركة «opening» + متوسط التكلفة،
/// عشان قيمة المخزون في الشاشات تساوي حساب المخزون في القيد — مش قيد محاسبي بس من غير كمية.
/// </summary>
public sealed partial class InventoryService
{
    /// <summary>
    /// بيرحّل أرصدة افتتاحية للمخزون. <paramref name="insideExistingTransaction"/> = true لما يكون
    /// المستدعي فاتح ترانزاكشن (ترحيل الأرصدة الافتتاحية بالقيد) — بنستخدمها ونسيب الكوميت له.
    /// <para>
    /// الدفعة ذرّية بالقصد: أي سطر مرفوض (كمية ≤ ٠، تكلفة سالبة، صنف أو مخزن مش موجود) بيرجّع فشل
    /// للدفعة كلها ومفيش سطر بيترحّل — الترحيل المحاسبي لازم يبقى كلّه أو ولا حاجة.
    /// لكن لما السطور جاية من بيانات مستخدم (استيراد ملف، زرع بيانات عرض) القاعدة مختلفة:
    /// المستدعي لازم يتحقق **صف بصف** الأول، يبعت هنا السطور السليمة بس، ويرجّع للمستخدم تقرير
    /// بالصفوف المرفوضة وأسبابها. سطر غلط في ملف ٥٠٠ صنف ميرفضش الـ٤٩٩ — وده اللي بيحصل لو
    /// اتبعتت الدفعة كلها على طول. راجع SeedSnapshotOpeningStock في أداة اللقطات كمثال.
    /// </para>
    /// </summary>
    public async Task<Result<decimal>> PostOpeningStockAsync(DateOnly date, IReadOnlyList<OpeningStockLine> lines,
        CancellationToken cancellationToken = default, bool insideExistingTransaction = false)
    {
        if (!_currentUser.HasPermission(Modules.Stock, PermissionAction.Create))
            return Result.Failure<decimal>(new Error("openingStock.permission",
                "لا تملك صلاحية ترحيل أرصدة مخزون افتتاحية"));
        if (lines.Count == 0)
            return Result.Failure<decimal>(new Error("openingStock.empty", "مفيش سطور مخزون"));

        // اللي عنده ترانزاكشن شغالة (ترحيل الأرصدة الافتتاحية بالقيد) بيقول لنا، وإحنا بنستخدمها من غير ما نفتح واحدة تانية.
        var ownsTransaction = !insideExistingTransaction;
        IDbContextTransaction? transaction = null;
        if (ownsTransaction) transaction = await _db.BeginTransactionAsync(cancellationToken);

        try
        {
            // الأصناف والمخازن والأرصدة باستعلام لكل نوع بدل ٣ لكل سطر.
            var lineItemIds = lines.Select(l => l.ItemId).Distinct().ToList();
            var lineWarehouseIds = lines.Select(l => l.WarehouseId).Distinct().ToList();
            var itemsById = lineItemIds.Count == 0
                ? new Dictionary<int, Item>()
                : (await _db.Items.Where(i => lineItemIds.Contains(i.Id) && !i.IsDeleted).ToListAsync(cancellationToken))
                    .ToDictionary(i => i.Id);
            var warehousesById = lineWarehouseIds.Count == 0
                ? new Dictionary<int, Warehouse>()
                : (await _db.Warehouses.Where(w => lineWarehouseIds.Contains(w.Id) && !w.IsDeleted)
                        .ToListAsync(cancellationToken))
                    .ToDictionary(w => w.Id);
            var balancesByItemWarehouse = lineItemIds.Count == 0
                ? new Dictionary<(int ItemId, int WarehouseId), StockBalance>()
                : (await _db.StockBalances
                        .Where(b => lineItemIds.Contains(b.ItemId) && lineWarehouseIds.Contains(b.WarehouseId))
                        .ToListAsync(cancellationToken))
                    .ToDictionary(b => (b.ItemId, b.WarehouseId));

            var total = 0m;
            foreach (var line in lines)
            {
                if (line.Qty <= 0m)
                    return await FailAsync(transaction, new Error("openingStock.qty", "الكمية لازم تكون أكبر من صفر"));
                if (line.UnitCost < 0m)
                    return await FailAsync(transaction, new Error("openingStock.cost", "التكلفة لا تكون سالبة"));

                if (!itemsById.TryGetValue(line.ItemId, out var item))
                    return await FailAsync(transaction, new Error("openingStock.item", "الصنف غير موجود"));

                if (!warehousesById.TryGetValue(line.WarehouseId, out var warehouse))
                    return await FailAsync(transaction, new Error("openingStock.warehouse", "المخزن غير موجود"));

                balancesByItemWarehouse.TryGetValue((line.ItemId, line.WarehouseId), out var balance);

                // الرصيد الافتتاحي بيتسجل على مخزن فاضي — لو فيه رصيد، التصحيح بتسوية مخزون مش برصيد افتتاحي.
                if (balance is not null && balance.Qty != 0m)
                {
                    return await FailAsync(transaction, new Error("openingStock.notEmpty",
                        $"«{item.Name}» في «{warehouse.NameAr}» فيه رصيد {balance.Qty} — " +
                        "الأرصدة الافتتاحية بتتسجل على مخزن فاضي، والتصحيح بتسوية مخزون"));
                }

                var qty = RoundingPolicy.Quantity(line.Qty);
                var cost = RoundingPolicy.Money(line.UnitCost);
                var value = RoundingPolicy.Money(qty * cost);
                var oldQty = balance?.Qty ?? 0m;

                if (balance is null)
                {
                    _db.StockBalances.Add(new StockBalance
                    {
                        ItemId = line.ItemId, WarehouseId = line.WarehouseId, Qty = qty, AvgCost = cost,
                        UpdatedAt = _clock.UtcNow
                    });
                }
                else
                {
                    balance.Qty = qty;
                    // الرصيد الافتتاحي على مخزن فاضي = تكلفة المخزن هي تكلفة السطر.
                    balance.AvgCost = cost;
                    balance.UpdatedAt = _clock.UtcNow;
                }

                // المتوسط بيتحسب بالكمية القديمة قبل الإضافة — الرصيد الافتتاحي بيبدأ من صفر فالمتوسط = التكلفة.
                item.AvgCost = WacCalculator.NewAverage(oldQty, item.AvgCost, qty, cost);

                _db.StockMovements.Add(new StockMovement
                {
                    ItemId = line.ItemId,
                    WarehouseId = line.WarehouseId,
                    MovementType = "opening",
                    Qty = qty,
                    UnitCost = cost,
                    TotalCost = value,
                    ReferenceType = "OpeningBalance",
                    Reason = "رصيد افتتاحي",
                    CreatedAt = _clock.UtcNow,
                    CreatedByUserId = _currentUser.UserId
                });

                total += value;
            }

            await _db.SaveChangesAsync(cancellationToken);
            if (ownsTransaction && transaction is not null) await transaction.CommitAsync(cancellationToken);

            await _audit.WriteAsync("stock.openingStock.post", nameof(StockMovement), null,
                newValueJson: $"lines={lines.Count};value={RoundingPolicy.Money(total)};date={date:yyyy-MM-dd}",
                cancellationToken: cancellationToken);

            return Result.Success(RoundingPolicy.Money(total));
        }
        finally
        {
            if (ownsTransaction && transaction is not null) await transaction.DisposeAsync();
        }
    }

    private static async Task<Result<decimal>> FailAsync(IDbContextTransaction? transaction, Error error)
    {
        if (transaction is not null) await transaction.RollbackAsync();
        return Result.Failure<decimal>(error);
    }
}
