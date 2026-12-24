namespace AllamErp.Domain.Entities;

/// <summary>
/// متابعة إرسال مستند الفاتورة الإلكترونية (ETA): الـUUID اللي ETA أدّته، والـsubmission،
/// والحالة، ورسالة الخطأ زي ما جت من المنظومة، وعدد المحاولات.
/// جدول منفصل عن <see cref="EtaSubmission"/> (اللي بيسجّل المستند المولّد) عشان ده سجل الـAPI نفسه.
/// </summary>
public class EtaApiSubmission
{
    public int Id { get; set; }

    /// <summary>الرقم الداخلي للفاتورة عندنا (internalID) — مفتاح المطابقة مع رد ETA.</summary>
    public string InternalId { get; set; } = string.Empty;

    /// <summary>الفاتورة المرتبطة لو معروفة.</summary>
    public int? InvoiceId { get; set; }

    /// <summary>preprod / production — نفس المستند ممكن يترفع في البيئتين، فالسجل لكل بيئة.</summary>
    public string Environment { get; set; } = "preprod";

    /// <summary>pending / submitted / accepted / rejected / invalid (EtaDocumentStatus في طبقة Application).</summary>
    public string Status { get; set; } = "pending";

    /// <summary>الحالة الخام زي ما ETA كتبتها (valid / invalid / rejected / cancelled ...).</summary>
    public string? RawStatus { get; set; }

    /// <summary>UUID الإرسال اللي المستند كان جزء منه.</summary>
    public string? SubmissionUuid { get; set; }

    /// <summary>UUID المستند عند ETA.</summary>
    public string? DocumentUuid { get; set; }

    /// <summary>الـlongId اللي بيتطبع على الفاتورة ويستخدم للاستعلام المجهول.</summary>
    public string? LongId { get; set; }

    /// <summary>كود الخطأ زي ما جت من المنظومة.</summary>
    public string? ErrorCode { get; set; }

    /// <summary>رسالة الخطأ كما جت من المنظومة (عربي أو إنجليزي حسب Accept-Language).</summary>
    public string? ErrorMessage { get; set; }

    /// <summary>عدد محاولات الإرسال الفعلية (بعد إعادة المحاولة).</summary>
    public int Attempts { get; set; }

    /// <summary>آخر كود HTTP رجع من ETA.</summary>
    public int LastHttpStatusCode { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    /// <summary>وقت ما ETA استلمت المستند أول مرة.</summary>
    public DateTime? SubmittedAt { get; set; }

    /// <summary>آخر مرة سألنا ETA عن الحالة.</summary>
    public DateTime? LastCheckedAt { get; set; }
}
