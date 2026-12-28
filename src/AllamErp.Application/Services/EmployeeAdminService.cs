using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>البيانات اللي بتتدخل من شاشة موظف جديد/تعديل.</summary>
public sealed record EmployeeDraft(
    string Code,
    string FullName,
    string Department,
    string? JobTitle,
    string PayType,
    decimal BaseSalaryOrRate,
    decimal FixedAllowance,
    DateOnly HireDate,
    string? BadgeCode,
    string? Phone);

/// <summary>صف في قائمة الموظفين داخل شاشة التحرير.</summary>
public sealed record EmployeeEditorRow(int Id, string Code, string FullName, string Department, string PayType,
    decimal BaseSalaryOrRate, string Status, bool HasBadge)
{
    public string PayTypeTitle => EmployeeAdminService.PayTypeTitle(PayType);
    public string StatusLabel => Status == "active" ? "على رأس العمل" : "موقوف";
    public string BadgeLabel => HasBadge ? "ليه كارت" : "مفيش كارت";
}

/// <summary>
/// إضافة وتعديل الموظفين — كانت الشاشة عرض بس، فمفيش طريقة تضيف عامل في البرنامج خالص.
/// كل التحقق هنا (كود مكرر، اسم، راتب سالب، تاريخ تعيين مستقبلي، كارت بصمة مكرر) عشان
/// الشاشة والتصدير والاستيراد يمشوا على نفس القواعد.
/// </summary>
public sealed class EmployeeAdminService
{
    public const string Monthly = "monthly";
    public const string Piece = "piece";
    public const string Stage = "stage";

    public static readonly IReadOnlyList<string> PayTypes = new[] { Monthly, Piece, Stage };

    public static string PayTypeTitle(string payType) => payType switch
    {
        Monthly => "شهري",
        Piece => "بالقطعة",
        Stage => "بالمرحلة",
        _ => payType
    };

    private readonly IAppDbContext _db;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;
    private readonly IAuditWriter _audit;

    public EmployeeAdminService(IAppDbContext db, ICurrentUser currentUser, IClock clock, IAuditWriter audit)
    {
        _db = db;
        _currentUser = currentUser;
        _clock = clock;
        _audit = audit;
    }

    private Result Guard(PermissionAction action) =>
        _currentUser.UserId is null
            ? Result.Success()
            : _currentUser.HasPermission(Modules.Employees, action)
                ? Result.Success()
                : Result.Failure(PermissionGuard.Denied(Modules.Employees, action));

    public async Task<IReadOnlyList<EmployeeEditorRow>> ListAsync(CancellationToken cancellationToken = default)
    {
        var rows = await _db.Employees.AsNoTracking()
            .Where(e => !e.IsDeleted)
            .OrderBy(e => e.Code)
            .Select(e => new EmployeeEditorRow(e.Id, e.Code, e.FullName, e.Department, e.PayType,
                e.BaseSalaryOrRate, e.Status, e.BadgeCode != null && e.BadgeCode != ""))
            .ToListAsync(cancellationToken);

        return rows;
    }

    public async Task<EmployeeDraft?> GetAsync(int employeeId, CancellationToken cancellationToken = default)
    {
        var employee = await _db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == employeeId && !e.IsDeleted, cancellationToken);
        if (employee is null) return null;

        return new EmployeeDraft(employee.Code, employee.FullName, employee.Department, employee.JobTitle,
            employee.PayType, employee.BaseSalaryOrRate, employee.FixedAllowance, employee.HireDate,
            employee.BadgeCode, employee.Phone);
    }

    /// <summary>القيم المتاحة كأقسام: اللي مستخدمة فعلاً، عشان مايبقاش فيه «خياطة» و«الخياطة».</summary>
    public async Task<IReadOnlyList<string>> DepartmentsAsync(CancellationToken cancellationToken = default)
    {
        var used = await _db.Employees.AsNoTracking()
            .Where(e => !e.IsDeleted && e.Department != "")
            .Select(e => e.Department)
            .Distinct()
            .OrderBy(d => d)
            .ToListAsync(cancellationToken);

        var standard = new[] { "خياطة", "سلك سكرين", "طباعة", "DTF", "سبليميشن", "فصل ألوان", "قص وليزر", "مخازن", "إدارة" };
        return standard.Concat(used.Where(d => !standard.Contains(d))).ToList();
    }

    /// <summary>إنشاء أو تعديل. المعرّف null = موظف جديد.</summary>
    public async Task<Result<Employee>> SaveAsync(int? employeeId, EmployeeDraft draft,
        CancellationToken cancellationToken = default)
    {
        var guard = Guard(employeeId is null ? PermissionAction.Create : PermissionAction.Edit);
        if (guard.IsFailure) return Result.Failure<Employee>(guard.Error);

        var code = (draft.Code ?? string.Empty).Trim();
        if (code.Length == 0)
            return Result.Failure<Employee>(new Error("employee.code", "كود الموظف مطلوب"));

        var name = (draft.FullName ?? string.Empty).Trim();
        if (name.Length == 0)
            return Result.Failure<Employee>(new Error("employee.name", "اسم الموظف مطلوب"));

        var payType = string.IsNullOrWhiteSpace(draft.PayType) ? Monthly : draft.PayType.Trim().ToLowerInvariant();
        if (!PayTypes.Contains(payType))
            return Result.Failure<Employee>(new Error("employee.payType",
                "نوع الأجر لازم يكون شهري أو بالقطعة أو بالمرحلة"));

        if (draft.BaseSalaryOrRate < 0m)
            return Result.Failure<Employee>(new Error("employee.salary", "الراتب أو سعر القطعة مينفعش يكون بالسالب"));

        if (draft.FixedAllowance < 0m)
            return Result.Failure<Employee>(new Error("employee.allowance", "البدل الثابت مينفعش يكون بالسالب"));

        if (draft.HireDate > _clock.Today)
            return Result.Failure<Employee>(new Error("employee.hireDate",
                $"تاريخ التعيين ({draft.HireDate:yyyy-MM-dd}) في المستقبل — النهاردة {_clock.Today:yyyy-MM-dd}"));

        var duplicateCode = await _db.Employees.AsNoTracking()
            .Where(e => !e.IsDeleted && e.Code.ToLower() == code.ToLower())
            .Where(e => employeeId == null || e.Id != employeeId)
            .Select(e => new { e.Code, e.FullName })
            .FirstOrDefaultAsync(cancellationToken);
        if (duplicateCode is not null)
            return Result.Failure<Employee>(new Error("employee.code.duplicate",
                $"الكود «{duplicateCode.Code}» مستخدم بالفعل للموظف {duplicateCode.FullName} — اختر كود تاني"));

        var badge = string.IsNullOrWhiteSpace(draft.BadgeCode) ? null : draft.BadgeCode.Trim();
        if (badge is not null)
        {
            var badgeOwner = await _db.Employees.AsNoTracking()
                .Where(e => !e.IsDeleted && e.BadgeCode == badge)
                .Where(e => employeeId == null || e.Id != employeeId)
                .Select(e => e.FullName)
                .FirstOrDefaultAsync(cancellationToken);
            if (badgeOwner is not null)
                return Result.Failure<Employee>(new Error("employee.badge.duplicate",
                    $"كارت البصمة «{badge}» مسجل بالفعل للموظف {badgeOwner} — كارت واحد لكل موظف"));
        }

        var employee = employeeId is null
            ? null
            : await _db.Employees.FirstOrDefaultAsync(e => e.Id == employeeId && !e.IsDeleted, cancellationToken);
        if (employeeId is not null && employee is null)
            return Result.Failure<Employee>(new Error("employee.missing", "الموظف غير موجود"));

        var created = employee is null;
        employee ??= new Employee { Status = "active", CreatedAt = _clock.UtcNow };
        var before = created
            ? null
            : $"{employee.Code};{employee.FullName};{employee.Department};{employee.PayType};{employee.BaseSalaryOrRate}";

        employee.Code = code;
        employee.FullName = name;
        employee.Department = (draft.Department ?? string.Empty).Trim();
        employee.JobTitle = (draft.JobTitle ?? string.Empty).Trim();
        employee.PayType = payType;
        employee.BaseSalaryOrRate = draft.BaseSalaryOrRate;
        employee.FixedAllowance = draft.FixedAllowance;
        employee.HireDate = draft.HireDate;
        employee.BadgeCode = badge;
        employee.Phone = string.IsNullOrWhiteSpace(draft.Phone) ? null : draft.Phone.Trim();

        if (created) _db.Employees.Add(employee);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync(created ? "employee.create" : "employee.update", nameof(Employee),
            employee.Id.ToString(),
            oldValueJson: before,
            newValueJson: $"{employee.Code};{employee.FullName};{employee.Department};{employee.PayType};{employee.BaseSalaryOrRate}",
            cancellationToken: cancellationToken);

        return Result.Success(employee);
    }

    /// <summary>إيقاف/إرجاع موظف للعمل — مش حذف، عشان تاريخه في المسير والحضور يفضل موجود.</summary>
    public async Task<Result> SetStatusAsync(int employeeId, bool active, CancellationToken cancellationToken = default)
    {
        var guard = Guard(PermissionAction.Edit);
        if (guard.IsFailure) return guard;

        var employee = await _db.Employees.FirstOrDefaultAsync(e => e.Id == employeeId && !e.IsDeleted, cancellationToken);
        if (employee is null) return Result.Failure(new Error("employee.missing", "الموظف غير موجود"));

        var before = employee.Status;
        employee.Status = active ? "active" : "inactive";
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("employee.status", nameof(Employee), employeeId.ToString(),
            oldValueJson: before, newValueJson: employee.Status, cancellationToken: cancellationToken);
        return Result.Success();
    }
}
