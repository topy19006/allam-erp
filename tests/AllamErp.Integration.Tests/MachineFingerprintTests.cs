using System.Security.Cryptography;
using AllamErp.Infrastructure.Licensing;
using FluentAssertions;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// بصمة الجهاز بقت MachineGuid أولاً مع «٣ من ٤» كخطة بديلة.
/// المهم في التغيير ده إنه ما يكسّرش ترخيص موجود: أي كود اتصدر بالبصمة القديمة
/// لازم يتقبل، عشان العملاء اللي عندهم ترخيص شغال ما يقفوش برّه البرنامج.
/// </summary>
public class MachineFingerprintTests
{
    private static string MachineId(string seed) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(seed)))[..16];

    [Fact]
    public void Legacy_license_code_still_verifies_after_the_change()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var legacyId = MachineId("legacy-four-part");
        var code = LicenseCode.Generate(legacyId, new DateTime(2027, 12, 22, 0, 0, 0, DateTimeKind.Utc), 1, key);

        var candidates = new List<string> { MachineId("new-guid-based"), legacyId };

        var verified = LicenseCode.Verify(code, candidates, new DateTime(2026, 12, 23, 0, 0, 0, DateTimeKind.Utc),
            key.ExportSubjectPublicKeyInfoPem());

        verified.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void License_code_for_another_machine_is_still_rejected()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var code = LicenseCode.Generate(MachineId("some-other-pc"), new DateTime(2027, 12, 22, 0, 0, 0, DateTimeKind.Utc), 1, key);

        var candidates = new List<string> { MachineId("this-pc-guid"), MachineId("this-pc-legacy") };

        var verified = LicenseCode.Verify(code, candidates, new DateTime(2026, 12, 23, 0, 0, 0, DateTimeKind.Utc),
            key.ExportSubjectPublicKeyInfoPem());

        verified.IsFailure.Should().BeTrue();
        verified.Error.Code.Should().Be("license.machine");
    }

    [Fact]
    public void Candidates_include_the_legacy_fingerprint_and_the_primary_one()
    {
        var candidates = MachineFingerprint.Candidates();

        candidates.Should().Contain(MachineFingerprint.Compute());
        candidates.Should().Contain(MachineFingerprint.Stable());
        candidates.Should().OnlyHaveUniqueItems();
        candidates.Should().HaveCountGreaterThan(2);
    }

    [Fact]
    public void Fingerprint_is_stable_within_one_process()
    {
        MachineFingerprint.Candidates().Should().Equal(MachineFingerprint.Candidates());
    }
}
