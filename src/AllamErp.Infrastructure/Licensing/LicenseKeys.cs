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
    /// المفتاح العام الثاني الموثوق — مفتاح سيرفر التراخيص السحابي.
    /// التطبيق بيقبل أي مظروف موقّع بأي مفتاح من الاتنين، فالتراخيص اللي اتوقّعت
    /// بالمفتاح القديم (لوحة المالك) والجديدة (السيرفر) شغالة مع بعض.
    /// ده مفتاح عام بس — المفتاح الخاص بيه على السيرفر ومش في الريبو ولا في التطبيق.
    /// بصمة SHA-256 للـDER: bc1ae159d2f40397dd7f76d6c3aa24f6337910cf62fce6267356316478512f2b
    /// </summary>
    public const string ServerPublicKeyPem = """
-----BEGIN PUBLIC KEY-----
MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE1zXOd3zglerKVg/oF6CT+v95uJvi
Il5AuAe+ym58zryiKpo5CzY29UqLdSaJxIMJfVKk7zOwzHhC9tVAbV+QAQ==
-----END PUBLIC KEY-----
""";

    /// <summary>
    /// كل المفاتيح العامة الموثوقة: المفتاح الفعّال (المدمج أو اللي جنب التطبيق أو من البيئة)
    /// + مفتاح السيرفر السحابي. التحقق بيمشي عليهم واحد واحد وبينجح لو أي واحد منهم صدّق التوقيع.
    /// </summary>
    public static IReadOnlyList<string> TrustedPublicKeys(string? baseDirectory = null)
        => BuildTrustList(ResolvePublicKeyPem(baseDirectory), ServerPublicKeyPem);

    /// <summary>بيبني قائمة المفاتيح من غير تكرار ومن غير الفاضي.</summary>
    public static IReadOnlyList<string> BuildTrustList(params string?[] keys)
    {
        var list = new List<string>(keys.Length);
        foreach (var key in keys)
        {
            if (string.IsNullOrWhiteSpace(key)) continue;
            if (list.Any(existing => string.Equals(existing.Trim(), key.Trim(), StringComparison.Ordinal))) continue;
            list.Add(key);
        }

        return list;
    }

    /// <summary>
    /// المفتاح العام الفعّال: متغير البيئة ALLAM_LICENSE_PUBLIC_KEY، ثم ملف license-public-key.pem
    /// جنب التطبيق أو في فولدر لوحة الترخيص اللي جنبه، وأخيرًا المفتاح المدمج.
    /// </summary>
    /// <summary>
    /// وضع المطوّر: بيتفعّل بعلم صريح (ALLAM_LICENSE_DEV=1) بس. من غيره التطبيق بيتصدّق
    /// المفتاح المدمج ومفتاح السيرفر فقط — أي مفتاح بيتحط جنب التطبيق أو في متغير بيئة
    /// مايصحّحش ترخيص، وإلا أي عميل يولّد زوج مفاتيح بنفسه ويوقّع لنفسه للأبد.
    /// </summary>
    public static bool DevKeyOverrideEnabled => DevKeyOverrideCompiledIn && IsDevOverrideRequested();

    /// <summary>
    /// وضع المطوّر موجود في بناء التطوير (Debug) بس. في **Release** بيتشال من الكومبايل:
    /// قبل كده `ALLAM_LICENSE_DEV=1` + ملف مفتاح عام جنب البرنامج كانوا كافيين إن العميل
    /// يولّد زوج مفاتيح بنفسه ويوقّع لنفسه **ترخيص دائم** — يعني البرنامج يتباع بحماية
    /// وهو بياخد ترخيص مجاني للأبد بسطر في متغير بيئة.
    /// </summary>
#if DEBUG
    public static bool DevKeyOverrideCompiledIn => true;
#else
    public static bool DevKeyOverrideCompiledIn => false;
#endif

    private static bool IsDevOverrideRequested()
    {
#if DEBUG
        return string.Equals(Environment.GetEnvironmentVariable("ALLAM_LICENSE_DEV"), "1", StringComparison.Ordinal);
#else
        return false;
#endif
    }

    public static string ResolvePublicKeyPem(string? baseDirectory = null)
    {
        if (!DevKeyOverrideEnabled) return PublicKeyPem;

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

        var panelPath = Path.Combine(AppContext.BaseDirectory, PrivateFileName);
        return File.Exists(panelPath) ? panelPath : profilePath;
    }

    /// <summary>المكان الثابت لمفتاح المالك في بروفايل المستخدم.</summary>
    public static string ProfilePrivateKeyPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AllamErp", PrivateFileName);

    public static string PublicKeyPath() => Path.Combine(AppContext.BaseDirectory, PublicFileName);

    /// <summary>
    /// أول تشغيل للوحة: بيولّد زوج مفاتيح P-256 ويكتب الاتنين في فولدر اللوحة،
    /// وبيحاول كمان يحط المفتاح العام جنب التطبيق (لو الفولدرات جانب بعضها).
    /// </summary>
    public static void EnsureKeyPair()
    {
        var privatePath = PrivateKeyPath();
        if (!File.Exists(privatePath) && !DevKeyOverrideEnabled)
            throw new InvalidOperationException(
                "مفتاح الترخيص الرسمي مش موجود في فولدر اللوحة. حط license-private-key.pem الرسمي — " +
                "توليد زوج مفاتيح جديد في الإنتاج مش هيتصدّق في نسخ العملاء.");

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
        // أول تشغيل على جهاز نضيف: فولدر %LOCALAPPDATA%\AllamErp لسه مش موجود، و WriteAllText
        // مابيعملش الفولدر بنفسه — من غير السطرين دول اللوحة كانت بتقع قبل ما تكتب المفتاح.
        EnsureParentDirectory(privatePath);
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

    /// <summary>بصمة SHA-256 للمفتاح العام (DER) — بتربط الوثائق واللوحة بالنسخة اللي بتتوزع.</summary>
    public static string FingerprintOf(string publicKeyPem)
    {
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(publicKeyPem);
        return Convert.ToHexString(SHA256.HashData(ecdsa.ExportSubjectPublicKeyInfo())).ToLowerInvariant();
    }

    /// <summary>كل بصمات المفاتيح الموثوقة في النسخة (المدمج + السيرفر).</summary>
    public static IReadOnlyList<string> TrustedFingerprints(string? baseDirectory = null) =>
        TrustedPublicKeys(baseDirectory).Select(FingerprintOf).Distinct().ToList();

    /// <summary>المفتاح الخاص اللي في اللوحة بيطابق مفتاح موثوق في النسخة؟</summary>
    public static bool PanelKeyIsTrusted(out string panelFingerprint, out IReadOnlyList<string> trusted,
        string? baseDirectory = null)
    {
        trusted = TrustedFingerprints(baseDirectory);
        panelFingerprint = FingerprintOf(File.ReadAllText(PrivateKeyPath())
            is var pem ? PublicFromPrivate(pem) : string.Empty);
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
        File.WriteAllText(PublicKeyPath(), ecdsa.ExportSubjectPublicKeyInfoPem());
    }

    private static string LoadEmbedded()
    {
        var assembly = typeof(LicenseKeys).Assembly;
        var name = assembly.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("license-public-key.pem", StringComparison.OrdinalIgnoreCase));

        if (name is null)
            throw new InvalidOperationException("مفتاح الترخيص العام مش موجود في ملفات البرنامج");

        using var stream = assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
