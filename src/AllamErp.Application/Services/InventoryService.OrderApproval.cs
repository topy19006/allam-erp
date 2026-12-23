using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// اعتماد أمر التشغيل مع حجز خاماته (بند ١١٠): الخامات المطلوبة بتتخصم من «المتاح» كحجز
/// قبل الصرف الفعلي، عشان مايتصرفوش في أمر تاني.
/// </summary>
public sealed partial class InventoryService
{
    public async Task<Result<IReadOnlyList<StockReservation>>> ApproveProductionOrderAsync(int orderId,
        int warehouseId, IReadOnlyList<(int ItemId, decimal Qty)>? lines = null,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Production, PermissionAction.Edit))
            return Result.Failure<IReadOnlyList<StockReservation>>(
                new Error("order.permission", "لا تملك صلاحية اعتماد أمر تشغيل"));

        var order = await _db.ProductionOrders.Include(o => o.CostLines)
            .FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted, cancellationToken);
        if (order is null)
            return Result.Failure<IReadOnlyList<StockReservation>>(new Error("order.missing", "أمر التشغيل غير موجود"));
        if (order.Status is "delivered" or "cancelled")
            return Result.Failure<IReadOnlyList<StockReservation>>(new Error("order.closed", "الأمر مُسلَّم أو ملغي"));

        var components = await _db.OrderComponents.AsNoTracking()
            .Where(c => c.ProductionOrderId == orderId && c.Kind == "fabric").ToListAsync(cancellationToken);

        var requirement = lines ?? Array.Empty<(int, decimal)>();
        if (requirement.Count == 0)
        {
            var componentItems = components.Where(c => c.SourceId is not null)
                .Select(c => (ItemId: c.SourceId!.Value, Qty: c.Qty)).ToList();
            requirement = componentItems;
        }

        if (order.Status == "new") order.Status = "approved";

        if (requirement.Count == 0)
        {
            await _db.SaveChangesAsync(cancellationToken);
            return Result.Success<IReadOnlyList<StockReservation>>(Array.Empty<StockReservation>());
        }

        var reserved = await ReserveForProductionOrderAsync(orderId, warehouseId, requirement, cancellationToken);
        if (reserved.IsFailure) return reserved;

        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("production.order.approve", nameof(ProductionOrder), order.Id.ToString(),
            newValueJson: $"warehouse={warehouseId};reserved={reserved.Value.Count}",
            cancellationToken: cancellationToken);

        return reserved;
    }
}
