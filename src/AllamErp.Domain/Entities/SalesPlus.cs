namespace AllamErp.Domain.Entities;

/// <summary>قسط من فاتورة آجلة: تاريخ استحقاق ومبلغ وحالة سداد.</summary>
public class InvoiceInstallment
{
    public int Id { get; set; }
    public int InvoiceId { get; set; }
    public int Seq { get; set; }
    public DateOnly DueDate { get; set; }
    public decimal Amount { get; set; }
    public decimal PaidAmount { get; set; }
    /// <summary>due / paid.</summary>
    public string Status { get; set; } = "due";
    public DateTime CreatedAt { get; set; }
    public Invoice? Invoice { get; set; }
}

/// <summary>مندوب بيع: نسبته الافتراضية من صافي الفاتورة بعد الخصم.</summary>
public class SalesRepresentative
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public decimal CommissionPct { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// تحصيل ميداني: المندوب قبض من العميل في الشارع، والفلوس في عهدته لحد ما يورّدها للخزنة.
/// </summary>
public class FieldCollection
{
    public int Id { get; set; }
    public string ReceiptNumber { get; set; } = string.Empty;
    public int SalesRepId { get; set; }
    public int CustomerId { get; set; }
    public DateOnly CollectionDate { get; set; }
    public decimal Amount { get; set; }
    public string Method { get; set; } = "cash";
    public string? Reference { get; set; }
    public int? InvoiceId { get; set; }
    /// <summary>collected / deposited / cancelled.</summary>
    public string Status { get; set; } = "collected";
    public int? CashBoxId { get; set; }
    public DateTime? DepositedAt { get; set; }
    public int? JournalEntryId { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? CreatedByUserId { get; set; }
}
