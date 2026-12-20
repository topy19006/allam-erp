namespace AllamErp.Domain.Entities;

public class Quote
{
    public int Id { get; set; }
    public string QuoteNumber { get; set; } = string.Empty;
    public int CustomerId { get; set; }
    public DateOnly QuoteDate { get; set; }
    public DateOnly? ValidUntil { get; set; }
    public string Status { get; set; } = "draft";
    public decimal Subtotal { get; set; }
    public string DiscountKind { get; set; } = "none";
    public decimal DiscountValue { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal AdditionAmount { get; set; }
    public string? AdditionNote { get; set; }
    public decimal VatAmount { get; set; }
    public decimal VatRatePct { get; set; }
    public decimal Total { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? CreatedByUserId { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
    public ICollection<QuoteLine> Lines { get; set; } = new List<QuoteLine>();
}

public class QuoteLine
{
    public int Id { get; set; }
    public int QuoteId { get; set; }
    public int LineNo { get; set; }
    public int? ItemId { get; set; }
    public string? Description { get; set; }
    public decimal Qty { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Discount { get; set; }
    public decimal Net { get; set; }
    public decimal VatRatePct { get; set; }
    public decimal Vat { get; set; }
    public decimal Total { get; set; }
    public Quote? Quote { get; set; }
}

public class Invoice
{
    public int Id { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public int CustomerId { get; set; }
    public int? ProductionOrderId { get; set; }
    public int? PrintingJobId { get; set; }
    public int? SourceQuoteId { get; set; }
    public DateOnly InvoiceDate { get; set; }
    public DateOnly? DueDate { get; set; }
    public string Status { get; set; } = "draft";
    public decimal Subtotal { get; set; }
    public string DiscountKind { get; set; } = "none";
    public decimal DiscountValue { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal AdditionAmount { get; set; }
    public string? AdditionNote { get; set; }
    public decimal VatAmount { get; set; }
    public decimal VatRatePct { get; set; }
    public decimal Total { get; set; }
    public decimal PaidAmount { get; set; }
    public int? JournalEntryId { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? CreatedByUserId { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
    public ICollection<InvoiceLine> Lines { get; set; } = new List<InvoiceLine>();
    public ICollection<InvoicePayment> Payments { get; set; } = new List<InvoicePayment>();
}

public class InvoiceLine
{
    public int Id { get; set; }
    public int InvoiceId { get; set; }
    public int LineNo { get; set; }
    public int? ItemId { get; set; }
    public string? Description { get; set; }
    public decimal Qty { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Discount { get; set; }
    public decimal Net { get; set; }
    public decimal VatRatePct { get; set; }
    public decimal Vat { get; set; }
    public decimal Total { get; set; }
    public Invoice? Invoice { get; set; }
}

public class InvoicePayment
{
    public int Id { get; set; }
    public int InvoiceId { get; set; }
    public DateOnly PaymentDate { get; set; }
    public decimal Amount { get; set; }
    public string Method { get; set; } = "cash";
    public int? CashBoxId { get; set; }
    public int? ChequeId { get; set; }
    public int? JournalEntryId { get; set; }
    public int? VoucherId { get; set; }
    public Invoice? Invoice { get; set; }
}

public class CreditNote
{
    public int Id { get; set; }
    public string NoteNumber { get; set; } = string.Empty;
    public int InvoiceId { get; set; }
    public int CustomerId { get; set; }
    public DateOnly IssueDate { get; set; }
    public string? Reason { get; set; }
    public decimal Subtotal { get; set; }
    public decimal VatAmount { get; set; }
    public decimal Total { get; set; }
    public string Status { get; set; } = "issued";
    public int? JournalEntryId { get; set; }
    public DateTime CreatedAt { get; set; }
    public ICollection<CreditNoteLine> Lines { get; set; } = new List<CreditNoteLine>();
}

public class CreditNoteLine
{
    public int Id { get; set; }
    public int CreditNoteId { get; set; }
    public string? Description { get; set; }
    public decimal Amount { get; set; }
    public CreditNote? CreditNote { get; set; }
}

public static class InvoiceStatus
{
    public const string Draft = "draft";
    public const string Issued = "issued";
    public const string PartiallyPaid = "partially_paid";
    public const string Paid = "paid";
    public const string Cancelled = "cancelled";
}
