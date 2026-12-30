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
/// رحلة العميل من أول ما يثبّت لحد ما يجدّد — بنفس الكود اللي بيشتغل على جهاز الورشة:
///   ١) تثبيت نضيف → تجربة ١٤ يوم
///   ٢) تفعيل بسيريال من اللوحة → شغل عادي
///   ٣) تحذير قبل الانتهاء بـ٧ أيام
///   ٤) انتهاء السيريال → قراءة وطباعة بس
///   ٥) فكّ ربط الجهاز من اللوحة (إعادة تثبيت ويندوز) → إعادة تفعيل
///   ٦) إلغاء السيريال من اللوحة → قفل برسالة واضحة
///
/// كل خطوة بتتأكد من **نص الرسالة العربي** كمان، لأن ده اللي صاحب الورشة بيقراه.
/// </summary>
public sealed class CustomerJourneyTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"allam-journey-{Guid.NewGuid():N}.db");
    private readonly string _recordPath = Path.Combine(Path.GetTempPath(), $"allam-journey-rec-{Guid.NewGuid():N}.dat");
    private readonly InMemoryMarkerStore _markers = new();
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;
    private readonly FixedClock _clock = new(new DateTime(2027, 3, 1, 9, 0, 0, DateTimeKind.Utc));
    private readonly FakeCloud _cloud = new();
    private readonly ECDsa _signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private long _counter;
    private const string Serial = "ALLAM-9WQ2-4RTY-7UIO";

    public CustomerJourneyTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_dbPath}");
        services.AddSingleton<IClock>(_clock);
        services.AddSingleton<ICloudLicenseClient>(_cloud);
        services.AddSingleton(new LicenseRecordStore(_recordPath,
            new AesGcmLicenseRecordProtector(RandomNumberGenerator.GetBytes(32))) { MarkerStore = _markers });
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

        Service.PublicKeyProvider = () => _signer.ExportSubjectPublicKeyInfoPem();
        Db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        _signer.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var path in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(_dbPath) + "*"))
        {
            try { File.Delete(path); } catch (IOException) { }
        }

        foreach (var path in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(_recordPath) + "*"))
        {
            try { File.Delete(path); } catch (IOException) { }
        }
    }

    private AppDbContext Db => _scope.ServiceProvider.GetRequiredService<AppDbContext>();
    private LicenseService Service => (LicenseService)_scope.ServiceProvider.GetRequiredService<ILicenseService>();
    private LicenseWriteGate Gate => _scope.ServiceProvider.GetRequiredService<LicenseWriteGate>();
    private LicenseRecordStore Store => _scope.ServiceProvider.GetRequiredService<LicenseRecordStore>();

    private string Envelope(DateTime expiresAt, int graceDays = 10, string machineId = null!)
        => LicenseService.SignPayload(new LicensePayload
        {
            LicenseKey = Serial,
            CustomerName = "ورشة النور للملابس",
            MachineId = machineId ?? Service.MachineId,
            IssuedAt = _clock.UtcNow,
            ExpiresAt = expiresAt,
            Features = "reports_export",
            Counter = ++_counter,
            GraceDays = graceDays
        }, _signer);

    private async Task ActivateAsync(DateTime expiresAt, int graceDays = 10)
    {
        _cloud.Activation = new CloudActivation(Serial, "ورشة النور للملابس", "annual", graceDays,
            Envelope(expiresAt, graceDays), _clock.UtcNow);
        var result = await Service.ActivateSerialAsync(Serial);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
    }

    private async Task SeedCustomerAsync(string code = "C1")
    {
        Db.Customers.Add(new Customer { Code = code, Name = "عميل تجريبي" });
        await Db.SaveChangesAsync();
    }

    [Fact]
    public async Task The_whole_customer_journey_from_a_clean_install_to_a_revoked_serial()
    {
        // ===== ١) تثبيت نضيف: تجربة ١٤ يوم، والكتابة شغالة =====
        (await Service.GetStoredLicenseAsync()).Should().BeNull("مفيش ترخيص على جهاز نضيف");
        Service.TrialDaysLeft.Should().Be(14);
        Service.TrialNotice.Should().Contain("نسخة تجريبية").And.Contain("14");
        Gate.BlockReason.Should().BeNull();
        await SeedCustomerAsync();
        (await Db.Customers.CountAsync()).Should().Be(1, "التجربة بتسمح بالشغل الكامل");

        // ===== ٢) إنشاء سيريال في اللوحة + تفعيل على الجهاز =====
        var expiry = _clock.UtcNow.AddDays(365);
        await ActivateAsync(expiry);
        Service.TrialDaysLeft.Should().BeNull("بعد التفعيل مفيش عدّاد تجربة");
        Service.ReadOnlyReason.Should().BeNull();
        Service.ExpiryWarning.Should().BeNull("لسه فاضل سنة على الانتهاء");
        await SeedCustomerAsync("C2");
        (await Db.Customers.CountAsync()).Should().Be(2);

        // ===== ٣) تحذير قبل الانتهاء بـ٧ أيام =====
        _cloud.Check = new CloudCheck(CloudLicenseStatus.Active,
            Envelope(expiry), "ورشة النور للملابس", "annual", 10, _clock.UtcNow, null);
        _clock.UtcNow = expiry.AddDays(-5);
        (await Service.RefreshCloudAsync()).IsSuccess.Should().BeTrue();
        Service.ReadOnlyReason.Should().BeNull("قبل الانتهاء البرنامج لسه شغال");
        Service.ExpiryWarning.Should().NotBeNull("تحذير ٧ أيام قبل الانتهاء");
        Service.ExpiryWarning.Should().Contain("ينتهي بعد");
        await SeedCustomerAsync("C3");
        (await Db.Customers.CountAsync()).Should().Be(3);

        // ===== ٤) السيريال انتهى: قراءة وطباعة بس =====
        _cloud.Check = new CloudCheck(CloudLicenseStatus.Expired, null, "ورشة النور للملابس", "annual", 10,
            _clock.UtcNow, "انتهت الصلاحية");
        _clock.UtcNow = expiry.AddDays(1);
        (await Service.RefreshCloudAsync()).IsSuccess.Should().BeTrue();
        await Service.GetStoredLicenseAsync();
        Service.ReadOnlyReason.Should().Contain("انتهت صلاحية السيريال");
        Service.ReadOnlyReason.Should().Contain("البيانات", "الرسالة لازم تطمّن إن البيانات موجودة");
        var write = async () => await SeedCustomerAsync("C4");
        await write.Should().ThrowAsync<LicenseWriteBlockedException>("الكتابة مقفولة بعد الانتهاء");
        (await Db.Customers.AsNoTracking().CountAsync()).Should().Be(3, "القراءة والبيانات سليمة");

        // ===== ٥) تجديد + فكّ ربط الجهاز من اللوحة (إعادة تثبيت ويندوز) =====
        var renewed = _clock.UtcNow.AddDays(365);
        _cloud.Activation = new CloudActivation(Serial, "ورشة النور للملابس", "annual", 10,
            Envelope(renewed), _clock.UtcNow);
        (await Service.ActivateSerialAsync(Serial)).IsSuccess.Should().BeTrue("التجديد بيفك القفل");
        Service.ReadOnlyReason.Should().BeNull();
        await SeedCustomerAsync("C5");
        (await Db.Customers.CountAsync()).Should().Be(4);

        // الجهاز اتفكّ ربطه من اللوحة والسيرفر بقى يرفضه: قفل فوري برسالة عن الجهاز
        _cloud.CheckFailure = new Error("license.device_deactivated",
            "الجهاز ده اتفكّ ربطه من السيريال — كلّم المالك");
        (await Service.RefreshCloudAsync()).IsFailure.Should().BeTrue();
        Service.ReadOnlyReason.Should().Contain("اتفكّ ربطه");
        Service.ReadOnlyReason.Should().Contain("01012379950", "رقم التواصل لازم يبقى في الرسالة");
        var blocked = async () => await SeedCustomerAsync("C6");
        await blocked.Should().ThrowAsync<LicenseWriteBlockedException>();

        // وبعد ما المالك يربط الجهاز تاني، التفعيل بينجح تاني
        _cloud.CheckFailure = null;
        _cloud.Activation = new CloudActivation(Serial, "ورشة النور للملابس", "annual", 10,
            Envelope(renewed), _clock.UtcNow);
        (await Service.ActivateSerialAsync(Serial)).IsSuccess.Should().BeTrue();
        Service.ReadOnlyReason.Should().BeNull();
        await SeedCustomerAsync("C7");
        (await Db.Customers.CountAsync()).Should().Be(5);

        // ===== ٦) السيريال اتلغى من اللوحة =====
        _cloud.Check = new CloudCheck(CloudLicenseStatus.Revoked, null, "ورشة النور للملابس", "annual", 10,
            _clock.UtcNow, "السيريال ملغي");
        (await Service.RefreshCloudAsync()).IsSuccess.Should().BeTrue();
        Service.ReadOnlyReason.Should().Contain("السيريال ملغي");
        Service.ReadOnlyReason.Should().Contain("البيانات كلها موجودة");
        Service.ReadOnlyReason.Should().Contain("01012379950");
        var revoked = async () => await SeedCustomerAsync("C8");
        await revoked.Should().ThrowAsync<LicenseWriteBlockedException>();
        (await Db.Customers.AsNoTracking().CountAsync()).Should().Be(5, "مفيش بيانات ضاعت بالإلغاء");
    }

    /// <summary>
    /// الرسائل اللي بيقراها صاحب ورشة مش مبرمج: ممنوع فيها كلام تقني
    /// (مظروف، متظبّط، مكرر، رد سيرفر) — ولازم كل رسالة تقول للعميل يعمل إيه.
    /// </summary>
    [Fact]
    public async Task Every_blocking_message_is_plain_arabic_and_says_what_to_do()
    {
        var forbidden = new[] { "مظروف", "متظبّط", "مكرر", "payload", "signature", "envelope", "null" };

        var messages = new List<string>();
        await Service.GetStoredLicenseAsync();
        _clock.UtcNow = _clock.UtcNow.AddDays(20);
        await Service.GetStoredLicenseAsync();
        if (Service.ReadOnlyReason is { } trial) messages.Add(trial);

        var statusMessages = new List<string>();
        foreach (var status in new[]
                 {
                     CloudLicenseStatus.Revoked, CloudLicenseStatus.Expired, CloudLicenseStatus.Suspended
                 })
        {
            // الوقت بيمشي لقدام بس — رجوعه لورا بيدخّل «تلاعب ساعة» مش الرسالة اللي بنختبرها.
            await ActivateAsync(_clock.UtcNow.AddDays(300));
            _cloud.Check = new CloudCheck(status, null, "ورشة النور", "annual", 10, _clock.UtcNow, null);
            await Service.RefreshCloudAsync();
            await Service.GetStoredLicenseAsync();
            if (Service.ReadOnlyReason is { } reason)
            {
                messages.Add(reason);
                statusMessages.Add(reason);
            }
        }

        messages.Should().NotBeEmpty();
        foreach (var message in messages)
        {
            foreach (var word in forbidden)
            {
                message.Should().NotContain(word, "الرسالة دي بيقراها صاحب ورشة: " + message);
            }
        }

        statusMessages.Should().NotBeEmpty();
        foreach (var message in statusMessages)
        {
            message.Should().Contain("01012379950", "رسائل السيريال لازم فيها رقم المالك: " + message);
        }
    }

    private sealed class FakeCloud : ICloudLicenseClient
    {
        public bool IsConfigured => true;
        public CloudActivation? Activation { get; set; }
        public CloudCheck? Check { get; set; }
        public Error? CheckFailure { get; set; }

        public Task<Result<CloudActivation>> ActivateAsync(string serial, string machineId, string appVersion,
            CancellationToken cancellationToken = default)
            => Task.FromResult(Activation is null
                ? Result.Failure<CloudActivation>(new Error("license.invalid_code", "السيريال غير موجود"))
                : Result.Success(Activation));

        public Task<Result<CloudCheck>> CheckAsync(string serial, string machineId, string appVersion,
            CancellationToken cancellationToken = default)
        {
            if (CheckFailure is not null) return Task.FromResult(Result.Failure<CloudCheck>(CheckFailure));
            return Task.FromResult(Check is null
                ? Result.Failure<CloudCheck>(new Error("license.invalid_code", "السيريال غير موجود"))
                : Result.Success(Check));
        }
    }

    private sealed class InMemoryMarkerStore : ILicenseMarkerStore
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
