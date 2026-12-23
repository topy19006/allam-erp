namespace AllamErp.Domain.Entities;

public class Role
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string NameAr { get; set; } = string.Empty;
    public bool CanViewCost { get; set; }
    /// <summary>وصف الدور: لمين الدور ده وإيه اللي مسموح له — بيظهر في تقرير مراجعة الصلاحيات.</summary>
    public string? Description { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
    public ICollection<User> Users { get; set; } = new List<User>();
    public ICollection<RolePermission> Permissions { get; set; } = new List<RolePermission>();
}

public class User
{
    public int Id { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public int RoleId { get; set; }
    public string PasswordHash { get; set; } = string.Empty;
    public bool MustChangePassword { get; set; }
    public bool IsActive { get; set; } = true;
    public int FailedAttempts { get; set; }
    public DateTime? LockedUntil { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? LastLoginAt { get; set; }
    // ربط الحساب بملف الموظف (١١.٨) + دخول الورشة بالـPIN (١١.٧) + الطابعات الافتراضية (١٢.٣).
    public int? EmployeeId { get; set; }
    public string? PinHash { get; set; }
    public DateTime? PinSetAt { get; set; }
    public DateTime? LastPasswordChangeAt { get; set; }
    public string? PrinterA4 { get; set; }
    public string? PrinterReceipt { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
    public Role? Role { get; set; }
}

public class RolePermission
{
    public int Id { get; set; }
    public int RoleId { get; set; }
    public string ModuleKey { get; set; } = string.Empty;
    public bool CanView { get; set; }
    public bool CanCreate { get; set; }
    public bool CanEdit { get; set; }
    public bool CanDelete { get; set; }
    /// <summary>صلاحية تصدير وطباعة مستقلة عن العرض: اللي شايف الشاشة مش لازم يقدر يطلّع منها ملف.</summary>
    public bool CanExport { get; set; }
    public Role? Role { get; set; }
}

public class AppSetting
{
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string DataType { get; set; } = "string";
    public decimal? MinValue { get; set; }
    public decimal? MaxValue { get; set; }
}

public class AuditLog
{
    public long Id { get; set; }
    public int? UserId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string EntityName { get; set; } = string.Empty;
    public string? EntityId { get; set; }
    public string? OldValueJson { get; set; }
    public string? NewValueJson { get; set; }
    public DateTime At { get; set; }
    public string? Reason { get; set; }
    public string? MachineName { get; set; }
}

public class DocSequence
{
    public string DocType { get; set; } = string.Empty;
    public int Year { get; set; }
    public int LastSeq { get; set; }
}

public class BackupLog
{
    public int Id { get; set; }
    public string FilePath { get; set; } = string.Empty;
    public string TriggerType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public bool IntegrityOk { get; set; }
    public DateTime At { get; set; }
    public string? Note { get; set; }
}
