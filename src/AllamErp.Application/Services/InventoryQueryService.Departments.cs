using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>مخزن واحد جوه قسم: عدده وأصنافه وقيمته وآخر حركة عليه.</summary>
public sealed record DepartmentWarehouseRow(int WarehouseId, string Code, string Name, string Department,
    string DepartmentTitle, int ItemCount, decimal Qty, decimal Value, DateOnly? LastMovement);

/// <summary>
/// تقسيم المخازن بالبند: مخزن الخياطة ومخزن السلك سكرين.
/// التقسيم بيجي من نوع المخزن اللي بيتسجل عند إنشائه (garment / printing / غيره = عام).
/// </summary>
public sealed partial class InventoryQueryService
{
    public const string SewingDepartment = Departments.Sewing;
    public const string SilkDepartment = Departments.Silk;
    public const string DtfDepartment = Departments.Dtf;
    public const string SubDepartment = Departments.Sub;
    public const string GeneralDepartment = Departments.General;

    /// <summary>تحويل نوع المخزن لقسمه — القاعدة الوحيدة في <see cref="Departments.OfWarehouseKind"/>.</summary>
    public static string DepartmentOf(string? kind) => Departments.OfWarehouseKind(kind);

    public static string DepartmentTitle(string department) => Departments.WarehouseTitleAr(department);

    public async Task<IReadOnlyList<DepartmentWarehouseRow>> WarehousesByDepartmentAsync(string department,
        CancellationToken cancellationToken = default)
    {
        var warehouses = await _db.Warehouses.AsNoTracking()
            .Where(w => !w.IsDeleted)
            .Select(w => new { w.Id, w.Code, w.NameAr, w.Kind })
            .ToListAsync(cancellationToken);

        var balances = await _db.StockBalances.AsNoTracking()
            .Select(b => new { b.WarehouseId, b.ItemId, b.Qty, b.UpdatedAt })
            .ToListAsync(cancellationToken);

        var avgCosts = await _db.Items.AsNoTracking()
            .Select(i => new { i.Id, i.AvgCost })
            .ToDictionaryAsync(i => i.Id, i => i.AvgCost, cancellationToken);

        // آخر حركة فعلية لكل مخزن (من StockMovements مش من تحديث الرصيد)، محوّلة ليوم محلي.
        var lastMovementByWarehouse = (await _db.StockMovements.AsNoTracking()
                .GroupBy(m => m.WarehouseId)
                .Select(g => new { WarehouseId = g.Key, LastAt = g.Max(m => m.CreatedAt) })
                .ToListAsync(cancellationToken))
            .ToDictionary(x => x.WarehouseId, x => x.LastAt);

        DateOnly? LastMovementLocal(int warehouseId) =>
            lastMovementByWarehouse.TryGetValue(warehouseId, out var at)
                ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(
                    DateTime.SpecifyKind(at, DateTimeKind.Utc), TimeZoneInfo.Local))
                : null;

        var rows = new List<DepartmentWarehouseRow>();
        foreach (var warehouse in warehouses)
        {
            var warehouseDepartment = DepartmentOf(warehouse.Kind);
            if (!string.Equals(warehouseDepartment, department, StringComparison.OrdinalIgnoreCase)) continue;

            var warehouseBalances = balances.Where(b => b.WarehouseId == warehouse.Id).ToList();
            var value = RoundingPolicy.Money(warehouseBalances.Sum(b =>
                b.Qty * (avgCosts.TryGetValue(b.ItemId, out var cost) ? cost : 0m)));

            rows.Add(new DepartmentWarehouseRow(
                warehouse.Id, warehouse.Code, warehouse.NameAr, warehouseDepartment,
                DepartmentTitle(warehouseDepartment),
                warehouseBalances.Count(b => b.Qty != 0m),
                RoundingPolicy.Quantity(warehouseBalances.Sum(b => b.Qty)),
                value,
                warehouseBalances.Count == 0 ? null : LastMovementLocal(warehouse.Id)));
        }

        return rows.OrderBy(r => r.Code, StringComparer.Ordinal).ToList();
    }
}
