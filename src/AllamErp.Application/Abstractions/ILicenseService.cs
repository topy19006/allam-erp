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

    /// <summary>
    /// السيريال اللي الجهاز ده اتفعّل بيه (محفوظ في القاعدة كمعلومة). جهاز جديد بيستعيد
    /// نسخة بيلاقيه متعبّي في شاشة التفعيل، وبيعيد التفعيل على السيرفر بدوسة واحدة.
    /// </summary>
    Task<string?> StoredSerialAsync(CancellationToken cancellationToken = default);
    Task<AllamErp.Shared.Result> ImportAsync(string filePath, CancellationToken cancellationToken = default);

    /// <summary>تفعيل بكود مكتوب (ALAM-XXXX-…) بيتحقق منه أوفلاين ومربوط ببصمة الجهاز.</summary>
    Task<AllamErp.Shared.Result<LicenseInfo>> ActivateAsync(string code, CancellationToken cancellationToken = default);

    /// <summary>
    /// تفعيل بسيريال سحابي (ALLAM-XXXX-XXXX-XXXX): بيسأل سيرفر التراخيص، بيتحقق من التوقيع
    /// أوفلاين، وبعد كده البرنامج شغال أوفلاين لمهلة السماح.
    /// </summary>
    Task<AllamErp.Shared.Result<LicenseInfo>> ActivateSerialAsync(string serial, CancellationToken cancellationToken = default);

    /// <summary>
    /// الفحص الدوري: بيسأل السيرفر عن حالة السيريال وبيجيب تاريخ محدّث.
    /// فشل الشبكة مش بيغيّر أي حاجة محليًا (بيرجع Result فاشل وبس).
    /// </summary>
    Task<AllamErp.Shared.Result> RefreshCloudAsync(CancellationToken cancellationToken = default);

    /// <summary>ملخص السيريال السحابي للعرض في شاشة التفعيل، أو null لو الترخيص أوفلاين/مفيش.</summary>
    CloudLicenseSummary? CloudSummary { get; }

    bool IsReadOnly { get; }

    /// <summary>
    /// سبب القراءة فقط بالعربي (ترخيص منتهي، ساعة الجهاز رجعت لورا، أو سيريال ملغي/محتاج نت)،
    /// أو null لو كل حاجة سليمة. الشاشات بتعرضه بدل ما تقفل البرنامج في وش المستخدم.
    /// </summary>
    string? ReadOnlyReason { get; }

    /// <summary>تنبيه «الترخيص ينتهي بعد كام يوم» — بيظهر قبل الانتهاء بـ٧ أيام، أو null.</summary>
    string? ExpiryWarning { get; }

    /// <summary>أيام التجربة الباقية (١٤ يوم من أول تشغيل)، أو null لو الترخيص مفعّل/التجربة خلصت.</summary>
    int? TrialDaysLeft { get; }

    /// <summary>حالة التجربة بالعربي للعرض في الشاشة (باقي كام يوم / خلصت)، أو null لو مفعّل.</summary>
    string? TrialNotice { get; }
}
