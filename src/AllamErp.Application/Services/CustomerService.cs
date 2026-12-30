using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>بيانات عميل من الشاشة.</summary>
public sealed record CustomerDraft(
    string Code, string Name, string? Phone, string? Address,
    int PaymentTermsDays, string? PaymentTermsText, string? TaxRegNo, string? Notes);

/// <summary>
/// إضافة وتعديل العملاء من شاشة العملاء. قبل كده العميل كان بيتضاف من محرر الفاتورة بس
/// (اسم وتليفون بس)، فشاشة العملاء ماكانش ليها أي طريقة لإضافة عميل.
/// </summary>
public sealed class CustomerService
{
    private readonly IAppDbContext _db;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public CustomerService(IAppDbContext db, IAuditWriter audit, ICurrentUser currentUser, IClock clock)
    {
        _db = db;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
    }

    public Task<Customer?> FindAsync(int customerId, CancellationToken cancellationToken = default) =>
        _db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == customerId && !c.IsDeleted, cancellationToken);

    public async Task<Result<Customer>> CreateAsync(CustomerDraft draft, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Parties, PermissionAction.Create))
            return Result.Failure<Customer>(new Error("customer.permission", "لا تملك صلاحية إضافة عملاء"));

        var error = await ValidateAsync(draft, null, cancellationToken);
        if (error is not null) return Result.Failure<Customer>(error);

        var customer = new Customer
        {
            Code = draft.Code.Trim(),
            Name = draft.Name.Trim(),
            Phone = NullIfEmpty(draft.Phone),
            Address = NullIfEmpty(draft.Address),
            PaymentTermsDays = draft.PaymentTermsDays,
            PaymentTermsText = NullIfEmpty(draft.PaymentTermsText),
            TaxRegNo = NullIfEmpty(draft.TaxRegNo),
            Notes = NullIfEmpty(draft.Notes),
            CreatedAt = _clock.UtcNow
        };
        _db.Customers.Add(customer);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("customer.create", nameof(Customer), customer.Id.ToString(),
            newValueJson: $"code={customer.Code};name={customer.Name}", cancellationToken: cancellationToken);
        return Result.Success(customer);
    }

    public async Task<Result<Customer>> UpdateAsync(int customerId, CustomerDraft draft,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Parties, PermissionAction.Edit))
            return Result.Failure<Customer>(new Error("customer.permission", "لا تملك صلاحية تعديل العملاء"));

        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == customerId && !c.IsDeleted, cancellationToken);
        if (customer is null) return Result.Failure<Customer>(new Error("customer.missing", "العميل غير موجود"));

        var error = await ValidateAsync(draft, customerId, cancellationToken);
        if (error is not null) return Result.Failure<Customer>(error);

        var oldCode = customer.Code;
        var oldName = customer.Name;

        customer.Code = draft.Code.Trim();
        customer.Name = draft.Name.Trim();
        customer.Phone = NullIfEmpty(draft.Phone);
        customer.Address = NullIfEmpty(draft.Address);
        customer.PaymentTermsDays = draft.PaymentTermsDays;
        customer.PaymentTermsText = NullIfEmpty(draft.PaymentTermsText);
        customer.TaxRegNo = NullIfEmpty(draft.TaxRegNo);
        customer.Notes = NullIfEmpty(draft.Notes);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("customer.update", nameof(Customer), customer.Id.ToString(),
            oldValueJson: $"code={oldCode};name={oldName}",
            newValueJson: $"code={customer.Code};name={customer.Name}", cancellationToken: cancellationToken);
        return Result.Success(customer);
    }

    private async Task<Error?> ValidateAsync(CustomerDraft draft, int? excludeId, CancellationToken cancellationToken)
    {
        var code = draft.Code?.Trim() ?? string.Empty;
        if (code.Length == 0) return new Error("customer.code", "كود العميل مطلوب");
        if (string.IsNullOrWhiteSpace(draft.Name)) return new Error("customer.name", "اسم العميل مطلوب");
        if (draft.PaymentTermsDays < 0) return new Error("customer.terms", "مدة السداد لا تكون بالسالب");

        var lowered = code.ToLower();
        var duplicate = await _db.Customers.AnyAsync(c => !c.IsDeleted && c.Code.ToLower() == lowered &&
                                                          (excludeId == null || c.Id != excludeId), cancellationToken);
        if (duplicate) return new Error("customer.duplicate", $"كود العميل «{code}» مستخدم بالفعل في عميل تاني");

        return null;
    }

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
