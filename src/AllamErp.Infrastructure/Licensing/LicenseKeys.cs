using System.Reflection;

namespace AllamErp.Infrastructure.Licensing;

/// <summary>
/// Public key only, embedded from <c>Licensing/license-public-key.pem</c>.
/// The RSA private key is never in the application, the repository or any build artifact;
/// it stays with the issuer (LicenseTool run on a protected machine).
/// Rotating the key = replace the pem file, rebuild, reissue licenses.
/// </summary>
public static class LicenseKeys
{
    private static readonly Lazy<string> LazyPem = new(Load);

    public static string PublicKeyPem => LazyPem.Value;

    /// <summary>
    /// المفتاح العام الفعّال: متغير البيئة ALLAM_LICENSE_PUBLIC_KEY، ثم ملف license-public-key.pem
    /// جنب التطبيق أو في فولدر لوحة الترخيص اللي جنبه، وأخيرًا المفتاح المدمج في التطبيق.
    /// كده المفتاح اللي اللوحة بتولّده بيتقرا أوتوماتيك من غير أي إعداد يدوي.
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
                     Path.Combine(directory, "license-public-key.pem"),
                     Path.Combine(directory, "license-panel", "license-public-key.pem"),
                     Path.Combine(directory, "license-web", "license-public-key.pem")
                 })
        {
            if (File.Exists(candidate)) return File.ReadAllText(candidate);
        }

        return PublicKeyPem;
    }

    private static string Load()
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
