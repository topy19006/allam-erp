using System.Security.Cryptography;
using AllamErp.Infrastructure.Licensing;
using FluentAssertions;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// مين المفاتيح الموثوقة: التطبيق بيقبل بس المفتاح المدمج (ومفتاح سيرفر التراخيص).
/// أي ملف مفتاح بيتحط جنب التطبيق مايصحّحش ترخيص — وإلا أي عميل يولّد زوج مفاتيح بنفسه
/// ويوقّع ترخيص لنفسه للأبد.
/// </summary>
public sealed class LicenseKeyTrustTests
{
    private const string Machine = "ALLAM-TEST-MACHINE-1";

    [Fact]
    public void A_public_key_file_dropped_next_to_the_app_does_not_license_the_program()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"allam-keys-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            using var rogue = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            File.WriteAllText(Path.Combine(directory, LicenseKeys.PublicFileName),
                rogue.ExportSubjectPublicKeyInfoPem());

            // العميل ولّد مفتاحه، حطّه جنب التطبيق، ووقّع بكود بصلاحية ٥٠ سنة لنفس الجهاز.
            var code = LicenseCode.Generate(Machine, DateTime.UtcNow.AddYears(50), 1, rogue);

            var verified = LicenseCode.Verify(code, new[] { Machine }, DateTime.UtcNow,
                LicenseKeys.TrustedPublicKeys(directory));

            verified.IsFailure.Should().BeTrue(
                "مفتاح في فولدر التطبيق مش مصدر ثقة — الترخيص بيتصدّق بالمفتاح المدمج بس");
        }
        finally
        {
            try { Directory.Delete(directory, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void A_code_signed_with_the_embedded_key_still_verifies()
    {
        // المفتاح الخاص مش في الريبو، فبنولّد زوج ونمرره كقائمة مفاتيح موثوقة (نفس مسار التحقق).
        using var pair = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var code = LicenseCode.Generate(Machine, DateTime.UtcNow.AddYears(1), 1, pair);
        var verified = LicenseCode.Verify(code, new[] { Machine }, DateTime.UtcNow,
            new[] { pair.ExportSubjectPublicKeyInfoPem() });

        verified.IsSuccess.Should().BeTrue(verified.IsFailure ? verified.Error.Message : string.Empty);
    }

    [Fact]
    public void The_runbook_documents_the_key_that_is_actually_embedded()
    {
        var root = FindRepositoryRoot();
        if (root is null) return;

        var runbook = Path.Combine(root, "docs", "Runbook-Licensing.md");
        if (!File.Exists(runbook)) return;

        var text = File.ReadAllText(runbook);
        var documented = System.Text.RegularExpressions.Regex.Match(text, @"fingerprint[^`]*`([0-9a-fA-F]{64})`");
        documented.Success.Should().BeTrue("الوثيقة لازم تنص على بصمة المفتاح");

        var actual = LicenseKeys.FingerprintOf(LicenseKeys.PublicKeyPem);
        documented.Groups[1].Value.ToLowerInvariant().Should().Be(actual,
            "بصمة المفتاح في الوثيقة لازم تطابق المفتاح المدمج فعلًا — وإلا المالك بيوقّع بمفتاح تاني");
    }

    [Fact]
    public void The_embedded_key_is_ecdsa_p256()
    {
        using var key = ECDsa.Create();
        key.ImportFromPem(LicenseKeys.PublicKeyPem);
        key.KeySize.Should().Be(256);
    }

    private static string? FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "src", "AllamErp.Infrastructure")))
                return directory.FullName;
            directory = directory.Parent;
        }

        return null;
    }
}
