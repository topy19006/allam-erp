using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>صف في شاشة ضبط شجرة المخازن: المخزن ونوعه وأبوه وعدد أبنائه.</summary>
public sealed record WarehouseSetupRow(int Id, string Code, string Name, string Kind, string KindLabel,
    string RoleLabel, int? ParentWarehouseId, string? ParentName, bool IsDepartment, int ChildCount);

/// <summary>
/// شجرة المخازن: المخزن المركزي أب لكل مخازن الأقسام. الشاشة دي بتضبط الأب،
/// والقواعد كلها هنا عشان تتختبر: مفيش دورة، ومخزن القسم ميكونش أب لحد،
/// والمخزن المركزي ميتحطش تحت قسم.
/// </summary>
public sealed class WarehouseTreeService
{
    private readonly IAppDbContext _db;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public WarehouseTreeService(IAppDbContext db, IAuditWriter audit, ICurrentUser currentUser, IClock clock)
    {
        _db = db;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<IReadOnlyList<WarehouseSetupRow>> RowsAsync(CancellationToken cancellationToken = default)
    {
        // شاشة ضبط الشجرة **مش** مقيّدة بنطاق المستخدم: دي الشاشة اللي النطاق بيتحدد منها،
        // فلو قيّدناها المستخدم المقيّد (أو المدير المقيّد) مش هيقدر يوسّع نطاق حد.
        var warehouses = await _db.Warehouses.AsNoTracking()
            .Where(w => !w.IsDeleted)
            .OrderBy(w => w.Code)
            .Select(w => new { w.Id, w.Code, w.NameAr, w.Kind, w.ParentWarehouseId })
            .ToListAsync(cancellationToken);

        var rows = new List<WarehouseSetupRow>();
        foreach (var warehouse in warehouses)
        {
            var department = Departments.OfWarehouseKind(warehouse.Kind);
            var isDepartment = department != Departments.General;
            var isCentral = string.Equals(warehouse.Kind, WarehouseKinds.Central, StringComparison.OrdinalIgnoreCase);
            // التام والهالك مخازن تابعة للمركزي — مش «غير مصنفة».
            var isCentralSide = isCentral || WarehouseKinds.IsCentralOwned(warehouse.Kind);
            var parent = warehouse.ParentWarehouseId is int parentId
                ? warehouses.FirstOrDefault(w => w.Id == parentId)
                : null;

            rows.Add(new WarehouseSetupRow(warehouse.Id, warehouse.Code, warehouse.NameAr, warehouse.Kind,
                KindLabel(warehouse.Kind),
                WarehouseKinds.IsCustody(warehouse.Kind) ? "مركزي · أمانة عملاء (جرد منفصل)"
                    : isCentralSide ? "مركزي"
                    : isDepartment ? "قسم · " + Departments.TitleAr(department) : "غير مصنف",
                warehouse.ParentWarehouseId, parent?.NameAr, isDepartment,
                warehouses.Count(w => w.ParentWarehouseId == warehouse.Id)));
        }

        return rows;
    }

    /// <summary>
    /// بيحدد أب المخزن. القواعد: المخزن ميكونش أب نفسه، ومفيش دورة،
    /// والأب لازم يكون مخزن مركزي (مخزن قسم ميكونش أب لحد).
    /// </summary>
    public async Task<Result> SetParentAsync(int warehouseId, int? parentWarehouseId,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Stock, PermissionAction.Edit))
            return Result.Failure(new Error("warehouseTree.permission", "لا تملك صلاحية ضبط شجرة المخازن"));

        var warehouse = await _db.Warehouses.FirstOrDefaultAsync(w => w.Id == warehouseId && !w.IsDeleted,
            cancellationToken);
        if (warehouse is null) return Result.Failure(new Error("warehouseTree.missing", "المخزن غير موجود"));

        if (parentWarehouseId is null)
        {
            warehouse.ParentWarehouseId = null;
            await _db.SaveChangesAsync(cancellationToken);
            await _audit.WriteAsync("stock.warehouseTree.parent", nameof(Warehouse), warehouse.Id.ToString(),
                oldValueJson: null, newValueJson: "parent=null", cancellationToken: cancellationToken);
            return Result.Success();
        }

        if (parentWarehouseId == warehouseId)
            return Result.Failure(new Error("warehouseTree.self", "المخزن مايكونش أب لنفسه"));

        var parent = await _db.Warehouses.FirstOrDefaultAsync(w => w.Id == parentWarehouseId && !w.IsDeleted,
            cancellationToken);
        if (parent is null) return Result.Failure(new Error("warehouseTree.parent", "المخزن الأب غير موجود"));

        if (!string.Equals(parent.Kind, WarehouseKinds.Central, StringComparison.OrdinalIgnoreCase))
        {
            return Result.Failure(new Error("warehouseTree.parentKind",
                $"«{parent.NameAr}» مش مخزن مركزي (نوعه {KindLabel(parent.Kind)}) — " +
                "الأب في الشجرة لازم يكون مخزن مركزي"));
        }

        if (string.Equals(warehouse.Kind, WarehouseKinds.Central, StringComparison.OrdinalIgnoreCase))
        {
            return Result.Failure(new Error("warehouseTree.centralChild",
                "المخزن المركزي ميتحطش تحت مخزن تاني"));
        }

        // مفيش دورة: نمشي لفوق من الأب لحد ما نوصل لآخر واحد.
        var visited = new HashSet<int>();
        int? cursor = parent.Id;
        while (cursor is int id)
        {
            if (!visited.Add(id))
                return Result.Failure(new Error("warehouseTree.cycle", "فيه دورة في الشجرة — الأب ده تابع للمخزن نفسه"));
            if (id == warehouseId)
                return Result.Failure(new Error("warehouseTree.cycle", "مينفعش المخزن يبقى أب لجدّه"));

            cursor = await _db.Warehouses.AsNoTracking()
                .Where(w => w.Id == id)
                .Select(w => w.ParentWarehouseId)
                .FirstOrDefaultAsync(cancellationToken);
        }

        var old = warehouse.ParentWarehouseId;
        warehouse.ParentWarehouseId = parent.Id;
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("stock.warehouseTree.parent", nameof(Warehouse), warehouse.Id.ToString(),
            oldValueJson: old?.ToString() ?? "null", newValueJson: $"parent={parent.Id}",
            cancellationToken: cancellationToken);
        return Result.Success();
    }

    /// <summary>وسم نوع المخزن اللي بيظهر في الشاشة.</summary>
    public static string KindLabel(string? kind) => Departments.Normalize(kind) switch
    {
        WarehouseKinds.Central => "مركزي",
        WarehouseKinds.Garment => "خياطة",
        WarehouseKinds.Printing => "سلك سكرين",
        WarehouseKinds.Dtf => "DTF",
        WarehouseKinds.Sub => "سبليميشن",
        WarehouseKinds.Finished => "تام الصنع",
        WarehouseKinds.Scrap => "هالك",
        WarehouseKinds.Custody => "أمانة عملاء",
        "raw" => "خامات",
        _ => "غير مصنف"
    };
}
