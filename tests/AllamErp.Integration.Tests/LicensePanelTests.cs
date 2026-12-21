using System.Security.Cryptography;
using System.Text.Json;
using AllamErp.Infrastructure.Licensing;
using FluentAssertions;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// لوحة الويب بترجّع مظروف موقّع بـ RSA-2048؛ التطبيق لازم يقبله من نفس مسار الفحص اللي بيقرا به ملف الترخيص.
/// </summary>
public class LicensePanelTests
{
    private static LicensePayload Payload(string machineId = "TANTA-PC-001") => new()
    {
        LicenseKey = "A1B2C3D4E5F60718",
        CustomerName = "ورشة النور للطباعة",
        MachineId = machineId,
        IssuedAt = new DateTime(2026, 12, 22, 0, 0, 0, DateTimeKind.Utc),
        ExpiresAt = new DateTime(2027, 12, 22, 0, 0, 0, DateTimeKind.Utc),
        Features = "core",
        Edition = "standard"
    };

    [Fact]
    public void Key_issued_by_the_web_panel_verifies_in_the_app()
    {
        using var rsa = RSA.Create(2048);
        var envelope = LicenseService.SignPayload(Payload(), rsa);

        var result = LicenseService.VerifyEnvelope(envelope, rsa.ExportSubjectPublicKeyInfoPem(), "TANTA-PC-001");

        result.IsSuccess.Should().BeTrue();
        result.Value.LicenseKey.Should().Be("A1B2C3D4E5F60718");
        result.Value.MachineId.Should().Be("TANTA-PC-001");
        result.Value.CustomerName.Should().Be("ورشة النور للطباعة");
        result.Value.ExpiresAt.Should().Be(new DateTime(2027, 12, 22, 0, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public void A_tampered_signature_is_rejected()
    {
        using var rsa = RSA.Create(2048);
        var envelope = LicenseService.SignPayload(Payload(), rsa);

        var parsed = JsonSerializer.Deserialize<LicenseEnvelope>(envelope)!;
        var signature = Convert.FromBase64String(parsed.Signature);
        signature[^1] ^= 0xFF;
        parsed.Signature = Convert.ToBase64String(signature);

        var result = LicenseService.VerifyEnvelope(JsonSerializer.Serialize(parsed),
            rsa.ExportSubjectPublicKeyInfoPem(), "TANTA-PC-001");

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("license.signature");
    }

    [Fact]
    public void A_key_issued_for_another_machine_is_rejected()
    {
        using var rsa = RSA.Create(2048);
        var envelope = LicenseService.SignPayload(Payload("MAHALLA-SEW-014"), rsa);

        var result = LicenseService.VerifyEnvelope(envelope, rsa.ExportSubjectPublicKeyInfoPem(), "TANTA-PC-001");

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("license.machine");
    }

    [Fact]
    public void The_app_reads_the_public_key_file_beside_it()
    {
        using var rsa = RSA.Create(2048);
        var directory = Directory.CreateTempSubdirectory("allam-license-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(directory, LicensePanelKeyNames.Public), rsa.ExportSubjectPublicKeyInfoPem());
            var envelope = LicenseService.SignPayload(Payload(), rsa);

            var result = LicenseService.VerifyEnvelope(envelope, LicenseKeys.ResolvePublicKeyPem(directory), "TANTA-PC-001");

            result.IsSuccess.Should().BeTrue();
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void The_key_written_by_the_panel_folder_beside_the_app_is_found_automatically()
    {
        using var rsa = RSA.Create(2048);
        var directory = Directory.CreateTempSubdirectory("allam-license-").FullName;
        try
        {
            var panelFolder = Path.Combine(directory, "license-panel");
            Directory.CreateDirectory(panelFolder);
            File.WriteAllText(Path.Combine(panelFolder, LicensePanelKeyNames.Public), rsa.ExportSubjectPublicKeyInfoPem());
            var envelope = LicenseService.SignPayload(Payload(), rsa);

            var result = LicenseService.VerifyEnvelope(envelope, LicenseKeys.ResolvePublicKeyPem(directory), "TANTA-PC-001");

            result.IsSuccess.Should().BeTrue();
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void Without_a_key_file_the_shipped_key_is_used()
    {
        var directory = Directory.CreateTempSubdirectory("allam-license-").FullName;
        try
        {
            LicenseKeys.ResolvePublicKeyPem(directory).Should().Be(LicenseKeys.PublicKeyPem);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void The_machine_fingerprint_is_the_same_every_time_it_is_computed()
    {
        var first = MachineFingerprint.Compute();
        var second = MachineFingerprint.Compute();

        first.Should().Be(second);
        first.Should().MatchRegex("^[0-9A-F]{16}$");
    }

    private static class LicensePanelKeyNames
    {
        public const string Public = "license-public-key.pem";
    }
}
