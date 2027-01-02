using System.Security.Cryptography;
using AllamErp.Infrastructure.Licensing;

// المفتاح الخاص بتاع المالك — **مش موجود في التطبيق اللي بيتباع**.
// قبل كده كان بيتقرا من AllamErp.Infrastructure (اللي بيتشحن مع العميل)، فكان في الباينري
// المشحون مسار بيقرا مفتاح خاص ويوقّع بيه. دلوقتي القراءة والتوقيع في مشروع اللوحة بس.
public static class OwnerSigningKeys
{
    /// <summary>
    /// المالك بس: مكان المفتاح الخاص. الترتيب: متغير ALLAM_LICENSE_PRIVATE_KEY، وبعده المكان الثابت
    /// في بروفايل المستخدم (%LOCALAPPDATA%\AllamErp\license-private-key.pem) — المالك بيحطه مرة
    /// واحدة هناك ومش بيتحرك، وبعده فولدر اللوحة للتوافق مع الأجهزة القديمة.
    /// </summary>
    public static string PrivateKeyPath()
    {
        var fromEnv = Environment.GetEnvironmentVariable("ALLAM_LICENSE_PRIVATE_KEY");
        if (!string.IsNullOrWhiteSpace(fromEnv)) return fromEnv;

        var profilePath = ProfilePrivateKeyPath();
        if (File.Exists(profilePath)) return profilePath;

        var panelPath = Path.Combine(AppContext.BaseDirectory, LicenseKeys.PrivateFileName);
        return File.Exists(panelPath) ? panelPath : profilePath;
    }

    /// <summary>المكان الثابت لمفتاح المالك في بروفايل المستخدم.</summary>
    public static string ProfilePrivateKeyPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AllamErp", LicenseKeys.PrivateFileName);

    /// <summary>
    /// أول تشغيل للوحة: بيولّد زوج مفاتيح P-256 ويكتب الاتنين في فولدر اللوحة،
    /// وبيحاول كمان يحط المفتاح العام جنب التطبيق (لو الفولدرات جانب بعضها).
    /// </summary>
    public static void EnsureKeyPair()
    {
        var privatePath = PrivateKeyPath();
        if (!File.Exists(privatePath) && !LicenseKeys.DevKeyOverrideEnabled)
            throw new InvalidOperationException(
                "مفتاح الترخيص الرسمي مش موجود في فولدر اللوحة. حط license-private-key.pem الرسمي — " +
                "توليد زوج مفاتيح جديد في الإنتاج مش هيتصدّق في نسخ العملاء.");

        if (File.Exists(privatePath))
        {
            if (!File.Exists(LicenseKeys.PublicKeyPath()))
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
        // أول تشغيل على جهاز نضيف: فولدر %LOCALAPPDATA%\AllamErp لسه مش موجود، و WriteAllText
        // مابيعملش الفولدر بنفسه — من غير السطرين دول اللوحة كانت بتقع قبل ما تكتب المفتاح.
        EnsureParentDirectory(privatePath);
        File.WriteAllText(privatePath, ecdsa.ExportECPrivateKeyPem());
        File.WriteAllText(LicenseKeys.PublicKeyPath(), ecdsa.ExportSubjectPublicKeyInfoPem());
        CopyPublicKeyNextToApp();
    }

    /// <summary>المفتاح الخاص اللي في اللوحة بيطابق مفتاح موثوق في النسخة؟</summary>
    public static bool PanelKeyIsTrusted(out string panelFingerprint, out IReadOnlyList<string> trusted,
        string? baseDirectory = null)
    {
        trusted = LicenseKeys.TrustedFingerprints(baseDirectory);
        var pem = File.ReadAllText(PrivateKeyPath());
        panelFingerprint = LicenseKeys.FingerprintOf(PublicFromPrivate(pem));
        return trusted.Contains(panelFingerprint);
    }

    /// <summary>المفتاح العام المشتق من مفتاح خاص (للمقارنة من غير ما نطبع الخاص).</summary>
    public static string PublicFromPrivate(string privateKeyPem)
    {
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(privateKeyPem);
        return ecdsa.ExportSubjectPublicKeyInfoPem();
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

    /// <summary>بيعمل فولدر الملف لو مش موجود — الكتابة نفسها مابتضمنش وجود الفولدر.</summary>
    private static void EnsureParentDirectory(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
    }

    private static void WritePublicFrom(string privatePath)
    {
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(File.ReadAllText(privatePath));
        File.WriteAllText(LicenseKeys.PublicKeyPath(), ecdsa.ExportSubjectPublicKeyInfoPem());
    }

    /// <summary>بينسخ المفتاح العام لفولدر التطبيق لو موجود جنب اللوحة — عشان يشتغل من غير أي إعداد يدوي.</summary>
    private static void CopyPublicKeyNextToApp()
    {
        try
        {
            var publicPath = LicenseKeys.PublicKeyPath();
            if (!File.Exists(publicPath)) return;

            var panelDir = new DirectoryInfo(AppContext.BaseDirectory);
            if (panelDir.Parent is null) return;

            foreach (var candidate in panelDir.Parent.GetDirectories())
            {
                if (candidate.FullName == panelDir.FullName) continue;
                if (!File.Exists(Path.Combine(candidate.FullName, "AllamERP.exe"))) continue;
                File.Copy(publicPath, Path.Combine(candidate.FullName, LicenseKeys.PublicFileName), overwrite: true);
                return;
            }
        }
        catch (Exception)
        {
            // النسخ محاولة أحسن جهد: المفتاح بيتنسخ بالإيد لو فشل.
        }
    }
}
