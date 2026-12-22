using System.Reflection;
using System.Security.Cryptography;

namespace AllamErp.Infrastructure.Licensing;

/// <summary>
/// مفاتيح الترخيص غير المتماثلة (ECDSA P-256):
/// التطبيق معاه المفتاح العام بس، والمفتاح الخاص بيفضل عند المالك في فولدر لوحة الترخيص.
/// </summary>
public static class LicenseKeys
{
    public const string PrivateFileName = "license-private-key.pem";
    public const string PublicFileName = "license-public-key.pem";

    private static readonly Lazy<string> LazyPem = new(LoadEmbedded);

    /// <summary>المفتاح العام المدمج في التطبيق (احتياطي لو مفيش ملف جنبه).</summary>
    public static string PublicKeyPem => LazyPem.Value;

    /// <summary>
    /// المفتاح العام الفعّال: متغير البيئة ALLAM_LICENSE_PUBLIC_KEY، ثم ملف license-public-key.pem
    /// جنب التطبيق أو في فولدر لوحة الترخيص اللي جنبه، وأخيرًا المفتاح المدمج.
    /// </summary>
    public static string ResolvePublicKeyPem(string? baseDirectory = null)
    {
        var fromEnv = Environment.GetEnvironmentVariable("ALLAM_LICENSE_PUBLIC_KEY");
        if (!string.IsNullOrWhiteSpace(fromEnv))
        {
            if (File.Exists(fromEnv)) return File.ReadAllText(fromEnv);
            if (fromEnv.Contains("BEGIN PUBLIC KEY", StringComparison.Ordinal)) return fromEnv;
        }

        var directory = baseDirectory ?? AppContext.BaseDirectory;
        foreach (var candidate in new[]
                 {
                     Path.Combine(directory, PublicFileName),
                     Path.Combine(directory, "license-panel", PublicFileName),
                     Path.Combine(directory, "license-web", PublicFileName)
                 })
        {
            if (File.Exists(candidate)) return File.ReadAllText(candidate);
        }

        return PublicKeyPem;
    }

    /// <summary>المالك بس: مكان المفتاح الخاص (فولدر اللوحة، أو ALLAM_LICENSE_PRIVATE_KEY).</summary>
    public static string PrivateKeyPath()
    {
        var fromEnv = Environment.GetEnvironmentVariable("ALLAM_LICENSE_PRIVATE_KEY");
        return string.IsNullOrWhiteSpace(fromEnv) ? Path.Combine(AppContext.BaseDirectory, PrivateFileName) : fromEnv;
    }

    public static string PublicKeyPath() => Path.Combine(AppContext.BaseDirectory, PublicFileName);

    /// <summary>
    /// أول تشغيل للوحة: بيولّد زوج مفاتيح P-256 ويكتب الاتنين في فولدر اللوحة،
    /// وبيحاول كمان يحط المفتاح العام جنب التطبيق (لو الفولدرات جانب بعضها).
    /// </summary>
    public static void EnsureKeyPair()
    {
        var privatePath = PrivateKeyPath();
        if (File.Exists(privatePath))
        {
            if (!File.Exists(PublicKeyPath()))
            {
                try
                {
                    WritePublicFrom(privatePath);
                }
                catch (Exception)
                {
                    // مفتاح قديم أو مش صالح: منكملش ونخلي التوقيع يشتكي برسالة واضحة بدل ما اللوحة تقع.
                }
            }

            CopyPublicKeyNextToApp();
            return;
        }

        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        File.WriteAllText(privatePath, ecdsa.ExportECPrivateKeyPem());
        File.WriteAllText(PublicKeyPath(), ecdsa.ExportSubjectPublicKeyInfoPem());
        CopyPublicKeyNextToApp();
    }

    /// <summary>بينسخ المفتاح العام لفولدر التطبيق لو موجود جنب اللوحة — عشان يشتغل من غير أي إعداد يدوي.</summary>
    private static void CopyPublicKeyNextToApp()
    {
        try
        {
            var publicPath = PublicKeyPath();
            if (!File.Exists(publicPath)) return;

            var panelDir = new DirectoryInfo(AppContext.BaseDirectory);
            if (panelDir.Parent is null) return;

            foreach (var candidate in panelDir.Parent.GetDirectories())
            {
                if (candidate.FullName == panelDir.FullName) continue;
                if (!File.Exists(Path.Combine(candidate.FullName, "AllamERP.exe"))) continue;
                File.Copy(publicPath, Path.Combine(candidate.FullName, PublicFileName), overwrite: true);
                return;
            }
        }
        catch (Exception)
        {
            // النسخ محاولة أحسن جهد: المفتاح بيتنسخ بالإيد لو فشل.
        }
    }

    /// <summary>المالك بس: تحميل المفتاح الخاص لتوقيع الأكواد.</summary>
    public static ECDsa LoadPrivateKey()
    {
        var path = PrivateKeyPath();
        if (!File.Exists(path))
            throw new InvalidOperationException("مفتاح الترخيص الخاص مش موجود في فولدر اللوحة.");

        var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(File.ReadAllText(path));
        return ecdsa;
    }

    private static void WritePublicFrom(string privatePath)
    {
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(File.ReadAllText(privatePath));
        File.WriteAllText(PublicKeyPath(), ecdsa.ExportSubjectPublicKeyInfoPem());
    }

    private static string LoadEmbedded()
    {
        var assembly = typeof(LicenseKeys).Assembly;
        var name = assembly.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("license-public-key.pem", StringComparison.OrdinalIgnoreCase));

        if (name is null)
            throw new InvalidOperationException("license public key resource is missing");

        using var stream = assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
