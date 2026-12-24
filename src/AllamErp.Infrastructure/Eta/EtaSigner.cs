using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;

namespace AllamErp.Infrastructure.Eta;

/// <summary>خطأ في إعداد التوقيع (شهادة ناقصة أو غلط) — رسالته عربية وجاهزة للعرض.</summary>
public sealed class EtaCertificateException : Exception
{
    public EtaCertificateException(string message) : base(message) { }
}

/// <summary>بيانات الشهادة اللي بتتعرض على الشاشة قبل أي إرسال.</summary>
public sealed record EtaCertificateInfo(string Subject, string Issuer, string Thumbprint, string SerialNumber,
    DateTime NotBefore, DateTime NotAfter, bool HasPrivateKey, bool IsValidNow, string? TaxRegistrationInSubject)
{
    public string Summary =>
        $"صادرة لـ {Subject} · تنتهي {NotAfter:yyyy-MM-dd} · {(IsValidNow ? "سارية" : "منتهية أو لسه ما بدأتش")}";
}

/// <summary>
/// التوقيع الإلكتروني للمستند (CAdES-BES) بالشهادة الرقمية (eSeal).
/// المواصفة الرسمية: https://sdk.invoicing.eta.gov.eg/signature-creation/
///
/// الخطوات: نسخة قانونية من المستند ← SHA-256 ← توقيع CAdES-BES ← Base64 في عنصر signatures.
/// التوقيع هنا بيتعمل بـ SignedCms (PKCS#7) مع خاصيتي signingTime و signingCertificateV2
/// اللي بيميزوا CAdES-BES عن PKCS#7 العادي.
/// </summary>
public static class EtaSigner
{
    /// <summary>OID لـ signingCertificateV2 (ESS) — شرط في CAdES-BES.</summary>
    private const string SigningCertificateV2Oid = "1.2.840.113549.1.9.16.2.47";

    /// <summary>OID لـ SHA-256.</summary>
    private const string Sha256Oid = "2.16.840.1.101.3.4.2.1";

    /// <summary>بيوقّع النسخة القانونية ويرجّع التوقيع Base64.</summary>
    public static string Sign(string canonical, X509Certificate2 certificate, DateTime? signingTimeUtc = null)
    {
        if (certificate is null) throw new EtaCertificateException("مفيش شهادة توقيع.");
        if (!certificate.HasPrivateKey)
            throw new EtaCertificateException("الشهادة المختارة مفيهاش مفتاح خاص — لازم تتقرأ من التوكن أو ملف PFX فيه المفتاح.");
        if (certificate.NotAfter.ToUniversalTime() < DateTime.UtcNow)
            throw new EtaCertificateException($"الشهادة منتهية في {certificate.NotAfter:yyyy-MM-dd} — جدّد الشهادة قبل الإرسال.");
        if (certificate.NotBefore.ToUniversalTime() > DateTime.UtcNow)
            throw new EtaCertificateException($"الشهادة لسه ما بدأتش ({certificate.NotBefore:yyyy-MM-dd}).");

        var content = new ContentInfo(System.Text.Encoding.UTF8.GetBytes(canonical));
        var cms = new SignedCms(content, detached: false);
        var signer = new CmsSigner(SubjectIdentifierType.IssuerAndSerialNumber, certificate)
        {
            DigestAlgorithm = new Oid(Sha256Oid),
            IncludeOption = X509IncludeOption.EndCertOnly
        };

        signer.SignedAttributes.Add(new Pkcs9SigningTime(signingTimeUtc ?? DateTime.UtcNow));
        signer.SignedAttributes.Add(new AsnEncodedData(new Oid(SigningCertificateV2Oid), BuildSigningCertificateV2(certificate)));

        cms.ComputeSignature(signer);
        return Convert.ToBase64String(cms.Encode());
    }

    /// <summary>
    /// signingCertificateV2 ::= SEQUENCE { certs SEQUENCE OF ESSCertIDv2 }،
    /// و ESSCertIDv2 ::= SEQUENCE { certHash OCTET STRING } بهاش SHA-256 للشهادة (الخوارزمية الافتراضية).
    /// </summary>
    private static byte[] BuildSigningCertificateV2(X509Certificate2 certificate)
    {
        var certHash = SHA256.HashData(certificate.RawData);
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        {
            using (writer.PushSequence())
            {
                using (writer.PushSequence())
                {
                    writer.WriteOctetString(certHash);
                }
            }
        }

        return writer.Encode();
    }

    /// <summary>قراءة الشهادة من ملف PFX أو من مخزن شهادات ويندوز بالبصمة.</summary>
    public static X509Certificate2 Load(string? pfxPath, string? pfxPassword, string? thumbprint)
    {
        if (!string.IsNullOrWhiteSpace(pfxPath))
        {
            var path = pfxPath.Trim();
            if (!File.Exists(path))
                throw new EtaCertificateException($"ملف الشهادة مش موجود: {path}");

            try
            {
                return X509CertificateLoader.LoadPkcs12FromFile(path, pfxPassword ?? string.Empty,
                    X509KeyStorageFlags.EphemeralKeySet);
            }
            catch (CryptographicException ex)
            {
                throw new EtaCertificateException($"مش قادر أفتح ملف الشهادة — اتأكد من كلمة السر. ({ex.Message})");
            }
        }

        if (!string.IsNullOrWhiteSpace(thumbprint))
        {
            var wanted = Normalize(thumbprint);
            foreach (var location in new[] { StoreLocation.CurrentUser, StoreLocation.LocalMachine })
            {
                try
                {
                    using var store = new X509Store(StoreName.My, location);
                    store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
                    foreach (var candidate in store.Certificates)
                    {
                        if (Normalize(candidate.Thumbprint) != wanted) continue;
                        if (!candidate.HasPrivateKey) continue;
                        return candidate;
                    }
                }
                catch (CryptographicException)
                {
                    // مخزن مش متاح (مثلاً على لينكس) — بنكمّل على اللي بعده.
                }
            }

            throw new EtaCertificateException(
                $"مفيش شهادة بالبصمة {thumbprint} في مخزن الشهادات على الجهاز. وصّل التوكن وشغّل البرنامج على نفس الجهاز.");
        }

        throw new EtaCertificateException("مسجلش شهادة eSeal: حدّد ملف PFX أو بصمة شهادة في مخزن ويندوز.");
    }

    /// <summary>ملخص الشهادة للعرض على الشاشة، ومعاه رقم التسجيل لو ظاهر في الاسم.</summary>
    public static EtaCertificateInfo Describe(X509Certificate2 certificate)
    {
        var now = DateTime.UtcNow;
        return new EtaCertificateInfo(
            certificate.GetNameInfo(X509NameType.SimpleName, false),
            certificate.GetNameInfo(X509NameType.SimpleName, true),
            Normalize(certificate.Thumbprint),
            certificate.SerialNumber,
            certificate.NotBefore.ToUniversalTime(),
            certificate.NotAfter.ToUniversalTime(),
            certificate.HasPrivateKey,
            certificate.NotBefore.ToUniversalTime() <= now && certificate.NotAfter.ToUniversalTime() >= now,
            FindTaxRegistration(certificate.Subject));
    }

    /// <summary>رقم التسجيل الضريبي (٩–١١ رقم) لو مكتوب في اسم الشهادة — ETA بتقارنه برقم المُصدر.</summary>
    public static string? FindTaxRegistration(string subject)
    {
        if (string.IsNullOrWhiteSpace(subject)) return null;

        var current = new System.Text.StringBuilder();
        foreach (var ch in subject)
        {
            if (char.IsDigit(ch))
            {
                current.Append(ch);
                continue;
            }

            if (current.Length is >= 9 and <= 11) return current.ToString();
            current.Clear();
        }

        return current.Length is >= 9 and <= 11 ? current.ToString() : null;
    }

    private static string Normalize(string? value) =>
        new string((value ?? string.Empty).Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
}
