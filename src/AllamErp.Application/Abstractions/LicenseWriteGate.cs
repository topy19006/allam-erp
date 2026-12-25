namespace AllamErp.Application.Abstractions;

/// <summary>
/// بوابة الكتابة: بتمنع الحفظ لما الترخيص يبقى مش ساري (سيريال ملغي، أو مهلة الأوفلاين خلصت).
/// القراءة والتصدير والنسخ الاحتياطي فاضلين شغالين — بيانات العميل مابتتقفلش أبدًا.
/// </summary>
public interface ILicenseWriteGate
{
    /// <summary>سبب منع الكتابة بالعربي، أو null لو الكتابة مسموحة.</summary>
    string? BlockReason { get; }
}

/// <summary>
/// الحفظ اترفض لأن الترخيص مش ساري. الرسالة عربية وجاهزة للعرض، وفيها الخطوة اللي تعملها.
/// </summary>
public sealed class LicenseWriteBlockedException : Exception
{
    public LicenseWriteBlockedException(string message) : base(message)
    {
    }
}
