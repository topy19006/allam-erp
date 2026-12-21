using System.Security.Cryptography;

namespace AllamErp.LicenseWeb;

/// <summary>
/// المفتاح الخاص بيتولّد مرة واحدة أوتوماتيك جوه فولدر اللوحة (مش في الريبو ومش محتاج إعداد يدوي)،
/// والمفتاح العام بيتكتب جنبه بنفس الاسم اللي التطبيق بيدوّر عليه.
/// </summary>
public static class LicenseKeyFiles
{
    public const string PrivateFileName = "license-private-key.pem";
    public const string PublicFileName = "license-public-key.pem";

    /// <summary>المفتاح الخاص: من ALLAM_LICENSE_PRIVATE_KEY لو موجود، وإلا ملف جنب اللوحة.</summary>
    public static string PrivateKeyPath()
    {
        var fromEnv = Environment.GetEnvironmentVariable("ALLAM_LICENSE_PRIVATE_KEY");
        return string.IsNullOrWhiteSpace(fromEnv) ? Path.Combine(AppContext.BaseDirectory, PrivateFileName) : fromEnv;
    }

    public static string PublicKeyPath() => Path.Combine(AppContext.BaseDirectory, PublicFileName);

    /// <summary>بيتأكد إن زوج المفاتيح موجود؛ لو مش موجود بيولّده ويكتب الاتنين مرة واحدة.</summary>
    public static void EnsureKeyPair()
    {
        var privatePath = PrivateKeyPath();

        if (File.Exists(privatePath))
        {
            if (!File.Exists(PublicKeyPath())) WritePublicFrom(privatePath);
            return;
        }

        using var rsa = RSA.Create(2048);
        File.WriteAllText(privatePath, rsa.ExportRSAPrivateKeyPem());
        File.WriteAllText(PublicKeyPath(), rsa.ExportSubjectPublicKeyInfoPem());
    }

    private static void WritePublicFrom(string privatePath)
    {
        using var rsa = RSA.Create();
        rsa.ImportFromPem(File.ReadAllText(privatePath));
        File.WriteAllText(PublicKeyPath(), rsa.ExportSubjectPublicKeyInfoPem());
    }
}
