namespace AllamErp.Domain.Entities;

public class Account
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string AccountType { get; set; } = "asset";
    public int? ParentId { get; set; }
    public string NormalSide { get; set; } = "debit";
    public bool IsHeader { get; set; }
    public bool IsActive { get; set; } = true;
    public decimal Balance { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}

public class AccountMapping
{
    public int Id { get; set; }
    public string MappingKey { get; set; } = string.Empty;
    public string AccountCode { get; set; } = string.Empty;
    public string? Description { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}

public class CostCenter
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string NameAr { get; set; } = string.Empty;
    /// <summary>
    /// القسم اللي مركز التكلفة بيتبعه (قيم <see cref="Departments"/>، و«عام» لو مش تابع لقسم).
    /// القسم بيتقرأ من هنا بدل ما يتكرر على كل سطر قيد — ده اللي أرباح الأقسام بتتجمّع عليه.
    /// </summary>
    public string Department { get; set; } = Departments.General;
    public bool IsActive { get; set; } = true;
}

public class JournalEntry
{
    public int Id { get; set; }
    public string EntryNumber { get; set; } = string.Empty;
    public string JournalType { get; set; } = "manual";
    public int FiscalYear { get; set; }
    public int? PeriodId { get; set; }
    public DateOnly EntryDate { get; set; }
    public string? Description { get; set; }
    public string? ReferenceType { get; set; }
    public int? ReferenceId { get; set; }
    public bool IsPosted { get; set; }
    public int? ReversedEntryId { get; set; }
    /// <summary>سبب القيد اليدوي أو سبب الإلغاء — مطلوب في القيود اليدوية والقيود العكسية.</summary>
    public string? Reason { get; set; }
    /// <summary>الموافقة اللي حوّلت القيد اليدوي من مسودة لمرحّل.</summary>
    public int? ApprovedByUserId { get; set; }
    public DateTime? ApprovedAt { get; set; }
    /// <summary>سبب عكس القيد (لو القيد ده قيد عكسي).</summary>
    public string? ReversalReason { get; set; }
    public string? AttachmentPath { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? CreatedByUserId { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
    public ICollection<JournalLine> Lines { get; set; } = new List<JournalLine>();
}

public class JournalLine
{
    public int Id { get; set; }
    public int JournalEntryId { get; set; }
    public int AccountId { get; set; }
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }
    public int? CostCenterId { get; set; }
    public string? Description { get; set; }
    public JournalEntry? JournalEntry { get; set; }
}

public class CashBox
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string BoxType { get; set; } = "cash";
    public string AccountCode { get; set; } = string.Empty;
    public decimal Balance { get; set; }
    public string? Custodian { get; set; }
    /// <summary>الفرع اللي الخزنة بتتبعه (بند ١٨٣).</summary>
    public int? BranchId { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}

public class Voucher
{
    public int Id { get; set; }
    public string VoucherNumber { get; set; } = string.Empty;
    public string VoucherType { get; set; } = "receipt";
    public int CashBoxId { get; set; }
    public int? ToCashBoxId { get; set; }
    public string? PartyType { get; set; }
    public int? PartyId { get; set; }
    public decimal Amount { get; set; }
    public decimal WhtAmount { get; set; }
    public string? WhtCertNo { get; set; }
    /// <summary>عملة السند وسعر الصرف وقت الإنشاء (الأساس جنيه).</summary>
    public string CurrencyCode { get; set; } = CurrencyCodes.Base;
    public decimal FxRate { get; set; } = 1m;
    /// <summary>قيمة السند بالعملة الأساسية = Amount × FxRate.</summary>
    public decimal BaseAmount { get; set; }
    /// <summary>نسبة الخصم والإضافة المطبقة على المورد في السند.</summary>
    public decimal WhtRatePct { get; set; }
    public string PaymentMethod { get; set; } = "cash";
    public DateOnly VoucherDate { get; set; }
    public string? Notes { get; set; }
    /// <summary>posted أو cancelled — الإلغاء بقيد عكسي مش بمسح السند.</summary>
    public string Status { get; set; } = "posted";
    public int? JournalEntryId { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? CreatedByUserId { get; set; }
    public ICollection<VoucherAllocation> Allocations { get; set; } = new List<VoucherAllocation>();
}

public class VoucherAllocation
{
    public int Id { get; set; }
    public int VoucherId { get; set; }
    public string TargetType { get; set; } = "invoice";
    public int TargetId { get; set; }
    public decimal Amount { get; set; }
    public Voucher? Voucher { get; set; }
}

public class Cheque
{
    public int Id { get; set; }
    public string ChequeNumber { get; set; } = string.Empty;
    public string Direction { get; set; } = "in";
    public string? BankName { get; set; }
    public DateOnly DueDate { get; set; }
    public decimal Amount { get; set; }
    public string Status { get; set; } = "pending";
    public decimal BounceFee { get; set; }
    public string? BankAccountCode { get; set; }
    public int? JournalEntryId { get; set; }
    // بيانات سجل الشيكات: الطرف والخزينة اللي بيتحصل/بيتصرف منها والتاريخ.
    public string? PartyType { get; set; }
    public int? PartyId { get; set; }
    public int? CashBoxId { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? CreatedByUserId { get; set; }
}

public class SupplierBill
{
    public int Id { get; set; }
    public string BillNumber { get; set; } = string.Empty;
    public int SupplierId { get; set; }
    public DateOnly BillDate { get; set; }
    public DateOnly? DueDate { get; set; }
    public decimal Subtotal { get; set; }
    public decimal VatAmount { get; set; }
    public string VatTreatment { get; set; } = "standard";
    public decimal Total { get; set; }
    public decimal PaidAmount { get; set; }
    public string Status { get; set; } = "open";
    public string CurrencyCode { get; set; } = CurrencyCodes.Base;
    public decimal FxRate { get; set; } = 1m;
    public decimal Variance { get; set; }
    public decimal BaseTotal { get; set; }
    public int? JournalEntryId { get; set; }
    public DateTime CreatedAt { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}

public class FixedAsset
{
    public int Id { get; set; }
    public string AssetCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Category { get; set; }
    public decimal Cost { get; set; }
    public decimal ResidualValue { get; set; }
    public int UsefulLifeMonths { get; set; }
    public decimal AccumDepreciation { get; set; }
    public DateOnly PurchaseDate { get; set; }
    public string AssetAccountCode { get; set; } = string.Empty;
    public string AccumAccountCode { get; set; } = string.Empty;
    public string DeprExpenseAccountCode { get; set; } = string.Empty;
    public string Status { get; set; } = "active";
    public int? CostCenterId { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}

public class BankReconciliation
{
    public int Id { get; set; }
    public string BankAccountCode { get; set; } = string.Empty;
    public DateOnly StatementDate { get; set; }
    public decimal StatementClosing { get; set; }
    public decimal LedgerBalance { get; set; }
    public decimal Difference { get; set; }
    public string Status { get; set; } = "draft";
    public DateTime CreatedAt { get; set; }
    public int? CreatedByUserId { get; set; }
    public ICollection<BankStatementLine> Lines { get; set; } = new List<BankStatementLine>();
}

public class BankStatementLine
{
    public int Id { get; set; }
    public int ReconciliationId { get; set; }
    public DateOnly TxDate { get; set; }
    public string? Reference { get; set; }
    public string? Description { get; set; }
    public decimal Amount { get; set; }
    public int? MatchedJournalEntryId { get; set; }
    public bool IsCleared { get; set; }
    public string? MatchType { get; set; }
    public BankReconciliation? Reconciliation { get; set; }
}

public class Expense
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public DateOnly ExpenseDate { get; set; }
    public decimal Amount { get; set; }
    public string VatTreatment { get; set; } = "standard";
    public decimal VatAmount { get; set; }
    public int? CostCenterId { get; set; }
    public int? CashBoxId { get; set; }
    public string Status { get; set; } = "draft";
    public int? JournalEntryId { get; set; }
    public string? AttachmentPath { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? CreatedByUserId { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}

public class ExpensePayment
{
    public int Id { get; set; }
    public int ExpenseId { get; set; }
    public DateOnly PaymentDate { get; set; }
    public decimal Amount { get; set; }
    public string Method { get; set; } = "cash";
    public int? CashBoxId { get; set; }
}

public class LicenseRecord
{
    public int Id { get; set; }
    public string LicenseKey { get; set; } = string.Empty;
    public string? CustomerName { get; set; }
    public string MachineId { get; set; } = string.Empty;
    public DateTime IssuedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public string? Features { get; set; }
    public string Status { get; set; } = "active";
    /// <summary>
    /// المظروف الموقّع اللي الترخيص اتحمّل بيه (كود تفعيل أو ملف ترخيص).
    /// بيتحقق تاني عند كل قراءة عشان تعديل التاريخ في قاعدة البيانات لوحده مايفعّلش ترخيص.
    /// </summary>
    public string? SignedPayload { get; set; }
}
