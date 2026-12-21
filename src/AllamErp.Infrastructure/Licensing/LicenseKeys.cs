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
