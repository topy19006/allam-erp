using AllamErp.Application.Abstractions;

namespace AllamErp.Infrastructure.Licensing;

/// <summary>
/// الحالة اللي AppDbContext بيقراها قبل أي حفظ (Singleton — نفس الحالة لكل الشاشات).
/// LicenseService بيحدّثها كل مرة بيقيّم الترخيص، فمفيش استعلام زيادة على كل حفظ.
/// </summary>
public sealed class LicenseWriteGate : ILicenseWriteGate
{
    private volatile string? _reason;

    /// <summary>
    /// مفتاح طوارئ للدعم: ALLAM_LICENSE_NO_BLOCK=1 بيقفل المنع خالص (البرنامج يفضل شغال
    /// بالتنبيهات بس). موجود عشان أي عيب في المنطق ما يقفلش ورشة في نص الشغل.
    ///
    /// **باب خلفي مقصود**، مش عيب: اللي بيستخدمه المالك/الدعم بس، على جهاز العميل، لما
    /// عميل يتقفل بالغلط (ترخيص ساري والبرنامج قافل) قبل ما يتصلح السبب — بيفتح البرنامج
    /// للقراءة والكتابة لحد ما يتشال المتغير. حدوده: لازم وصول للجهاز نفسه + إعادة تشغيل،
    /// ومش بيغيّر الترخيص ولا بيوقّع حاجة.
    /// **لازم يتشال قبل التوزيع التجاري** (أو يتقيّد بمفتاح دعم) — أي حد يعرف الاسم ده
    /// بيفتح البرنامج بيه على جهازه.
    /// </summary>
    public static bool Disabled
    {
        get
        {
            var value = Environment.GetEnvironmentVariable("ALLAM_LICENSE_NO_BLOCK");
            return value is "1" or "true" or "TRUE";
        }
    }

    public string? BlockReason => Disabled ? null : _reason;

    public void Set(string? reason) => _reason = string.IsNullOrWhiteSpace(reason) ? null : reason;
}
