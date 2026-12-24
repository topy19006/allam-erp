namespace AllamErp.Application.Abstractions;

/// <summary>
/// حالات الفاتورة الإلكترونية (ETA) زي ما بتتخزن — نفس القيم اللي في سجل الإرسال،
/// زائد «لم تُرسل» للفواتير اللي لسه ما اتلمستش.
/// </summary>
public static class EtaStatus
{
    public const string NotSent = "not-sent";
    public const string Draft = "draft";
    public const string Ready = "ready";
    public const string Submitted = "submitted";
    public const string Failed = "failed";
    public const string NeedsCertificate = "needs-certificate";
}

/// <summary>حالة الفاتورة الإلكترونية لفاتورة واحدة — كل اللي الشاشة محتاجاه عن الفاتورة دي.</summary>
public sealed record EtaInvoiceStatus(int InvoiceId, string InvoiceNumber, string Status, string Uuid,
    DateTime? SentAt, string? Error, string? DocumentPath, decimal Total);

/// <summary>محاولة واحدة في سجل المحاولات (تصدير أو إرسال).</summary>
public sealed record EtaAttempt(int InvoiceId, string InvoiceNumber, DateTime When, string Operation,
    string Status, string? Error, string? Uuid);

/// <summary>
/// إعدادات الفاتورة الإلكترونية زي ما الشاشة بتعرضها وبتتحفظ — أربع خانات وبس:
/// رقم التسجيل الضريبي، بيئة التشغيل، مرجع الشهادة، ومفتاح التوقيع.
/// </summary>
public sealed record EtaSettings(bool Enabled, string TaxRegistrationNumber, string Environment,
    string CertificateReference, string SigningKey)
{
    public const string PreProduction = "preprod";
    public const string Production = "production";

    public bool IsProduction => string.Equals(Environment, Production, StringComparison.OrdinalIgnoreCase);

    public static EtaSettings Empty => new(false, string.Empty, PreProduction, string.Empty, string.Empty);
}

/// <summary>جاهزية الإرسال: لو مش جاهز، الرسالة بتقول الناقص بالعربي.</summary>
public sealed record EtaReadiness(bool IsReady, string Missing);

/// <summary>نتيجة محاولة إرسال واحدة.</summary>
public sealed record EtaSendResult(bool Ok, string Status, string Message, string? Uuid);

/// <summary>
/// الواجهة اللي شاشات الفاتورة الإلكترونية بتتكلم معاها. الشاشات معندهاش أي علم بالشهادة
/// ولا بالتوقيع ولا بالرفع — كل ده جوه التنفيذ، والواجهة هي الحد الفاصل.
/// </summary>
public interface IEtaInvoicingService
{
    Task<EtaSettings> GetSettingsAsync(CancellationToken cancellationToken = default);

    Task SaveSettingsAsync(EtaSettings settings, CancellationToken cancellationToken = default);

    Task<EtaReadiness> GetReadinessAsync(CancellationToken cancellationToken = default);

    /// <summary>حالة مجموعة فواتير مرة واحدة — الشاشة بتعرض الجدول كله من غير استعلام لكل صف.</summary>
    Task<IReadOnlyDictionary<int, EtaInvoiceStatus>> GetStatusesAsync(IReadOnlyCollection<int> invoiceIds,
        CancellationToken cancellationToken = default);

    /// <summary>سجل المحاولات، الأحدث الأول.</summary>
    Task<IReadOnlyList<EtaAttempt>> GetAttemptsAsync(int take = 200, CancellationToken cancellationToken = default);

    /// <summary>إعادة إرسال فاتورة واحدة.</summary>
    Task<EtaSendResult> ResendAsync(int invoiceId, CancellationToken cancellationToken = default);
}
