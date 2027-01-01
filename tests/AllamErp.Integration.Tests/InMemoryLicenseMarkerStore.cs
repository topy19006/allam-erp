using AllamErp.Infrastructure.Licensing;

namespace AllamErp.Integration.Tests;

/// <summary>
/// علامات الجهاز في الذاكرة: كل اختبار مستقل، ومفيش كتابة في ريجستري ويندوز
/// (HKLM/HKCU تحت SOFTWARE\ALLAM\ERP).
///
/// السبب: العلامات دي حالة على مستوى **الجهاز** مش العملية. عملية اختبارات الويندوز كانت
/// بتقرا علامة تفعيل سايبها اختبار تكامل شغال في نفس الـjob، وملف الترخيص بتاعها مش موجود،
/// فـ LicenseService بيرجع «متفعّل قبل كده وملفه اتمسح» وبوابة الكتابة في AppDbContext
/// بتقفل — فتستات مالهاش علاقة بالترخيص توقع (build-test، ران 53076364149).
///
/// نفس الحكاية في TrialStart: اختبار بيقدّم بداية التجربة ١٥ يوم بيسيبها في الريجستري،
/// وأي عملية بعديه بتفتكر إن التجربة خلصت.
/// </summary>
public sealed class InMemoryLicenseMarkerStore : ILicenseMarkerStore
{
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

    public string? Get(string name) => _values.TryGetValue(name, out var value) ? value : null;

    public void Set(string name, string value) => _values[name] = value;
}
