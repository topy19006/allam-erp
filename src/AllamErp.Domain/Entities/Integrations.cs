namespace AllamErp.Domain.Entities;

/// <summary>
/// رسالة صادرة على أي قناة خارجية (واتساب أعمال، إيميل، SMS) — بنود ١٦٧ و١٨٦ و١٩١ و١٩٣.
/// كل محاولة إرسال بتتسجل هنا بحالتها، عشان يبقى فيه سجل إرسال وحالة تسليم.
/// </summary>
public class OutboundMessage
{
    public int Id { get; set; }
    /// <summary>whatsapp / email / sms</summary>
    public string Channel { get; set; } = "whatsapp";
    /// <summary>invoice / quote / statement / dunning / report / order-confirmation / alert</summary>
    public string Kind { get; set; } = "invoice";
    public string? TemplateKey { get; set; }
    public int? PartyId { get; set; }
    public string? PartyName { get; set; }
    public string Recipient { get; set; } = string.Empty;
    public string? Subject { get; set; }
    public string Body { get; set; } = string.Empty;
    public string? AttachmentPath { get; set; }
    /// <summary>queued / sent / failed / needs-config</summary>
    public string Status { get; set; } = "queued";
    public string? ProviderMessageId { get; set; }
    public string? Error { get; set; }
    public string? RelatedType { get; set; }
    public int? RelatedId { get; set; }
    public int Attempts { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? SentAt { get; set; }
    public int? CreatedByUserId { get; set; }
}

/// <summary>فاتورة إلكترونية (ETA) — بند ١٨٥: مستند مولّد ومحاولة إرسال مسجّلة.</summary>
public class EtaSubmission
{
    public int Id { get; set; }
    public int InvoiceId { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    /// <summary>الـUUID الداخلي اللي بيتولد مع المستند ويفضل ثابت.</summary>
    public string Uuid { get; set; } = string.Empty;
    public string Format { get; set; } = "json";
    public string? DocumentPath { get; set; }
    public decimal Total { get; set; }
    /// <summary>draft / ready / submitted / failed / needs-certificate</summary>
    public string Status { get; set; } = "draft";
    public string? Error { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public int? CreatedByUserId { get; set; }
}

/// <summary>مفتاح واجهة برمجية محلية — بند ١٩٤. المخزّن هو الهاش، والمفتاح نفسه بيتعرض مرة واحدة.</summary>
public class ApiKeyRecord
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Prefix { get; set; } = string.Empty;
    public string KeyHash { get; set; } = string.Empty;
    /// <summary>read / write</summary>
    public string Scope { get; set; } = "read";
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime? LastUsedAt { get; set; }
    public int? CreatedByUserId { get; set; }
}

/// <summary>«تقريري المفضل» لكل مستخدم — بند ١٧٠.</summary>
public class FavoriteReport
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string ReportKey { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>تسليم تقرير مجدول على قناة خارجية — بند ١٦٧: الجدول وسجل آخر إرسال.</summary>
public class ReportDelivery
{
    public int Id { get; set; }
    public string ReportKey { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    /// <summary>daily / weekly / monthly</summary>
    public string Frequency { get; set; } = "monthly";
    /// <summary>whatsapp / email / folder</summary>
    public string Channel { get; set; } = "email";
    public string Recipient { get; set; } = string.Empty;
    /// <summary>pdf / xlsx</summary>
    public string Format { get; set; } = "pdf";
    public bool IsActive { get; set; } = true;
    public DateTime NextRunAt { get; set; }
    public DateTime? LastRunAt { get; set; }
    /// <summary>ok / failed / needs-config</summary>
    public string? LastStatus { get; set; }
    public string? LastError { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? CreatedByUserId { get; set; }
}

/// <summary>عمولة قناة تحصيل (محفظة/إنستاباي/فيزا) — بند ١٩٠.</summary>
public class PaymentChannel
{
    public int Id { get; set; }
    /// <summary>الكود اللي بيتكتب في طريقة الدفع: cash / visa / instapay / wallet / cheque / bank</summary>
    public string Code { get; set; } = "cash";
    public string NameAr { get; set; } = string.Empty;
    public decimal CommissionPct { get; set; }
    public decimal FixedFee { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
}
