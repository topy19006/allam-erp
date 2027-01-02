using System.Reflection;
using System.Security.Cryptography;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Licensing;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// الترخيص: نوع المفتاح اللي بيتوقّع بيه الملف، وكشف رجوع ساعة الجهاز.
/// </summary>
public sealed class LicenseClockTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-license-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;
    private readonly FixedClock _clock = new(new DateTime(2027, 1, 10, 9, 0, 0, DateTimeKind.Utc));
    private readonly ECDsa _signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public LicenseClockTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        // الساعة بعد التسجيل عشان الاختبار يتحكم في الوقت (آخر تسجيل بيكسب في GetRequiredService).
        services.AddSingleton<IClock>(_clock);
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();

        var user = _scope.ServiceProvider.GetRequiredService<ICurrentUser>();
        user.SignIn(new SessionUser
        {
            UserId = 1,
            UserName = "admin",
            RoleName = "مدير النظام",
            CanViewCost = true,
            Permissions = typeof(Modules).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.FieldType == typeof(string))
                .Select(f => (string)f.GetValue(null)!)
                .ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
        });
    }

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        _signer.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { if (File.Exists(_path)) File.Delete(_path); } catch (IOException) { }
    }

    private AppDbContext Db => _scope.ServiceProvider.GetRequiredService<AppDbContext>();

    private static LicensePayload Payload(string machineId = "TANTA-PC-001") => new()
    {
        LicenseKey = "A1B2C3D4E5F60718",
        CustomerName = "ورشة النور للطباعة",
        MachineId = machineId,
        IssuedAt = new DateTime(2026, 12, 22, 0, 0, 0, DateTimeKind.Utc),
        ExpiresAt = new DateTime(2027, 12, 22, 0, 0, 0, DateTimeKind.Utc),
        Features = "core"
    };

    // ===== المفتاح المدمج ECDSA P-256، فملف الترخيص لازم يتحقق بيه =====

    [Fact]
    public void The_embedded_public_key_is_ec_and_an_ec_signed_envelope_verifies()
    {
        // المفتاح اللي البرنامج شايله فعلاً مفتاح EC (نفس نوع أكواد التفعيل).
        using var embedded = ECDsa.Create();
        embedded.ImportFromPem(LicenseKeys.PublicKeyPem);
        embedded.KeySize.Should().Be(256);

        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var envelope = LicenseService.SignPayload(Payload(), ecdsa);

        var result = LicenseService.VerifyEnvelope(envelope, ecdsa.ExportSubjectPublicKeyInfoPem(), "TANTA-PC-001");

        result.IsSuccess.Should().BeTrue();
        result.Value.LicenseKey.Should().Be("A1B2C3D4E5F60718");
        result.Value.MachineId.Should().Be("TANTA-PC-001");
    }

    [Fact]
    public void A_tampered_ec_envelope_is_rejected()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var envelope = LicenseService.SignPayload(Payload(), ecdsa);
        var parsed = System.Text.Json.JsonSerializer.Deserialize<LicenseEnvelope>(envelope)!;
        parsed.Payload = Convert.ToBase64String(
            System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(Payload("MAHALLA-SEW-014")));

        var result = LicenseService.VerifyEnvelope(
            System.Text.Json.JsonSerializer.Serialize(parsed), ecdsa.ExportSubjectPublicKeyInfoPem(), "MAHALLA-SEW-014");

        result.IsFailure.Should().BeTrue();
    }

    // ===== كشف رجوع ساعة الجهاز =====

    private async Task<LicenseService> ServiceWithStoredLicenseAsync()
    {
        await Db.Database.EnsureCreatedAsync();

        // مظروف حقيقي موقّع لبصمة الجهاز ده: سجل بتوقيع غلط بقى بيفتح وضع القراءة
        // (وكان بيسمح بالكتابة)، فاختبار الساعة لازم يشتغل على ترخيص سليم فعلاً.
        var machineId = MachineFingerprint.Stable();
        var envelope = LicenseService.SignPayload(new LicensePayload
        {
            LicenseKey = "A1B2C3D4E5F60718",
            CustomerName = "ورشة النور للطباعة",
            MachineId = machineId,
            IssuedAt = new DateTime(2026, 12, 22, 0, 0, 0, DateTimeKind.Utc),
            ExpiresAt = new DateTime(2027, 12, 22, 0, 0, 0, DateTimeKind.Utc),
            Features = "core"
        }, _signer);

        Db.Licenses.Add(new LicenseRecord
        {
            LicenseKey = "A1B2C3D4E5F60718",
            CustomerName = "ورشة النور للطباعة",
            MachineId = machineId,
            IssuedAt = new DateTime(2026, 12, 22, 0, 0, 0, DateTimeKind.Utc),
            ExpiresAt = new DateTime(2027, 12, 22, 0, 0, 0, DateTimeKind.Utc),
            Features = "core",
            Status = "active",
            SignedPayload = "file:" + envelope
        });
        await Db.SaveChangesAsync();

        return new LicenseService(Db, _clock) { PublicKeyProvider = () => _signer.ExportSubjectPublicKeyInfoPem() };
    }

    [Fact]
    public async Task Rolling_the_clock_back_more_than_a_day_makes_the_license_read_only()
    {
        var service = await ServiceWithStoredLicenseAsync();

        // أول قراءة: بتسجّل «آخر لحظة شوهد فيها الترخيص».
        await service.GetStoredLicenseAsync();
        service.IsReadOnly.Should().BeFalse();
        service.ReadOnlyReason.Should().BeNull();

        var marker = await Db.AppSettings.AsNoTracking()
            .Where(s => s.Key == LicenseService.LastSeenKey).Select(s => s.Value).FirstOrDefaultAsync();
        marker.Should().NotBeNullOrWhiteSpace();

        // الساعة رجعت ٣ أيام: قراءة فقط برسالة عربية، والبرنامج لسه شغال.
        _clock.UtcNow = _clock.UtcNow.AddDays(-3);
        await service.GetStoredLicenseAsync();

        service.IsReadOnly.Should().BeTrue();
        service.ReadOnlyReason.Should().Contain("ساعة الجهاز");
    }

    [Fact]
    public async Task Rolling_the_clock_back_less_than_a_day_is_tolerated()
    {
        var service = await ServiceWithStoredLicenseAsync();
        await service.GetStoredLicenseAsync();

        // تصحيح ساعة/سفر: ٦ ساعات لورا مسموحة.
        _clock.UtcNow = _clock.UtcNow.AddHours(-6);
        await service.GetStoredLicenseAsync();

        service.IsReadOnly.Should().BeFalse();
        service.ReadOnlyReason.Should().BeNull();
    }

    private sealed class FixedClock : IClock
    {
        public FixedClock(DateTime utcNow) => UtcNow = utcNow;
        public DateTime UtcNow { get; set; }
        public DateOnly Today => DateOnly.FromDateTime(UtcNow);
    }
}
