using AllamErp.Domain.Common;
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
    public const string SewingDepartment = "sewing";
    public const string SilkDepartment = "silk";
    public const string GeneralDepartment = "general";

    public static string DepartmentOf(string? kind) => (kind ?? string.Empty).ToLowerInvariant() switch
    {
        "garment" or "sewing" or "fabric" => SewingDepartment,
        "printing" or "silk" or "ink" => SilkDepartment,
        _ => GeneralDepartment
    };

    public static string DepartmentTitle(string department) => department switch
    {
        SewingDepartment => "مخزن الخياطة",
        SilkDepartment => "مخزن السلك سكرين",
        _ => "مخازن عامة"
    };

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
                warehouseBalances.Count == 0 ? null : DateOnly.FromDateTime(warehouseBalances.Max(b => b.UpdatedAt))));
        }

        return rows.OrderBy(r => r.Code, StringComparer.Ordinal).ToList();
    }
}
