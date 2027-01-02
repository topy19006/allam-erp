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
    /// <summary>حالة المتابعة: open / sent / accepted / rejected / expired.</summary>
    public string FollowUpStatus { get; set; } = "open";
    /// <summary>ميعاد المتابعة الجاي — تقرير «عروض محتاجة متابعة النهاردة» بيقرأ منه.</summary>
    public DateOnly? NextFollowUpDate { get; set; }
    /// <summary>سبب الرفض — أساس تحليل فقد المبيعات.</summary>
    public string? LostReason { get; set; }
    /// <summary>أمر التشغيل اللي اتولد من العرض — بيمنع التحويل مرتين.</summary>
    public int? ConvertedOrderId { get; set; }
    public DateTime? SentAt { get; set; }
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
    /// <summary>أمر السبليميشن اللي الفاتورة اتعملت منه — إيراد القسم لازم يوصل لفاتورة.</summary>
    public int? SublimationOrderId { get; set; }
    /// <summary>أمر DTF اللي الفاتورة اتعملت منه — نفس قاعدة السبليميشن: إيراد القسم لازم يوصل لفاتورة.</summary>
    public int? DtfOrderId { get; set; }
    public int? SourceQuoteId { get; set; }
    public DateOnly InvoiceDate { get; set; }
    public DateOnly? DueDate { get; set; }
    /// <summary>
    /// نوع الفاتورة اللي المستخدم بيختاره: ضريبية · عادية · معفاة (قيم <see cref="InvoiceKinds"/>).
    /// الافتراضي ضريبية، والنوع بيحدد عنوان الورق وهل الفاتورة تتبعت للفاتورة الإلكترونية ولا لأ.
    /// </summary>
    public string Kind { get; set; } = InvoiceKinds.Tax;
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
    /// <summary>عملة الفاتورة وسعر الصرف وقت الإصدار — القيود بتترحّل بالعملة الأساسية.</summary>
    public string CurrencyCode { get; set; } = CurrencyCodes.Base;
    public decimal FxRate { get; set; } = 1m;
    /// <summary>إجمالي الفاتورة بالعملة الأساسية = Total × FxRate.</summary>
    public decimal BaseTotal { get; set; }
    /// <summary>تكلفة البضاعة المباعة المرحّلة على الفاتورة (من WAC).</summary>
    public decimal CogsAmount { get; set; }
    public bool CogsPosted { get; set; }
    public int? CogsJournalEntryId { get; set; }
    public int? JournalEntryId { get; set; }
    /// <summary>الموافقة اللي سمحت بالخصم فوق حد الدور.</summary>
    public int? DiscountApprovalId { get; set; }
    /// <summary>الموافقة اللي سمحت بإصدار فاتورة فوق حد الائتمان.</summary>
    public int? CreditLimitApprovalId { get; set; }
    /// <summary>الموافقة اللي سمحت بالبيع لعميل موقوف/متأخر.</summary>
    public int? CreditHoldApprovalId { get; set; }
    /// <summary>عمولة المندوب.</summary>
    public bool CommissionPosted { get; set; }
    public DateTime? CommissionPaidAt { get; set; }
    /// <summary>طلب الموافقة اللي سمح بترحيل فاتورة فوق حد الاعتماد.</summary>
    public int? ApprovalRequestId { get; set; }
    /// <summary>سبب الاستثناء لو الفاتورة أقل من الحد الأدنى المسموح.</summary>
    public string? MinValueExceptionReason { get; set; }
    /// <summary>المندوب اللي جاب الفاتورة ونسبته وقيمة عمولته.</summary>
    public int? SalesRepId { get; set; }
    public decimal CommissionPct { get; set; }
    public decimal CommissionAmount { get; set; }
    public int InstallmentCount { get; set; }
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
    /// <summary>أمر الطباعة اللي السطر بيتنفّذ عليه (ربط الفاتورة بالشغل).</summary>
    public int? PrintingJobId { get; set; }
    /// <summary>أمر الإنتاج اللي السطر بيتنفّذ عليه.</summary>
    public int? ProductionOrderId { get; set; }
    /// <summary>كود الصنف كما هو مكتوب في مستند القديم (مرجع للتدقيق).</summary>
    public string? ItemCode { get; set; }
    /// <summary>وحدة السطر كما هي في مستند القديم.</summary>
    public string? Unit { get; set; }
    /// <summary>مصدر السطر في القديم (manual…).</summary>
    public string? Source { get; set; }
    /// <summary>الكمية اللي اتسلّمت فعلاً من السطر — ممنوع تتعدّى المتنفّذ.</summary>
    public decimal DeliveredQty { get; set; }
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
    /// <summary>مرجع التحصيل: رقم التحويل أو الشيك أو إيصال الماكينة.</summary>
    public string? Reference { get; set; }
    public string? Notes { get; set; }
    public int? ChequeId { get; set; }
    public int? JournalEntryId { get; set; }
    public int? VoucherId { get; set; }
    public string CurrencyCode { get; set; } = CurrencyCodes.Base;
    public decimal FxRate { get; set; } = 1m;
    /// <summary>قيمة التحصيل بالعملة الأساسية.</summary>
    public decimal BaseAmount { get; set; }
    /// <summary>فرق العملة المرحّل عند التحصيل (موجب = فرق لصالحنا).</summary>
    public decimal FxDifference { get; set; }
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
    /// <summary>المرتجع رجّع الكميات للمخزن بالقيد.</summary>
    public bool StockReturned { get; set; }
    public int? WarehouseId { get; set; }
    public DateTime CreatedAt { get; set; }
    public ICollection<CreditNoteLine> Lines { get; set; } = new List<CreditNoteLine>();
}

public class CreditNoteLine
{
    public int Id { get; set; }
    public int CreditNoteId { get; set; }
    public string? Description { get; set; }
    public decimal Amount { get; set; }
    /// <summary>الصنف الراجع للمخزن (اختياري: ممكن يكون مرتجع خدمة).</summary>
    public int? ItemId { get; set; }
    public decimal Qty { get; set; }
    public decimal UnitCost { get; set; }
    /// <summary>قرار الجودة: restock (يرجع مخزون) / scrap (تالف) / rework (إعادة تشغيل).</summary>
    public string ReturnAction { get; set; } = "restock";
    /// <summary>تكلفة التالف اللي اتحمّلت على حساب الهالك.</summary>
    public decimal ScrapCost { get; set; }
    /// <summary>أمر التشغيل اللي اتعمل لإعادة تشغيل الكمية.</summary>
    public int? ReworkOrderId { get; set; }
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
