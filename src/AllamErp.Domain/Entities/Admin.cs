namespace AllamErp.Domain.Entities;

/// <summary>كلمات السر القديمة — لمنع إعادة استخدام آخر كذا كلمة سر.</summary>
public class PasswordHistory
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string PasswordHash { get; set; } = string.Empty;
    public DateTime ChangedAt { get; set; }
}

/// <summary>كل محاولة دخول (ناجحة أو فاشلة) — تقرير المحاولات والقفل بيقرأ من هنا.</summary>
public class LoginAttempt
{
    public long Id { get; set; }
    public string UserName { get; set; } = string.Empty;
    public DateTime At { get; set; }
    public bool Success { get; set; }
    /// <summary>الطريقة: password أو pin.</summary>
    public string Method { get; set; } = "password";
    public string? Reason { get; set; }
    public string? MachineName { get; set; }
}

/// <summary>طلب موافقة مدير على عملية حساسة (حذف، خصم، إقفال، استعادة).</summary>
public class ApprovalRequest
{
    public int Id { get; set; }
    public string ActionKey { get; set; } = string.Empty;
    public string EntityName { get; set; } = string.Empty;
    public string? EntityId { get; set; }
    public string? PayloadJson { get; set; }
    public string Status { get; set; } = "pending";
    public string? Note { get; set; }
    public int? RequestedByUserId { get; set; }
    public DateTime RequestedAt { get; set; }
    public int? DecidedByUserId { get; set; }
    public DateTime? DecidedAt { get; set; }
}

/// <summary>بادئة ورقم بداية لكل نوع مستند (فاتورة، أمر طباعة، سند...).</summary>
public class DocumentNumberRule
{
    public int Id { get; set; }
    public string DocType { get; set; } = string.Empty;
    public string Prefix { get; set; } = string.Empty;
    public int StartNumber { get; set; } = 1;
    public int Padding { get; set; } = 4;
    public bool ResetYearly { get; set; } = true;
    public bool IsActive { get; set; } = true;
}

/// <summary>قالب طباعة لكل مستند: الشعار والهيدر والفوتر والتوقيعات.</summary>
public class PrintTemplate
{
    public int Id { get; set; }
    public string DocType { get; set; } = string.Empty;
    public string? Title { get; set; }
    public string? HeaderLine { get; set; }
    public string? FooterLine { get; set; }
    public string? LogoPath { get; set; }
    public string? Signature1 { get; set; }
    public string? Signature2 { get; set; }
    public string? Signature3 { get; set; }
    public bool ShowLogo { get; set; } = true;
    public bool ShowSignatures { get; set; } = true;
    public DateTime UpdatedAt { get; set; }
    public int? UpdatedByUserId { get; set; }
}

/// <summary>طرق الدفع المعرفة (كاش، تحويل، محفظة، شيك) وخزنة افتراضية لكل طريقة.</summary>
public class PaymentMethod
{
    public int Id { get; set; }
    public string NameAr { get; set; } = string.Empty;
    public string Kind { get; set; } = "cash";
    public int? DefaultCashBoxId { get; set; }
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
}

/// <summary>نسبة ضريبية قابلة للتعريف؛ المعفاة نسبة صفر بتظهر كبيان إعفاء على الفاتورة.</summary>
public class TaxRate
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal RatePct { get; set; }
    public bool IsDefault { get; set; }
    public bool IsExempt { get; set; }
    /// <summary>all أو customer أو supplier.</summary>
    public string AppliesTo { get; set; } = "all";
    public bool IsActive { get; set; } = true;
}

/// <summary>الملف الضريبي للطرف: النوع اللي بيحدد البيان الضريبي على الفاتورة.</summary>
public class PartyTaxProfile
{
    public int Id { get; set; }
    public string PartyType { get; set; } = "customer";
    public int PartyId { get; set; }
    /// <summary>standard أو exempt أو zero.</summary>
    public string TaxType { get; set; } = "standard";
    public string? TaxNo { get; set; }
}

/// <summary>سجل الأخطاء الداخلي — بيتصدّر ملف يتبعت للمطور.</summary>
public class AppErrorLog
{
    public long Id { get; set; }
    public DateTime At { get; set; }
    public string? Screen { get; set; }
    public string Message { get; set; } = string.Empty;
    public string? Detail { get; set; }
    public string? UserName { get; set; }
    public string? MachineName { get; set; }
}

/// <summary>سجل عمليات الاستيراد من Excel — عشان يتعرف كل صف جه من فين.</summary>
public class ImportBatch
{
    public int Id { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public int RowCount { get; set; }
    public int CreatedCount { get; set; }
    public int ErrorCount { get; set; }
    public string? Status { get; set; }
    public DateTime At { get; set; }
    public int? UserId { get; set; }
}
