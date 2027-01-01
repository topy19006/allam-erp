namespace AllamErp.Domain.Entities;

public class Employee
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Department { get; set; } = string.Empty;
    /// <summary>Job title as printed on the payslip, e.g. «مشغل طباعة».</summary>
    public string JobTitle { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? NationalId { get; set; }
    /// <summary>كود الكارت/الباركود اللي العامل بيمسحه لتسجيل الحضور.</summary>
    public string? BadgeCode { get; set; }
    public string? BankName { get; set; }
    public string? BankAccount { get; set; }
    public string? Iban { get; set; }
    public string? SocialInsuranceNo { get; set; }
    public DateOnly? TerminationDate { get; set; }
    /// <summary>سبب الخروج: resignation / dismissal / contract_end / retirement / other.</summary>
    public string? TerminationReason { get; set; }
    public string PayType { get; set; } = "monthly";
    public decimal BaseSalaryOrRate { get; set; }
    public int? ShiftId { get; set; }
    public decimal FixedAllowance { get; set; }
    public DateOnly HireDate { get; set; }
    public string Status { get; set; } = "active";
    public bool IsDeleted { get; set; }
    public DateTime CreatedAt { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}

public class Shift
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    /// <summary>morning / evening / night — بتحدد معامل الإضافي الافتراضي.</summary>
    public string Kind { get; set; } = "morning";
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
    public int GraceMinutes { get; set; }
    public decimal LateDeductionPerMin { get; set; }
    public bool IsDefault { get; set; }
    /// <summary>معامل الإضافي في اليوم العادي/العطلة/الليلي.</summary>
    public decimal OvertimeFactorNormal { get; set; } = 1.5m;
    public decimal OvertimeFactorHoliday { get; set; } = 2m;
    public decimal OvertimeFactorNight { get; set; } = 2m;
    /// <summary>تقريب ساعات الإضافي لأقرب كام دقيقة (٠ = بدون تقريب).</summary>
    public int OvertimeRoundingMinutes { get; set; } = 15;
}

public class Attendance
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public DateOnly WorkDate { get; set; }
    public string Status { get; set; } = "present";
    public TimeOnly? CheckIn { get; set; }
    public TimeOnly? CheckOut { get; set; }
    public int LateMinutes { get; set; }
    public decimal OvertimeHours { get; set; }
    /// <summary>نوع الإضافي: normal / holiday / night.</summary>
    public string OvertimeKind { get; set; } = "normal";
    /// <summary>manual أو badge — مصدر التسجيل.</summary>
    public string Source { get; set; } = "manual";
    /// <summary>كود الجهاز اللي سجل الحركة (بصمة/باركود).</summary>
    public string? DeviceCode { get; set; }
    public decimal DeductionAmount { get; set; }
    public string? Note { get; set; }
}

public class EmployeeStageRate
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public int StageId { get; set; }
    public decimal PieceRate { get; set; }
}

public class PayrollRun
{
    public int Id { get; set; }
    public string Month { get; set; } = string.Empty;
    public string Status { get; set; } = "draft";
    public decimal TotalGross { get; set; }
    public decimal TotalNet { get; set; }
    public decimal GrossTotal { get; set; }
    public decimal IncomeTaxTotal { get; set; }
    public decimal SocialInsuranceTotal { get; set; }
    public decimal EndOfServiceTotal { get; set; }
    public decimal TotalTax { get; set; }
    public decimal TotalEmployeeInsurance { get; set; }
    public decimal TotalEmployerInsurance { get; set; }
    public int? JournalEntryId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? LockedAt { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
    public ICollection<PayrollLine> Lines { get; set; } = new List<PayrollLine>();
}

public class PayrollLine
{
    public int Id { get; set; }
    public int PayrollRunId { get; set; }
    public int EmployeeId { get; set; }
    public decimal BaseAmount { get; set; }
    public decimal PieceworkAmount { get; set; }
    public decimal OvertimeAmount { get; set; }
    public decimal AllowanceAmount { get; set; }
    public decimal BonusAmount { get; set; }
    public decimal LoanDeduction { get; set; }
    public decimal AbsenceDeduction { get; set; }
    public decimal OtherDeductions { get; set; }
    /// <summary>أيام إجازة «بدون أجر» في الشهر — بتتخصم كسطر ظاهر في المسير، مش في صمت.</summary>
    public int UnpaidLeaveDays { get; set; }
    /// <summary>خصم أيام الإجازة بدون أجر (أجر اليوم × الأيام) — منفصل عن خصم الغياب عشان يبان لوحده.</summary>
    public decimal UnpaidLeaveDeduction { get; set; }
    /// <summary>الإجمالي قبل الضريبة والتأمينات = أساسي + قطع + إضافي + بدلات + مكافآت.</summary>
    public decimal GrossAmount { get; set; }
    /// <summary>ضريبة كسب العمل الشهرية (شرائح من الإعدادات).</summary>
    public decimal IncomeTaxAmount { get; set; }
    /// <summary>حصة العامل في التأمينات.</summary>
    public decimal EmployeeInsuranceAmount { get; set; }
    /// <summary>حصة الشركة في التأمينات (على حساب الشركة).</summary>
    public decimal EmployerInsuranceAmount { get; set; }
    public decimal SocialInsuranceEmployee { get; set; }
    public decimal SocialInsuranceEmployer { get; set; }
    public decimal EndOfServiceProvision { get; set; }
    public decimal NetPay { get; set; }
    public decimal DisbursedAmount { get; set; }
    public DateTime? DisbursedAt { get; set; }
    public int? CashBoxId { get; set; }
    public PayrollRun? PayrollRun { get; set; }
}

public class Loan
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public decimal Amount { get; set; }
    public int InstallmentCount { get; set; }
    public decimal InstallmentAmount { get; set; }
    public decimal Remaining { get; set; }
    public string StartMonth { get; set; } = string.Empty;
    public int? CashBoxId { get; set; }
    public int? JournalEntryId { get; set; }
    public string Status { get; set; } = "active";
    public DateOnly? ClosedAt { get; set; }
}

public class LeaveRequest
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public string LeaveType { get; set; } = "annual";
    public DateOnly FromDate { get; set; }
    public DateOnly ToDate { get; set; }
    public int Days { get; set; }
    public string Status { get; set; } = "pending";
    public int? ApprovedByUserId { get; set; }
}

/// <summary>سعر قطعة لعامل على مرحلة بتاريخ سريان — تعديل السعر مايغيّرش أجور الشهور القديمة.</summary>
public class StagePieceRate
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public int StageId { get; set; }
    public decimal PieceRate { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>مكافأة أو جزاء بسبب وتاريخ وموافقة قبل المسير.</summary>
public class EmployeeAdjustment
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    /// <summary>bonus أو penalty.</summary>
    public string Kind { get; set; } = "bonus";
    public decimal Amount { get; set; }
    /// <summary>
    /// المخصوم فعلًا من الجزاء عبر المسيرات. الجزاء اللي أكبر من اللي الراتب يغطيه بيفضل باقيه
    /// مستحق على الموظف (Amount − DeductedAmount) ويتخصم في الشهور الجاية.
    /// </summary>
    public decimal DeductedAmount { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateOnly EffectiveDate { get; set; }
    public string Status { get; set; } = "pending";
    public int? ApprovedByUserId { get; set; }
    /// <summary>
    /// المسير اللي **رحّل** المكافأة دي (لحظة الترحيل، مش لحظة اعتماد المسودة — الاعتماد مابيحرّكش فلوس
    /// وقابل للرجوع). NULL = لسه ما اتدفعتش في مسير. المخالصة بتستثني اللي مسيره لسه مرحّل،
    /// وعكس قيد المسير بيرجّعها تتحسب تاني من غير ما نمسح العلامة.
    /// </summary>
    public int? PayrollRunId { get; set; }
    /// <summary>سطر المسير اللي المكافأة اندفعت فيه — بيقول مين دفعها، مش boolean.</summary>
    public int? PayrollLineId { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>مستند في ملف الموظف: عقد، صورة بطاقة، شهادة… بمرفق أو ملاحظة.</summary>
public class EmployeeDocument
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    /// <summary>contract أو id_card أو certificate أو other.</summary>
    public string Kind { get; set; } = "other";
    public string Title { get; set; } = string.Empty;
    public string? FilePath { get; set; }
    public string? Note { get; set; }
    public DateOnly? IssuedOn { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>تاريخ وظيفي: تعيين، ترقية، إنهاء.</summary>
public class EmployeeJobHistory
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    /// <summary>hired أو promoted أو transferred أو terminated.</summary>
    public string EventKind { get; set; } = "hired";
    public DateOnly EventDate { get; set; }
    public string? Title { get; set; }
    public string? Department { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; }
}
