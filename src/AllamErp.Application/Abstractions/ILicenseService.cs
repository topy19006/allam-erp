namespace AllamErp.Application.Abstractions;

public sealed record LicenseInfo(
    string LicenseKey,
    string? CustomerName,
    string MachineId,
    DateTime IssuedAt,
    DateTime ExpiresAt,
    string? Features)
{
    public bool IsExpired(DateTime now) => now > ExpiresAt;
}

public interface ILicenseService
{
    string MachineId { get; }
    Task<AllamErp.Shared.Result<LicenseInfo>> ValidateFileAsync(string filePath, CancellationToken cancellationToken = default);
    Task<LicenseInfo?> GetStoredLicenseAsync(CancellationToken cancellationToken = default);
    Task<AllamErp.Shared.Result> ImportAsync(string filePath, CancellationToken cancellationToken = default);

    /// <summary>تفعيل بكود مكتوب (ALAM-XXXX-…) بيتحقق منه أوفلاين ومربوط ببصمة الجهاز.</summary>
    Task<AllamErp.Shared.Result<LicenseInfo>> ActivateAsync(string code, CancellationToken cancellationToken = default);
    bool IsReadOnly { get; }

    /// <summary>
    /// سبب القراءة فقط بالعربي (ترخيص منتهي أو ساعة الجهاز رجعت لورا)، أو null لو كل حاجة سليمة.
    /// الشاشات بتعرضه بدل ما تقفل البرنامج في وش المستخدم.
    /// </summary>
    string? ReadOnlyReason { get; }
}
