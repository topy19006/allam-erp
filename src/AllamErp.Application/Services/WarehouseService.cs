using System.Globalization;
using AllamErp.Application.Security;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>بيانات مخزن من الشاشة.</summary>
public sealed record WarehouseDraft(string Code, string NameAr, string Kind, int? ParentWarehouseId, int? BranchId,
    string? ResponsibleName = null);

/// <summary>
/// إضافة وتعديل المخازن من جوه البرنامج. قبل كده المخازن كانت بتتعمل في التهيئة الأولية بس،
/// فمصنع عايز مخزن قسم جديد (أو مخزن منتج تام) ماكانش قادر يضيفه.
/// الحذف ممنوع لو فيه رصيد أو حركة مخزنية أو مخازن قسم تحته.
/// </summary>
public sealed class WarehouseService
{
    private readonly IAppDbContext _db;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly WarehouseScopeService? _scope;

    public WarehouseService(IAppDbContext db, IAuditWriter audit, ICurrentUser currentUser,
        WarehouseScopeService? scope = null)
    {
        _db = db;
        _audit = audit;
        _currentUser = currentUser;
        _scope = scope;
    }

    /// <summary>أنواع المخازن اللي الشاشة بتعرضها (من الثوابت مش من نص حر).</summary>
    public static IReadOnlyList<(string Key, string Label)> Kinds { get; } = new[]
    {
        (WarehouseKinds.Central, "مركزي"),
        (WarehouseKinds.Garment, "خامات خياطة"),
        (WarehouseKinds.Printing, "خامات طباعة"),
        (WarehouseKinds.Finished, "منتج تام"),
        (WarehouseKinds.Scrap, "هالك"),
        (WarehouseKinds.Dtf, "قسم DTF"),
        (WarehouseKinds.Sub, "قسم سبليميشن"),
        (WarehouseKinds.Custody, "أمانة عملاء (جرد منفصل)")
    };

    public Task<Warehouse?> FindAsync(int warehouseId, CancellationToken cancellationToken = default) =>
        _db.Warehouses.AsNoTracking().FirstOrDefaultAsync(w => w.Id == warehouseId && !w.IsDeleted, cancellationToken);

    /// <summary>قايمة المخازن للفلاتر والقوايم — بنفس نطاق المستخدم اللي العمليات بتتحقق منه.</summary>
    public async Task<IReadOnlyList<Warehouse>> ListAsync(CancellationToken cancellationToken = default)
    {
        var allowed = _scope is null ? null : await _scope.AllowedAsync(cancellationToken);
        return await _db.Warehouses.AsNoTracking()
            .Where(w => !w.IsDeleted && (allowed == null || allowed.Contains(w.Id)))
            .OrderBy(w => w.Code)
            .ToListAsync(cancellationToken);
    }

    public async Task<Result<Warehouse>> CreateAsync(WarehouseDraft draft, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Stock, PermissionAction.Create))
            return Result.Failure<Warehouse>(new Error("warehouse.permission", "لا تملك صلاحية إضافة مخازن"));

        var error = await ValidateAsync(draft, null, cancellationToken);
        if (error is not null) return Result.Failure<Warehouse>(error);

        var warehouse = new Warehouse
        {
            Code = draft.Code.Trim(),
            NameAr = draft.NameAr.Trim(),
            Kind = draft.Kind,
            ParentWarehouseId = draft.ParentWarehouseId,
            BranchId = draft.BranchId,
            ResponsibleName = string.IsNullOrWhiteSpace(draft.ResponsibleName) ? null : draft.ResponsibleName.Trim()
        };
        _db.Warehouses.Add(warehouse);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("warehouse.create", nameof(Warehouse), warehouse.Id.ToString(),
            newValueJson: $"code={warehouse.Code};name={warehouse.NameAr};kind={warehouse.Kind}",
            cancellationToken: cancellationToken);
        return Result.Success(warehouse);
    }

    public async Task<Result<Warehouse>> UpdateAsync(int warehouseId, WarehouseDraft draft,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Stock, PermissionAction.Edit))
            return Result.Failure<Warehouse>(new Error("warehouse.permission", "لا تملك صلاحية تعديل المخازن"));

        var warehouse = await _db.Warehouses.FirstOrDefaultAsync(w => w.Id == warehouseId && !w.IsDeleted,
            cancellationToken);
        if (warehouse is null) return Result.Failure<Warehouse>(new Error("warehouse.missing", "المخزن غير موجود"));

        var error = await ValidateAsync(draft, warehouseId, cancellationToken);
        if (error is not null) return Result.Failure<Warehouse>(error);

        var oldKind = warehouse.Kind;
        var oldName = warehouse.NameAr;

        warehouse.Code = draft.Code.Trim();
        warehouse.NameAr = draft.NameAr.Trim();
        warehouse.Kind = draft.Kind;
        warehouse.ParentWarehouseId = draft.ParentWarehouseId;
        warehouse.BranchId = draft.BranchId;
        warehouse.ResponsibleName = string.IsNullOrWhiteSpace(draft.ResponsibleName) ? null : draft.ResponsibleName.Trim();
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("warehouse.update", nameof(Warehouse), warehouse.Id.ToString(),
            oldValueJson: $"name={oldName};kind={oldKind}",
            newValueJson: $"name={warehouse.NameAr};kind={warehouse.Kind}", cancellationToken: cancellationToken);
        return Result.Success(warehouse);
    }

    /// <summary>حذف منطقي بشرط: مفيش رصيد، مفيش حركة، مفيش مخازن قسم تحته.</summary>
    public async Task<Result> DeleteAsync(int warehouseId, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Stock, PermissionAction.Delete))
            return Result.Failure(new Error("warehouse.permission", "لا تملك صلاحية حذف المخازن"));

        var warehouse = await _db.Warehouses.FirstOrDefaultAsync(w => w.Id == warehouseId && !w.IsDeleted,
            cancellationToken);
        if (warehouse is null) return Result.Failure(new Error("warehouse.missing", "المخزن غير موجود"));

        // مخزن الأمانة هو سطر أمتار العملاء في شجرة المخازن: حذفه بيسيب أمتار مسجلة من غير سطر.
        if (WarehouseKinds.IsCustody(warehouse.Kind))
        {
            var custodyRows = await _db.CustomerCustodies.CountAsync(c => !c.IsDeleted, cancellationToken);
            if (custodyRows > 0)
                return Result.Failure(new Error("warehouse.custody",
                    $"على مخزن الأمانة {custodyRows} سطر أمانة عملاء — أمتار العملاء هتختفي من الشجرة لو اتحذف"));
        }

        var stock = await _db.StockBalances.Where(b => b.WarehouseId == warehouseId)
            .SumAsync(b => (decimal?)b.Qty, cancellationToken) ?? 0m;
        if (RoundingPolicy.Quantity(stock) != 0m)
            return Result.Failure(new Error("warehouse.stock",
                $"المخزن فيه رصيد {(stock).ToString("N2", CultureInfo.InvariantCulture)} — مينفعش يتحذف قبل ما يتفضّى"));

        var movements = await _db.StockMovements.CountAsync(m => m.WarehouseId == warehouseId, cancellationToken);
        if (movements > 0)
            return Result.Failure(new Error("warehouse.movements",
                $"على المخزن {movements} حركة مخزنية — الحذف هيكسر تاريخ الحركة، اقفله بدل ما تحذفه"));

        var children = await _db.Warehouses.CountAsync(w => w.ParentWarehouseId == warehouseId && !w.IsDeleted,
            cancellationToken);
        if (children > 0)
            return Result.Failure(new Error("warehouse.children",
                $"تحت المخزن {children} مخزن قسم — انقلهم لمخزن تاني الأول"));

        warehouse.IsDeleted = true;
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("warehouse.delete", nameof(Warehouse), warehouseId.ToString(),
            cancellationToken: cancellationToken);
        return Result.Success();
    }

    private async Task<Error?> ValidateAsync(WarehouseDraft draft, int? excludeId, CancellationToken cancellationToken)
    {
        var code = draft.Code?.Trim() ?? string.Empty;
        if (code.Length == 0) return new Error("warehouse.code", "كود المخزن مطلوب");
        if (string.IsNullOrWhiteSpace(draft.NameAr)) return new Error("warehouse.name", "اسم المخزن مطلوب");
        if (!Kinds.Any(k => k.Key == draft.Kind)) return new Error("warehouse.kind", "نوع المخزن غير معروف");

        var lowered = code.ToLower();
        var duplicate = await _db.Warehouses.AnyAsync(w => !w.IsDeleted && w.Code.ToLower() == lowered &&
                                                           (excludeId == null || w.Id != excludeId), cancellationToken);
        if (duplicate) return new Error("warehouse.duplicate", $"كود المخزن «{code}» مستخدم بالفعل");

        var duplicateName = await _db.Warehouses.AnyAsync(w => !w.IsDeleted && w.NameAr == draft.NameAr.Trim() &&
                                                               (excludeId == null || w.Id != excludeId),
            cancellationToken);
        if (duplicateName) return new Error("warehouse.duplicateName", $"فيه مخزن بنفس الاسم «{draft.NameAr.Trim()}»");

        // مخزن أمانة واحد بس: الشجرة بتعرض سطر أمانة واحد، فمخزن تاني بنفس النوع هيتوه.
        if (WarehouseKinds.IsCustody(draft.Kind) &&
            await _db.Warehouses.AnyAsync(w => !w.IsDeleted && w.Kind == WarehouseKinds.Custody &&
                                               (excludeId == null || w.Id != excludeId), cancellationToken))
            return new Error("warehouse.custodySingle",
                "فيه مخزن أمانة عملاء بالفعل — النظام بيعرض سطر أمانة واحد بس");

        if (draft.ParentWarehouseId is int parentId)
        {
            if (parentId == excludeId) return new Error("warehouse.parent", "المخزن مايكونش أب لنفسه");
            var parentExists = await _db.Warehouses.AnyAsync(w => w.Id == parentId && !w.IsDeleted, cancellationToken);
            if (!parentExists) return new Error("warehouse.parent", "المخزن الأب غير موجود");
        }

        return null;
    }
}
