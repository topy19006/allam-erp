namespace AllamErp.Domain.Entities;

/// <summary>
/// حالات مستند الفاتورة الإلكترونية عند مصلحة الضرائب المصرية (ETA).
/// القيم مطابقة لمسميات ETA نفسها في واجهة تفاصيل المستند: submitted / valid / invalid / rejected / cancelled،
/// وباقي القيم داخلية للبرنامج (مستند لسه ما اتبناش، أو فشل قبل ما يوصل).
/// </summary>
public static class EtaDocumentStatus
{
    /// <summary>
    /// المستند اتبنى بس **من غير توقيع** لأن شهادة eSeal مش مسجلة بعد.
    /// الملف بيتحفظ زي ما هو عشان الشغل ما يقفش، والحالة بتفضل مسودة لحد ما الشهادة تتسجل ويتوقّع تاني.
    /// </summary>
    public const string Draft = "draft";

    /// <summary>الفاتورة اتبنى مستندها واتوقّع، ومستنية الرفع.</summary>
    public const string Prepared = "prepared";

    /// <summary>ETA قبلت المستند وبدأت تفحصه (202 + submissionUUID).</summary>
    public const string Submitted = "submitted";

    /// <summary>ETA خلصت الفحص والمستند سليم.</summary>
    public const string Valid = "valid";

    /// <summary>ETA رفضت المستند بعد الفحص — الأسباب في ValidationErrors.</summary>
    public const string Invalid = "invalid";

    /// <summary>المستلم رفض الفاتورة.</summary>
    public const string Rejected = "rejected";

    /// <summary>الفاتورة اتلغت (طلب إلغاء مقبول).</summary>
    public const string Cancelled = "cancelled";

    /// <summary>محاولة الرفع فشلت (شبكة، توكن، رفض شكلي قبل القبول). ينفع نعيد المحاولة.</summary>
    public const string Failed = "failed";

    /// <summary>الاسم العربي اللي بيتعرض على الشاشة.</summary>
    public static string Label(string status) => status switch
    {
        Draft => "مسودة — محتاجة شهادة eSeal",
        Prepared => "جاهزة للإرسال",
        Submitted => "اترفعت — تحت الفحص",
        Valid => "سليمة ومقبولة",
        Invalid => "مرفوضة من الضريبة",
        Rejected => "مرفوضة من العميل",
        Cancelled => "ملغاة",
        Failed => "فشل الإرسال",
        _ => "لسه ما اتبعتتش"
    };

    /// <summary>لون الحالة على الشاشة: good / warning / danger / neutral.</summary>
    public static string Tone(string status) => status switch
    {
        Valid => "good",
        Draft or Submitted or Prepared => "warning",
        Invalid or Rejected or Failed => "danger",
        _ => "neutral"
    };

    /// <summary>المستند خلص خلاص — مفيش حاجة مستنية.</summary>
    public static bool IsFinal(string status) => status is Valid or Invalid or Rejected or Cancelled;

    /// <summary>المستند مسودة من غير توقيع — مينفعش يترفع قبل ما يتوقّع.</summary>
    public static bool NeedsSignature(string? status) =>
        string.Equals(status, Draft, StringComparison.OrdinalIgnoreCase);
}

/// <summary>بيئات ETA: الاختبار (pre-production) والإنتاج.</summary>
public static class EtaEnvironments
{
    public const string PreProduction = "preprod";
    public const string Production = "production";

    public static bool IsProduction(string? environment) =>
        string.Equals(environment, Production, StringComparison.OrdinalIgnoreCase);

    public static string Label(string? environment) =>
        IsProduction(environment) ? "الإنتاج (بيانات حقيقية)" : "الاختبار (Pre-production)";
}

/// <summary>
/// مستند فاتورة إلكترونية واحد مربوط بفاتورة البرنامج.
/// السجل بيتعمل مرة واحدة لكل فاتورة، والـUUID اللي ETA بتديه بيتحفظ هنا عشان المتابعة والإلغاء لاحقًا.
/// </summary>
public class EtaDocumentRecord
{
    public int Id { get; set; }

    /// <summary>الفاتورة في البرنامج (Invoice.Id).</summary>
    public int InvoiceId { get; set; }

    /// <summary>
    /// الإشعار الدائن اللي المستند بيخصه (CreditNote.Id) — فاضي لمستندات الفواتير.
    /// مستند الفاتورة ومستند الإشعار على نفس الفاتورة ليهم سجلين منفصلين.
    /// </summary>
    public int? CreditNoteId { get; set; }

    /// <summary>رقم الفاتورة الداخلي اللي بيتبعت في internalId — اللي ETA بترجّعه عشان نربط الرد بالفاتورة.</summary>
    public string InternalId { get; set; } = string.Empty;

    /// <summary>نوع المستند عند ETA: i للفاتورة.</summary>
    public string DocumentType { get; set; } = "i";

    public string DocumentTypeVersion { get; set; } = "1.0";

    /// <summary>preprod / production — المستند بيتسجل على البيئة اللي اترفع عليها.</summary>
    public string Environment { get; set; } = EtaEnvironments.PreProduction;

    /// <summary>الـUUID اللي ETA بتديه للمستند (٢٦ حرف) بعد القبول.</summary>
    public string? Uuid { get; set; }

    /// <summary>الرقم الطويل اللي بيتطبع على الفاتورة (longId).</summary>
    public string? LongId { get; set; }

    /// <summary>رقم الإرسال (submissionUUID) اللي بيرجّع من رفع المستند.</summary>
    public string? SubmissionId { get; set; }

    /// <summary>حالة المستند — قيم <see cref="EtaDocumentStatus"/>.</summary>
    public string Status { get; set; } = EtaDocumentStatus.Prepared;

    /// <summary>تفصيل الحالة: أسباب الرفض أو رسالة ETA الأخيرة (مختصرة).</summary>
    public string? StatusDetail { get; set; }

    /// <summary>إجمالي المستند وقت التوقيع — للتحقق إن اللي اترفع هو اللي اتطبع.</summary>
    public decimal TotalAmount { get; set; }

    /// <summary>SHA-256 للنسخة القانونية (canonical) اللي اتوقّعت — إثبات إن المستند ماتغيرش بعد التوقيع.</summary>
    public string? CanonicalHash { get; set; }

    /// <summary>مسار ملف المستند الموقّع (JSON) اللي اترفع بالظبط — إعادة الإرسال بتستخدمه زي ما هو.</summary>
    public string? DocumentPath { get; set; }

    /// <summary>وقت إصدار الفاتورة اللي دخل في المستند (UTC).</summary>
    public DateTime IssuedAt { get; set; }

    public DateTime? SignedAt { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public DateTime? StatusCheckedAt { get; set; }

    /// <summary>عدد محاولات الرفع.</summary>
    public int Attempts { get; set; }

    /// <summary>آخر خطأ (شبكة/توكن/رفض شكلي) — ٢٥٠ حرف.</summary>
    public string? LastError { get; set; }

    public DateTime CreatedAt { get; set; }
    public int? CreatedByUserId { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}

/// <summary>
/// سجل محاولة واحدة مع ETA (توكن، رفع، متابعة حالة). كل محاولة بتتسجل بكود الرد ونص الرد،
/// عشان لو الضريبة رفضت حد يعرف السبب الحقيقي من غير ما يعيد التجربة.
/// </summary>
public class EtaSubmissionAttempt
{
    public int Id { get; set; }
    public int EtaDocumentRecordId { get; set; }

    /// <summary>token / submit / submission / details.</summary>
    public string Kind { get; set; } = "submit";

    /// <summary>كود HTTP اللي رجع (0 لو مفيش رد أصلاً).</summary>
    public int HttpStatus { get; set; }

    public bool Ok { get; set; }

    /// <summary>وقت المحاولة (UTC) ومدتها بالمللي ثانية.</summary>
    public DateTime StartedAt { get; set; }
    public int DurationMs { get; set; }

    /// <summary>ملخص رد ETA (مختصر) — أقصى ٥٠٠ حرف.</summary>
    public string? Notes { get; set; }

    public int? CreatedByUserId { get; set; }
}

/// <summary>
/// كود الصنف عند ETA. كل صنف في البرنامج لازم يقابله كود GS1 أو EGS + وحدة القياس + نوع الضريبة،
/// وإلا الفاتورة بتترفض من فاحص الأكواد. اللي مالوش صف هنا بياخد الافتراضي من الإعدادات.
/// </summary>
public class EtaItemCode
{
    public int Id { get; set; }
    public int ItemId { get; set; }

    /// <summary>GS1 أو EGS.</summary>
    public string ItemType { get; set; } = "EGS";

    /// <summary>الكود المسجّل عند ETA.</summary>
    public string ItemCode { get; set; } = string.Empty;

    /// <summary>كود وحدة القياس من جدول ETA (EA، KGM، …).</summary>
    public string UnitType { get; set; } = "EA";

    /// <summary>نوع فرعي للضريبة (V009 للسلع العامة، V003 معفاة، V004 غير خاضعة…).</summary>
    public string TaxSubType { get; set; } = "V009";

    public DateTime UpdatedAt { get; set; }
    public int? UpdatedByUserId { get; set; }
}
