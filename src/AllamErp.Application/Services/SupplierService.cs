using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>بيانات مورد من الشاشة.</summary>
public sealed record SupplierDraft(
    string Code, string Name, string? Phone, string? Address, string? Category,
    int PaymentTermsDays, string? PaymentTermsText, string? TaxRegNo, string? Notes, bool IsActive = true);

/// <summary>
/// إضافة وتعديل الموردين من جوه البرنامج. قبل كده الموردين كانوا بيتضافوا باستيراد Excel بس
/// (زي الأصناف قبل شاشة الصنف)، فمصنع جديد ماكانش يقدر يضيف مورد من البرنامج.
/// </summary>
public sealed class SupplierService
{
    private readonly IAppDbContext _db;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public SupplierService(IAppDbContext db, IAuditWriter audit, ICurrentUser currentUser, IClock clock)
    {
        _db = db;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
    }

    public Task<Supplier?> FindAsync(int supplierId, CancellationToken cancellationToken = default) =>
        _db.Suppliers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == supplierId && !s.IsDeleted, cancellationToken);

    public async Task<IReadOnlyList<Supplier>> ListAsync(CancellationToken cancellationToken = default) =>
        await _db.Suppliers.AsNoTracking().Where(s => !s.IsDeleted).OrderBy(s => s.Name).ToListAsync(cancellationToken);

    public async Task<Result<Supplier>> CreateAsync(SupplierDraft draft, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Purchases, PermissionAction.Create))
            return Result.Failure<Supplier>(new Error("supplier.permission", "لا تملك صلاحية إضافة موردين"));

        var error = await ValidateAsync(draft, null, cancellationToken);
        if (error is not null) return Result.Failure<Supplier>(error);

        var supplier = new Supplier
        {
            Code = draft.Code.Trim(),
            Name = draft.Name.Trim(),
            Phone = NullIfEmpty(draft.Phone),
            Address = NullIfEmpty(draft.Address),
            Category = NullIfEmpty(draft.Category),
            PaymentTermsDays = draft.PaymentTermsDays,
            PaymentTermsText = NullIfEmpty(draft.PaymentTermsText),
            TaxRegNo = NullIfEmpty(draft.TaxRegNo),
            Notes = NullIfEmpty(draft.Notes),
            IsActive = draft.IsActive,
            CreatedAt = _clock.UtcNow
        };
        _db.Suppliers.Add(supplier);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("supplier.create", nameof(Supplier), supplier.Id.ToString(),
            newValueJson: $"code={supplier.Code};name={supplier.Name}", cancellationToken: cancellationToken);
        return Result.Success(supplier);
    }

    public async Task<Result<Supplier>> UpdateAsync(int supplierId, SupplierDraft draft,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Purchases, PermissionAction.Edit))
            return Result.Failure<Supplier>(new Error("supplier.permission", "لا تملك صلاحية تعديل الموردين"));

        var supplier = await _db.Suppliers.FirstOrDefaultAsync(s => s.Id == supplierId && !s.IsDeleted, cancellationToken);
        if (supplier is null) return Result.Failure<Supplier>(new Error("supplier.missing", "المورد غير موجود"));

        var error = await ValidateAsync(draft, supplierId, cancellationToken);
        if (error is not null) return Result.Failure<Supplier>(error);

        var oldCode = supplier.Code;
        var oldName = supplier.Name;

        supplier.Code = draft.Code.Trim();
        supplier.Name = draft.Name.Trim();
        supplier.Phone = NullIfEmpty(draft.Phone);
        supplier.Address = NullIfEmpty(draft.Address);
        supplier.Category = NullIfEmpty(draft.Category);
        supplier.PaymentTermsDays = draft.PaymentTermsDays;
        supplier.PaymentTermsText = NullIfEmpty(draft.PaymentTermsText);
        supplier.TaxRegNo = NullIfEmpty(draft.TaxRegNo);
        supplier.Notes = NullIfEmpty(draft.Notes);
        supplier.IsActive = draft.IsActive;
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("supplier.update", nameof(Supplier), supplier.Id.ToString(),
            oldValueJson: $"code={oldCode};name={oldName}",
            newValueJson: $"code={supplier.Code};name={supplier.Name}", cancellationToken: cancellationToken);
        return Result.Success(supplier);
    }

    /// <summary>حذف منطقي: مينفعش يتحذف مورد عليه رصيد أو أوامر شراء مفتوحة.</summary>
    public async Task<Result> DeleteAsync(int supplierId, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Purchases, PermissionAction.Delete))
            return Result.Failure(new Error("supplier.permission", "لا تملك صلاحية حذف الموردين"));

        var supplier = await _db.Suppliers.FirstOrDefaultAsync(s => s.Id == supplierId && !s.IsDeleted, cancellationToken);
        if (supplier is null) return Result.Failure(new Error("supplier.missing", "المورد غير موجود"));

        if (RoundingPolicy.Money(supplier.Balance) != 0m)
            return Result.Failure(new Error("supplier.balance",
                $"المورد عليه رصيد {(supplier.Balance).ToString("N2", CultureInfo.InvariantCulture)} — مينفعش يتحذف قبل ما يتسدد"));

        var openOrders = await _db.PurchaseOrders.CountAsync(o => o.SupplierId == supplierId && !o.IsDeleted &&
                                                                  o.Status != "closed" && o.Status != "cancelled",
            cancellationToken);
        if (openOrders > 0)
            return Result.Failure(new Error("supplier.orders",
                $"فيه {openOrders} أمر شراء مفتوح للمورد — اقفله الأول"));

        supplier.IsDeleted = true;
        supplier.DeletedAt = _clock.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("supplier.delete", nameof(Supplier), supplierId.ToString(),
            cancellationToken: cancellationToken);
        return Result.Success();
    }

    private async Task<Error?> ValidateAsync(SupplierDraft draft, int? excludeId, CancellationToken cancellationToken)
    {
        var code = draft.Code?.Trim() ?? string.Empty;
        if (code.Length == 0) return new Error("supplier.code", "كود المورد مطلوب");
        if (string.IsNullOrWhiteSpace(draft.Name)) return new Error("supplier.name", "اسم المورد مطلوب");
        if (draft.PaymentTermsDays < 0) return new Error("supplier.terms", "مدة السداد لا تكون بالسالب");

        var lowered = code.ToLower();
        var duplicate = await _db.Suppliers.AnyAsync(s => !s.IsDeleted && s.Code.ToLower() == lowered &&
                                                          (excludeId == null || s.Id != excludeId), cancellationToken);
        if (duplicate) return new Error("supplier.duplicate", $"كود المورد «{code}» مستخدم بالفعل في مورد تاني");

        return null;
    }

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
