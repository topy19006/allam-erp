namespace AllamErp.Domain.Entities;

/// <summary>جهاز بصمة/باركود مصرّح له بتسجيل الحضور.</summary>
public class AttendanceDevice
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Location { get; set; }
    public bool IsAuthorized { get; set; } = true;
    public DateTime? LastSeenAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>رصيد إجازات الموظف في سنة: المستحق، المرحّل من السنة اللي فاتت، والمستخدم.</summary>
public class LeaveBalance
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public int Year { get; set; }
    public decimal EntitlementDays { get; set; }
    public decimal CarriedDays { get; set; }
    public decimal UsedDays { get; set; }
    public string? Note { get; set; }

    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public decimal AvailableDays => EntitlementDays + CarriedDays - UsedDays;
}

/// <summary>قسط سلفة بتاريخ استحقاق — بيتخصم في مسير الشهر اللي بيغطي التاريخ.</summary>
public class LoanInstallment
{
    public int Id { get; set; }
    public int LoanId { get; set; }
    public int Seq { get; set; }
    public DateOnly DueDate { get; set; }
    public decimal Amount { get; set; }
    public decimal PaidAmount { get; set; }
    /// <summary>due / paid.</summary>
    public string Status { get; set; } = "due";
    public int? PayrollRunId { get; set; }
    public Loan? Loan { get; set; }
}

/// <summary>
/// قاعدة جزاء أو مكافأة: عدد تأخيرات أو غياب بدون إذن بيولّد جزاء تلقائي (مقترح للمراجعة قبل المسير).
/// </summary>
public class EmployeeAdjustmentRule
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    /// <summary>bonus أو penalty.</summary>
    public string Kind { get; set; } = "penalty";
    /// <summary>late_count أو absence_count أو defect_rate.</summary>
    public string TriggerKind { get; set; } = "late_count";
    public decimal Threshold { get; set; }
    /// <summary>مبلغ ثابت أو أيام أجر — حسب Unit.</summary>
    public decimal Amount { get; set; }
    /// <summary>amount أو day.</summary>
    public string Unit { get; set; } = "amount";
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
}

/// <summary>عقد الموظف: النوع، المدة، نسخة مرفقة، وسجل التجديد.</summary>
public class EmployeeContract
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    /// <summary>permanent أو fixed_term أو temporary.</summary>
    public string ContractType { get; set; } = "permanent";
    public DateOnly StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public decimal? Salary { get; set; }
    public string? FilePath { get; set; }
    /// <summary>active أو expired أو renewed.</summary>
    public string Status { get; set; } = "active";
    public int? RenewedFromContractId { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>تقييم أداء دوري: كفاءة الإنتاج، الالتزام، الجودة — بدرجات من ١٠٠.</summary>
public class EmployeeEvaluation
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    /// <summary>الشهر بصيغة YYYY-MM.</summary>
    public string Period { get; set; } = string.Empty;
    public decimal EfficiencyScore { get; set; }
    public decimal PunctualityScore { get; set; }
    public decimal QualityScore { get; set; }
    public decimal TotalScore { get; set; }
    public string? Notes { get; set; }
    public int? EvaluatedByUserId { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>تغيير راتب بتاريخ سريان — ملف الموظف بيقرأ منه التايم لاين.</summary>
public class EmployeeSalaryChange
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public DateOnly EffectiveDate { get; set; }
    public decimal OldSalary { get; set; }
    public decimal NewSalary { get; set; }
    public string? Reason { get; set; }
    public int? ChangedByUserId { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// شريحة ضريبة كسب العمل. الشرائح من الإعدادات (الجدول ده) مش أرقام ثابتة في الكود.
/// </summary>
public class PayrollTaxBracket
{
    public int Id { get; set; }
    public int Seq { get; set; }
    /// <summary>بداية الشريحة بالجنيه في السنة.</summary>
    public decimal FromAmount { get; set; }
    /// <summary>نهاية الشريحة — فاضية معناها مفتوحة.</summary>
    public decimal? ToAmount { get; set; }
    public decimal RatePct { get; set; }
    public bool IsActive { get; set; } = true;
}
