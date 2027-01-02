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
    public void A_key_file_beside_the_app_is_ignored_in_production()
    {
        using var rsa = RSA.Create(2048);
        var directory = Directory.CreateTempSubdirectory("allam-license-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(directory, LicensePanelKeyNames.Public), rsa.ExportSubjectPublicKeyInfoPem());
            var envelope = LicenseService.SignPayload(Payload(), rsa);

            var result = LicenseService.VerifyEnvelope(envelope, LicenseKeys.ResolvePublicKeyPem(directory), "TANTA-PC-001");

            // نسخة الإنتاج بتصدّق المفتاح المدمج بس: ملف مفتاح جنب التطبيق مش مصدر ثقة.
            LicenseKeys.DevKeyOverrideEnabled.Should().BeFalse();
            result.IsFailure.Should().BeTrue("أي عميل يقدر يحط مفتاحه جنب التطبيق ويفعّل نفسه");
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void The_panel_key_beside_the_app_is_trusted_only_in_developer_mode()
    {
        using var rsa = RSA.Create(2048);
        var directory = Directory.CreateTempSubdirectory("allam-license-").FullName;
        try
        {
            var panelFolder = Path.Combine(directory, "license-panel");
            Directory.CreateDirectory(panelFolder);
            File.WriteAllText(Path.Combine(panelFolder, LicensePanelKeyNames.Public), rsa.ExportSubjectPublicKeyInfoPem());
            var envelope = LicenseService.SignPayload(Payload(), rsa);

            Environment.SetEnvironmentVariable("ALLAM_LICENSE_DEV", "1");
            try
            {
                var resolved = LicenseKeys.ResolvePublicKeyPem(directory);
                var result = LicenseService.VerifyEnvelope(envelope, resolved, "TANTA-PC-001");
#if DEBUG
                LicenseKeys.DevKeyOverrideEnabled.Should().BeTrue("وضع المطوّر موجود في بناء التطوير");
                result.IsSuccess.Should().BeTrue("وضع المطوّر بيفعّل قراءة مفتاح اللوحة");
#else
                // في Release البوابة بتتشال من الكومبايل: مفتاح جنب البرنامج أو في متغير بيئة
                // مايصحّحش ترخيص — وإلا أي عميل يولّد مفتاحه ويوقّع لنفسه للأبد.
                LicenseKeys.DevKeyOverrideEnabled.Should().BeFalse("بناء Release مش فيه وضع مطوّر");
                resolved.Should().Be(LicenseKeys.PublicKeyPem, "Release بيتجاهل أي مفتاح جنب البرنامج");
                result.IsSuccess.Should().BeFalse("مفتاح العميل مايصحّحش ترخيص في Release");
#endif
            }
            finally
            {
                Environment.SetEnvironmentVariable("ALLAM_LICENSE_DEV", null);
            }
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

    private static ECDsa NewKey() => ECDsa.Create(ECCurve.NamedCurves.nistP256);

    private static string PublicOf(ECDsa key) => key.ExportSubjectPublicKeyInfoPem();

    private static readonly DateTime Now = new(2026, 12, 22, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Expiry = new(2027, 12, 22, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void A_code_issued_by_the_panel_activates_the_same_machine()
    {
        using var key = NewKey();
        var code = LicenseCode.Generate("TANTA-PC-001", Expiry, 3, key);

        code.Should().StartWith("ALAM-");
        code.Length.Should().Be(149);

        var result = LicenseCode.Verify(code, "TANTA-PC-001", Now, PublicOf(key));

        result.IsSuccess.Should().BeTrue();
        result.Value.ExpiresAt.Date.Should().Be(Expiry.Date);
        result.Value.MaxDevices.Should().Be(3);
    }

    [Fact]
    public void A_code_from_another_private_key_is_rejected()
    {
        using var panelKey = NewKey();
        using var attackerKey = NewKey();
        var code = LicenseCode.Generate("TANTA-PC-001", Expiry, 1, attackerKey);

        var result = LicenseCode.Verify(code, "TANTA-PC-001", Now, PublicOf(panelKey));

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("license.code.signature");
    }

    [Fact]
    public void Changing_one_payload_byte_is_rejected()
    {
        using var key = NewKey();
        var code = LicenseCode.Generate("TANTA-PC-001", Expiry, 1, key);

        LicenseCode.TryDecode(code, out var bytes).Should().BeTrue();
        bytes[7] = (byte)(bytes[7] == 9 ? 8 : 9);
        var tampered = LicenseCode.Format(bytes);

        var result = LicenseCode.Verify(tampered, "TANTA-PC-001", Now, PublicOf(key));

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("license.code.signature");
    }

    [Fact]
    public void The_same_code_is_rejected_on_another_machine()
    {
        using var key = NewKey();
        var code = LicenseCode.Generate("TANTA-PC-001", Expiry, 1, key);

        var result = LicenseCode.Verify(code, "MAHALLA-SEW-014", Now, PublicOf(key));

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("license.machine");
    }

    [Fact]
    public void An_expired_code_is_rejected()
    {
        using var key = NewKey();
        var code = LicenseCode.Generate("TANTA-PC-001", new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc), 1, key);

        var result = LicenseCode.Verify(code, "TANTA-PC-001", new DateTime(2028, 1, 2, 0, 0, 0, DateTimeKind.Utc), PublicOf(key));

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("license.expired");
    }

    [Fact]
    public void The_code_is_read_the_same_with_spaces_or_lowercase()
    {
        using var key = NewKey();
        var code = LicenseCode.Generate("TANTA-PC-001", Expiry, 1, key);
        var typed = code.ToLowerInvariant().Replace("-", " ");

        var result = LicenseCode.Verify(typed, "TANTA-PC-001", Now, PublicOf(key));

        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void The_shipped_public_key_is_a_p256_key()
    {
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(LicenseKeys.PublicKeyPem);
        ecdsa.KeySize.Should().Be(256);
    }

    private static class LicensePanelKeyNames
    {
        public const string Public = "license-public-key.pem";
    }
}
