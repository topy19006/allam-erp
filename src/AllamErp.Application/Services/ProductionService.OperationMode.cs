using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// نوع التشغيل على أمر التشغيل: بيحدد إيه اللي بيدخل التكلفة وإيه اللي إيراد،
/// ومفتاح المكن (إهلاك ملك / تطبيع عند الغير)، ونسبة الهالك المدخلة.
/// </summary>
public sealed partial class ProductionService
{
    public async Task<Result> SetOperationModeAsync(int orderId, OperationMode mode, bool machineOwned, decimal wastePercent,
        decimal machineDepreciationPerUnit, decimal machineOutsourcePerUnit, decimal customerGoodsPerUnit,
        CancellationToken cancellationToken = default)
    {
        if (wastePercent < 0m || wastePercent > 100m)
            return Result.Failure(new Error("production.waste", "نسبة الهالك لازم تكون بين صفر و١٠٠"));

        var order = await _db.ProductionOrders.FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        if (order is null) return Result.Failure(new Error("production.order", "أمر التشغيل غير موجود"));
        if (order.Status is "cancelled")
            return Result.Failure(new Error("production.closed", "الأمر ملغي — مينفعش يتعدل"));

        var before = $"{order.Mode};owned={order.MachineOwned};waste={order.WastePercent}";

        order.Mode = mode;
        order.MachineOwned = machineOwned;
        order.WastePercent = RoundingPolicy.Percent(wastePercent);
        order.MachineDepreciationPerUnit = RoundingPolicy.Money(machineDepreciationPerUnit);
        order.MachineOutsourcePerUnit = RoundingPolicy.Money(machineOutsourcePerUnit);
        order.CustomerGoodsPerUnit = RoundingPolicy.Money(customerGoodsPerUnit);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("production.operationMode", nameof(ProductionOrder), orderId.ToString(),
            oldValueJson: before,
            newValueJson: $"{order.Mode};owned={order.MachineOwned};waste={order.WastePercent}",
            cancellationToken: cancellationToken);
        return Result.Success();
    }
}
