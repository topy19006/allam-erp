using AllamErp.Shared;

namespace AllamErp.Application.Abstractions;

/// <summary>
/// حالة السيريال زي ما السيرفر شافها في آخر فحص.
/// </summary>
public enum CloudLicenseStatus
{
    /// <summary>ساري — ومعه مظروف ترخيص جديد (بيمدّد الأوفلاين).</summary>
    Active,

    /// <summary>المالك ألغى السيريال: البرنامج بيقف عن الكتابة من غير مهلة.</summary>
    Revoked,

    /// <summary>موقوف مؤقتًا (مشكلة دفع): مهلة سماح قصيرة قبل المنع.</summary>
    Suspended,

    /// <summary>انتهت صلاحيته.</summary>
    Expired,

    /// <summary>السيرفر رد بحاجة مش مفهومة — منلمسش الترخيص المحلي.</summary>
    Unknown
}

/// <summary>رد السيرفر على تفعيل سيريال.</summary>
/// <param name="EnvelopeJson">مظروف ترخيص موقّع (نفس صيغة ملف الترخيص) بيتحقق منه التطبيق أوفلاين.</param>
public sealed record CloudActivation(
    string Serial,
    string? CustomerName,
    string? Plan,
    int GraceDays,
    string EnvelopeJson,
    DateTime ServerTime,
    int? MaxDevices = null);

/// <summary>رد السيرفر على الفحص الدوري.</summary>
public sealed record CloudCheck(
    CloudLicenseStatus Status,
    string? EnvelopeJson,
    string? CustomerName,
    string? Plan,
    int GraceDays,
    DateTime ServerTime,
    string? Message,
    int? MaxDevices = null);

/// <summary>
/// عميل سيرفر التراخيص. كل فشل شبكة بيرجع Result فاشل بلا ما يغيّر أي حالة محلية:
/// «السيرفر مش موجود» مش «السيرفر رفض».
/// </summary>
public interface ICloudLicenseClient
{
    /// <summary>هل فيه عنوان ومفتاح برنامج متظبّطين؟ (لو لأ، التفعيل الأونلاين مقفول).</summary>
    bool IsConfigured { get; }

    Task<Result<CloudActivation>> ActivateAsync(string serial, string machineId, string appVersion,
        CancellationToken cancellationToken = default);

    Task<Result<CloudCheck>> CheckAsync(string serial, string machineId, string appVersion,
        CancellationToken cancellationToken = default);
}

/// <summary>ملخص السيريال للعرض في شاشة التفعيل.</summary>
public sealed record CloudLicenseSummary(
    string Serial,
    string Status,
    DateTime? LastCheckUtc,
    int GraceDays,
    string? Plan,
    string? CustomerName,
    int? MaxDevices = null);
