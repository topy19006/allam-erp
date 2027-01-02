using System.Security.Cryptography;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Licensing;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// السيناريو اللي محمد بيبيعه فعلًا: أكتر من جهاز على **نفس قاعدة SQL Server**.
/// الترخيص على الجهاز (ملف مشفّر)، والقاعدة بتتعلّم بصمة أول جهاز فتحها — فجهاز تاني
/// على نفس القاعدة لازم يبقى قراءة فقط لحد ما يتفعّل، والعدّاد عند السيرفر مايتحركش.
/// </summary>
// trait عشان فلتر build-test (db!=sqlserver) يستثنيه، ويتشغّل في job الـSQL Server بس.
[Collection("sqlserver")]
[Trait("db", "sqlserver")]
public sealed class SharedDatabaseLicenseTests : IDisposable
{
    private readonly SqlServerFixture _fixture;
    private readonly FixedClock _clock = new(new DateTime(2027, 1, 10, 9, 0, 0, DateTimeKind.Utc));
    private readonly FakeCloud _cloud = new();
    private readonly ECDsa _signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly List<string> _recordFiles = new();

    /// <summary>على CI السكيب ممنوع: إما يعدّي أو يفشل.</summary>
    private static bool IsCi =>
        Environment.GetEnvironmentVariable("CI") is not null ||
        Environment.GetEnvironmentVariable("TF_BUILD") is not null;

    public SharedDatabaseLicenseTests(SqlServerFixture fixture) => _fixture = fixture;

    public void Dispose()
    {
        _signer.Dispose();
        foreach (var path in _recordFiles.Where(File.Exists)) { try { File.Delete(path); } catch (IOException) { } }
    }

    /// <summary>جهاز واحد: كونتكست على القاعدة المشتركة + ملف ترخيص خاص بيه (زي كل جهاز).</summary>
    private (LicenseService Service, LicenseWriteGate Gate, AppDbContext Db) Device()
    {
        var gate = new LicenseWriteGate();
        var store = new LicenseRecordStore(
            Path.Combine(Path.GetTempPath(), $"allam-erp-shared-{Guid.NewGuid():N}.dat"),
            new AesGcmLicenseRecordProtector(RandomNumberGenerator.GetBytes(32)))
        { MarkerStore = new InMemoryMarkers() };
        _recordFiles.Add(store.Path);

        // الكونتكست بيعمل save داخل الخدمة، فبوابة الترخيص بتتحط على الكونتكست نفسه.
        var gatedDb = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(_fixture.ConnectionString).Options,
            null, gate);

        return (new LicenseService(gatedDb, _clock, _cloud, gate, store)
        { PublicKeyProvider = () => _signer.ExportSubjectPublicKeyInfoPem() }, gate, gatedDb);
    }

    [SkippableFact]
    public async Task A_second_device_on_the_shared_database_is_read_only_and_the_device_counter_does_not_move()
    {
        if (_fixture.UnavailableReason is not null)
        {
            // محليًا: يتسكى (مفيش SQL Server على الجهاز). على CI: يفشل.
            // تست بيتسكى في ران الـCI على طول = تست مش موجود، والـgate بتمسك اللي بيسكبه.
            Assert.False(IsCi,
                $"SQL Server مش متاح في CI، والتست ده مش هيتشغل: {_fixture.UnavailableReason}");
            Skip.If(true, _fixture.UnavailableReason);
        }

        // ===== الجهاز الأول: بيفعّل بسيريال ويكتب =====
        var first = Device();
        var envelope = LicenseService.SignPayload(new LicensePayload
        {
            LicenseKey = "ALLAM-SHARED-0001",
            CustomerName = "ورشة مشتركة",
            MachineId = first.Service.MachineId,
            IssuedAt = _clock.UtcNow,
            ExpiresAt = _clock.UtcNow.AddDays(365),
            Counter = 1,
            GraceDays = 10
        }, _signer);
        _cloud.Activation = new CloudActivation("ALLAM-SHARED-0001", "ورشة مشتركة", "annual", 10,
            envelope, _clock.UtcNow, MaxDevices: 2);

        (await first.Service.ActivateSerialAsync("ALLAM-SHARED-0001")).IsSuccess.Should().BeTrue();
        (await first.Service.GetStoredLicenseAsync()).Should().NotBeNull();
        first.Gate.BlockReason.Should().BeNull();

        var owner = await first.Db.AppSettings.AsNoTracking()
            .Where(s => s.Key == "license.databaseMachine").Select(s => s.Value).FirstAsync();
        owner.Should().Be(first.Service.MachineId, "القاعدة اتعلّمت ببصمة أول جهاز");

        var callsAfterFirst = _cloud.ActivateCalls;

        // ===== الجهاز التاني: نفس القاعدة، ملف ترخيص فاضي، بصمة جهاز مختلف =====
        await first.Db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE [AppSettings] SET [Value] = {"FOREIGN-MACHINE-0001"} WHERE [Key] = {"license.databaseMachine"}");

        var second = Device();
        (await second.Service.GetStoredLicenseAsync()).Should().BeNull("الجهاز ده مش مفعّل على القاعدة دي");
        second.Service.ReadOnlyReason.Should().Contain("جهاز تاني");
        second.Gate.BlockReason.Should().NotBeNull();

        var write = async () => await second.Db.SaveChangesAsync();
        second.Db.Customers.Add(new Customer { Code = "SHARED-1", Name = "محاولة كتابة من جهاز تاني" });
        await write.Should().ThrowAsync<LicenseWriteBlockedException>();

        _cloud.ActivateCalls.Should().Be(callsAfterFirst,
            "جهاز جديد على القاعدة المشتركة مابيكلّمش السيرفر من نفسه — العدّاد مايتحركش غير بتفعيل صريح");
    }

    private sealed class FakeCloud : ICloudLicenseClient
    {
        public bool IsConfigured => true;
        public int ActivateCalls { get; private set; }
        public CloudActivation? Activation { get; set; }

        public Task<Result<CloudActivation>> ActivateAsync(string serial, string machineId, string appVersion,
            CancellationToken cancellationToken = default)
        {
            ActivateCalls++;
            return Task.FromResult(Activation is null
                ? Result.Failure<CloudActivation>(new Error("license.invalid_code", "السيريال غير موجود"))
                : Result.Success(Activation));
        }

        public Task<Result<CloudCheck>> CheckAsync(string serial, string machineId, string appVersion,
            CancellationToken cancellationToken = default)
            => Task.FromResult(Result.Failure<CloudCheck>(new Error("license.network", "مفيش اتصال.")));
    }

    private sealed class InMemoryMarkers : ILicenseMarkerStore
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
        public string? Get(string name) => _values.TryGetValue(name, out var value) ? value : null;
        public void Set(string name, string value) => _values[name] = value;
    }

    private sealed class FixedClock : IClock
    {
        public FixedClock(DateTime utcNow) => UtcNow = utcNow;
        public DateTime UtcNow { get; set; }
        public DateOnly Today => DateOnly.FromDateTime(UtcNow);
    }
}
