namespace AllamErp.Application.Abstractions;

/// <summary>
/// حالة مستند الفاتورة الإلكترونية عند منظومة مصلحة الضرائب المصرية (ETA).
/// الحالات دي هي اللي بتتحفظ في قاعدة البيانات وبتظهر للمستخدم.
/// </summary>
public enum EtaDocumentStatus
{
    /// <summary>محفوظ محليًا ولسه ما اترفعش، أو الاستجابة مش واضحة.</summary>
    Pending = 0,

    /// <summary>ETA استلمت المستند والتحقق لسه شغال (submitted).</summary>
    Submitted = 1,

    /// <summary>التحقق نجح والمستند مقبول (valid).</summary>
    Accepted = 2,

    /// <summary>مرفوض أو ملغي (rejected / cancelled).</summary>
    Rejected = 3,

    /// <summary>فشل التحقق (invalid) أو رفض هيكلي وقت الإرسال.</summary>
    Invalid = 4
}

/// <summary>النص اللي بيتحفظ في قاعدة البيانات لكل حالة — ثابت عشان التقارير والاستعلامات.</summary>
public static class EtaDocumentStatusText
{
    public static string ToStorage(this EtaDocumentStatus status) => status switch
    {
        EtaDocumentStatus.Submitted => "submitted",
        EtaDocumentStatus.Accepted => "accepted",
        EtaDocumentStatus.Rejected => "rejected",
        EtaDocumentStatus.Invalid => "invalid",
        _ => "pending"
    };

    public static EtaDocumentStatus ParseStorage(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "submitted" => EtaDocumentStatus.Submitted,
        "accepted" => EtaDocumentStatus.Accepted,
        "rejected" => EtaDocumentStatus.Rejected,
        "invalid" => EtaDocumentStatus.Invalid,
        _ => EtaDocumentStatus.Pending
    };
}

/// <summary>
/// مستند واحد جاهز للإرسال: الرقم الداخلي بتاعنا + نص المستند نفسه.
/// تجهيز الـJSON (بيانات الفاتورة والتوقيع) مسؤولية تنفيذ <see cref="IEtaPayloadSource"/>،
/// والعميل هنا بيلفّه في مظروف الإرسال ويرسله زي ما هو — مش بيقرأ ولا بيعدّل محتواه.
/// </summary>
public sealed record EtaDocumentPayload(string InternalId, string Json)
{
    /// <summary>application/json أو application/xml — كل مستندات الإرسال الواحد لازم تكون نفس الصيغة.</summary>
    public string ContentType { get; init; } = "application/json";
}

/// <summary>مصدر مستند الفاتورة الإلكترونية — بيتنفذ عند وكيل الـpayload، مش عند عميل الـAPI.</summary>
public interface IEtaPayloadSource
{
    /// <summary>بيرجع المستند الجاهز للرقم الداخلي، أو null لو الفاتورة مش موجودة.</summary>
    Task<EtaDocumentPayload?> GetAsync(string internalId, CancellationToken cancellationToken = default);
}

/// <summary>خطأ تحقق واحد رجع من ETA.</summary>
public sealed record EtaValidationError(string? Code, string? Message, string? Target);

/// <summary>نتيجة مستند واحد داخل إرسال.</summary>
public sealed record EtaDocumentOutcome(
    string InternalId,
    EtaDocumentStatus Status,
    string? DocumentUuid,
    string? LongId,
    string? ErrorCode,
    string? ErrorMessage);

/// <summary>نتيجة إرسال واحد (مظروف ممكن يحتوي أكتر من مستند).</summary>
public sealed record EtaSubmitResult(
    int HttpStatusCode,
    string? SubmissionUuid,
    IReadOnlyList<EtaDocumentOutcome> Documents,
    int Attempts,
    bool Retryable,
    int? RetryAfterSeconds,
    string? ErrorCode,
    string? ErrorMessage,
    string? CorrelationId)
{
    public bool Ok => HttpStatusCode is >= 200 and < 300;

    public EtaDocumentOutcome? Document(string internalId) =>
        Documents.FirstOrDefault(d => string.Equals(d.InternalId, internalId, StringComparison.Ordinal));
}

/// <summary>نتيجة استعلام حالة مستند واحد (Get Document Details).</summary>
public sealed record EtaDocumentStatusResult(
    int HttpStatusCode,
    EtaDocumentStatus Status,
    string? RawStatus,
    string? SubmissionUuid,
    string? DocumentUuid,
    string? LongId,
    IReadOnlyList<EtaValidationError> ValidationErrors,
    string? ErrorCode,
    string? ErrorMessage,
    string? CorrelationId)
{
    public bool Ok => HttpStatusCode is >= 200 and < 300;

    /// <summary>أخطاء التحقق في سطر واحد — ده اللي بيتحفظ في رسالة الخطأ.</summary>
    public string? ValidationSummary => ValidationErrors.Count == 0
        ? null
        : string.Join(" | ", ValidationErrors.Select(e =>
            string.Join(": ", new[] { e.Code, e.Message }.Where(s => !string.IsNullOrWhiteSpace(s)))));
}

/// <summary>نتيجة استعلام حالة إرسال كامل (Get Submission) — مفيدة لمتابعة دفعة اترفعت مع بعض.</summary>
public sealed record EtaSubmissionStatusResult(
    int HttpStatusCode,
    string? SubmissionUuid,
    string? OverallStatus,
    int DocumentCount,
    IReadOnlyList<EtaDocumentOutcome> Documents,
    string? ErrorCode,
    string? ErrorMessage,
    string? CorrelationId)
{
    public bool Ok => HttpStatusCode is >= 200 and < 300;
}

/// <summary>عميل واجهة ETA — المصادقة والإرسال والاستعلام بس، من غير أي تجهيز لبيانات الفاتورة.</summary>
public interface IEtaApiClient
{
    /// <summary>يرفع مستند أو أكتر في إرسال واحد. ما بيرفعش استثناء لأخطاء الشبكة أو ردود ETA.</summary>
    Task<EtaSubmitResult> SubmitAsync(IReadOnlyList<EtaDocumentPayload> documents,
        CancellationToken cancellationToken = default);

    /// <summary>حالة مستند بالـUUID اللي ETA أدّته وقت الإرسال.</summary>
    Task<EtaDocumentStatusResult> GetDocumentStatusAsync(string documentUuid,
        CancellationToken cancellationToken = default);

    /// <summary>حالة إرسال كامل بالـsubmission UUID.</summary>
    Task<EtaSubmissionStatusResult> GetSubmissionStatusAsync(string submissionUuid,
        CancellationToken cancellationToken = default);
}
