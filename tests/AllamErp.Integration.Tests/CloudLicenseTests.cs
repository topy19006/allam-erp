using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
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
/// التفعيل بالسيريال السحابي: توقيع السيرفر بيتحقق أوفلاين، ومهلة الأوفلاين،
/// والإلغاء اللي بيمنع الكتابة — من غير ما يمس الترخيص الأوفلاين القديم.
/// </summary>
public sealed class CloudLicenseTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-cloud-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;
    private readonly FixedClock _clock = new(new DateTime(2027, 1, 10, 9, 0, 0, DateTimeKind.Utc));
    private readonly FakeCloudClient _cloud = new();
    private string _recordPath = string.Empty;
    private readonly ECDsa _signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public CloudLicenseTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        services.AddSingleton<IClock>(_clock);
        // آخر تسجيل بيكسب: العميل المزيّف بيحل محل عميل السيرفر الحقيقي.
        services.AddSingleton<ICloudLicenseClient>(_cloud);
        // سجل ترخيص خاص بالاختبار ده — كل اختبار ليه ملفه ومفتاحه.
        _recordPath = Path.Combine(Path.GetTempPath(), $"allam-erp-record-{Guid.NewGuid():N}.dat");
        // مخزن علامات في الذاكرة: العلامة على ويندوز في ريجستري الجهاز، فأي تفعيل هنا
        // كان بيسيبها لكل عملية تانية على نفس الماكينة (مضيف الشاشات مثلًا) وتقفل الكتابة عندها.
        services.AddSingleton(new LicenseRecordStore(_recordPath,
            new AesGcmLicenseRecordProtector(RandomNumberGenerator.GetBytes(32)))
        { MarkerStore = new InMemoryLicenseMarkerStore() });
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

        // المفتاح اللي التطبيق بيتحقق بيه في الاختبار = مفتاح الاختبار (مش المفتاح المدمج).
        Service.PublicKeyProvider = () => _signer.ExportSubjectPublicKeyInfoPem();

        Db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        _signer.Dispose();
        try { if (File.Exists(_recordPath)) File.Delete(_recordPath); } catch (IOException) { }
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { if (File.Exists(_path)) File.Delete(_path); } catch (IOException) { }
    }

    private AppDbContext Db => _scope.ServiceProvider.GetRequiredService<AppDbContext>();

    private LicenseService Service =>
        (LicenseService)_scope.ServiceProvider.GetRequiredService<ILicenseService>();

    private LicenseWriteGate Gate => _scope.ServiceProvider.GetRequiredService<LicenseWriteGate>();

    private long _counter;

    private string Envelope(string licenseKey, string customer, string machineId, DateTime expiresAt,
        int graceDays = 10, DateTime? serverTime = null)
        => LicenseService.SignPayload(new LicensePayload
        {
            LicenseKey = licenseKey,
            CustomerName = customer,
            MachineId = machineId,
            IssuedAt = new DateTime(2026, 12, 25, 10, 0, 0, DateTimeKind.Utc),
            ExpiresAt = expiresAt,
            Features = "reports_export,cloud_backup",
            Counter = ++_counter,
            GraceDays = graceDays,
            ServerTimeUtc = serverTime
        }, _signer);

    private LicenseRecordStore Store => _scope.ServiceProvider.GetRequiredService<LicenseRecordStore>();

    // ===== العيّنة اللي الوركر نفسه وقّعها (cloud/scripts/make-fixture.ts) =====

    [Fact]
    public void The_worker_fixture_envelope_verifies_with_the_same_rules_the_app_uses()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "cloud-license-envelope.json");
        File.Exists(path).Should().BeTrue("العيّنة لازم تتنسخ مع مخرجات الاختبار");

        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;
        var envelope = JsonSerializer.Serialize(new LicenseEnvelope
        {
            Payload = root.GetProperty("envelope").GetProperty("payload").GetString()!,
            Signature = root.GetProperty("envelope").GetProperty("signature").GetString()!,
            Algorithm = root.GetProperty("envelope").GetProperty("algorithm").GetString()!
        });

        var verified = LicenseService.VerifyEnvelope(envelope,
            root.GetProperty("publicKeyPem").GetString()!, root.GetProperty("machineId").GetString()!);

        verified.IsSuccess.Should().BeTrue("مظروف الوركر لازم يتحقق في التطبيق: " +
                                           (verified.IsFailure ? verified.Error.Message : string.Empty));
        verified.Value.LicenseKey.Should().Be(root.GetProperty("licenseKey").GetString());
        verified.Value.CustomerName.Should().Be(root.GetProperty("customerName").GetString());
        verified.Value.ExpiresAt.ToUniversalTime().Should()
            .Be(DateTime.Parse(root.GetProperty("expiresAt").GetString()!).ToUniversalTime());
        verified.Value.Features.Should().Be(root.GetProperty("features").GetString());

        // نفس المظروف على جهاز تاني بيترفض.
        LicenseService.VerifyEnvelope(envelope, root.GetProperty("publicKeyPem").GetString()!, "OTHER-MACHINE-01")
            .IsFailure.Should().BeTrue();

        // وأي تعديل في الحمولة بيكسر التوقيع.
        var tampered = JsonSerializer.Serialize(new LicenseEnvelope
        {
            Payload = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(
                "{\"licenseKey\":\"ALLAM-7K3M-9QRT-2WXZ\",\"customerName\":\"x\",\"machineId\":\"A1B2C3D4E5F60718\"," +
                "\"issuedAt\":\"2026-12-25T10:00:00Z\",\"expiresAt\":\"2099-12-31T23:59:59Z\",\"features\":null," +
                "\"edition\":\"standard\"}")),
            Signature = root.GetProperty("envelope").GetProperty("signature").GetString()!,
            Algorithm = "ECDSA-P256-SHA256"
        });
        LicenseService.VerifyEnvelope(tampered, root.GetProperty("publicKeyPem").GetString()!,
            root.GetProperty("machineId").GetString()!).Error.Code.Should().Be("license.signature");
    }

    // ===== التفعيل والتخزين =====

    [Fact]
    public async Task Activating_a_serial_stores_a_cloud_record_and_clears_read_only()
    {
        var expires = _clock.UtcNow.AddDays(365);
        _cloud.Activation = new CloudActivation("ALLAM-7K3M-9QRT-2WXZ", "ورشة النور", "annual", 10,
            Envelope("ALLAM-7K3M-9QRT-2WXZ", "ورشة النور", Service.MachineId, expires),
            _clock.UtcNow);

        var result = await Service.ActivateSerialAsync("ALLAM-7K3M-9QRT-2WXZ");

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        Service.CloudSummary!.Serial.Should().Be("ALLAM-7K3M-9QRT-2WXZ");
        Service.CloudSummary.GraceDays.Should().Be(10);

        var stored = await Service.GetStoredLicenseAsync();
        stored.Should().NotBeNull();
        stored!.CustomerName.Should().Be("ورشة النور");
        Store.Load().Should().NotBeNull("السجل السحابي بيتحفظ مشفّر في ملف، مش في القاعدة");
        Store.Load()!.Serial.Should().Be("ALLAM-7K3M-9QRT-2WXZ");
        Service.ReadOnlyReason.Should().BeNull();
        Gate.BlockReason.Should().BeNull();
    }

    [Fact]
    public async Task A_server_envelope_signed_by_another_key_is_rejected()
    {
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var foreign = LicenseService.SignPayload(new LicensePayload
        {
            LicenseKey = "ALLAM-AAAA-BBBB-CCCC",
            MachineId = Service.MachineId,
            IssuedAt = _clock.UtcNow,
            ExpiresAt = _clock.UtcNow.AddYears(1)
        }, other);

        _cloud.Activation = new CloudActivation("ALLAM-AAAA-BBBB-CCCC", "x", "annual", 30, foreign, _clock.UtcNow);
        var result = await Service.ActivateSerialAsync("ALLAM-AAAA-BBBB-CCCC");

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("license.cloud.signature");
        Db.Licenses.Should().BeEmpty();
    }

    // ===== عدد الأجهزة: من السيرفر، مش رقم مكتوب في الشاشة =====

    [Fact]
    public async Task The_device_count_shown_to_the_customer_comes_from_the_server()
    {
        _cloud.Activation = new CloudActivation("ALLAM-7K3M-9QRT-2WXZ", "ورشة النور", "annual", 10,
            Envelope("ALLAM-7K3M-9QRT-2WXZ", "ورشة النور", Service.MachineId, _clock.UtcNow.AddDays(365)),
            _clock.UtcNow, MaxDevices: 5);

        (await Service.ActivateSerialAsync("ALLAM-7K3M-9QRT-2WXZ")).IsSuccess.Should().BeTrue();

        Service.CloudSummary!.MaxDevices.Should().Be(5, "الرقم اللي المالك حدده للسيريال هو اللي بيتعرض");
        Store.Load()!.MaxDevices.Should().Be(5, "وبيتحفظ مع السجل عشان يفضل معروض أوفلاين");

        // الفحص الدوري بيحدّثه لو المالك غيّر العدد.
        _cloud.Check = new CloudCheck(CloudLicenseStatus.Active,
            Envelope("ALLAM-7K3M-9QRT-2WXZ", "ورشة النور", Service.MachineId, _clock.UtcNow.AddDays(365)),
            "ورشة النور", "annual", 10, _clock.UtcNow, null, MaxDevices: 8);
        (await Service.RefreshCloudAsync()).IsSuccess.Should().BeTrue();
        Service.CloudSummary!.MaxDevices.Should().Be(8);
    }

    // ===== مرجع الوقت: من المظروف الموقّع، مش من حقل الرد =====

    [Fact]
    public async Task The_time_anchor_comes_from_the_signed_payload_not_the_unsigned_response()
    {
        var signedNow = _clock.UtcNow;
        // رد متلعب في حقل serverTime: +٤٠٠ يوم. المظروف الموقّع فيه الوقت الصح.
        var forgedResponseTime = _clock.UtcNow.AddDays(400);

        _cloud.Activation = new CloudActivation("ALLAM-7K3M-9QRT-2WXZ", "ورشة النور", "annual", 10,
            Envelope("ALLAM-7K3M-9QRT-2WXZ", "ورشة النور", Service.MachineId, _clock.UtcNow.AddDays(30),
                serverTime: signedNow),
            forgedResponseTime);

        (await Service.ActivateSerialAsync("ALLAM-7K3M-9QRT-2WXZ")).IsSuccess.Should().BeTrue();

        Store.Load()!.AnchorUtc.Should().Be(signedNow,
            "وقت السيرفر اللي جوّه المظروف الموقّع هو المرجع، مش حقل الرد غير الموقّع");
    }

    [Fact]
    public async Task An_old_envelope_without_a_signed_time_falls_back_to_the_response_time()
    {
        var responseTime = _clock.UtcNow.AddMinutes(-5);
        _cloud.Activation = new CloudActivation("ALLAM-7K3M-9QRT-2WXZ", "ورشة النور", "annual", 10,
            Envelope("ALLAM-7K3M-9QRT-2WXZ", "ورشة النور", Service.MachineId, _clock.UtcNow.AddDays(30)),
            responseTime);

        (await Service.ActivateSerialAsync("ALLAM-7K3M-9QRT-2WXZ")).IsSuccess.Should().BeTrue();

        Store.Load()!.AnchorUtc.Should().Be(responseTime, "المظاريف القديمة مفيهاش الحقل، فالرد هو المرجع");
    }

    // ===== مهلة الأوفلاين: ١٠ أيام هي الافتراضي، ومفيش مسار بيوسّع اللي في الحمولة =====

    /// <summary>
    /// الخاصية المطلوبة مش السطور: الحقل الناقص بيدي ١٠ أيام (اللي محمد طلبه)،
    /// والرقم اللي المالك اختاره (٧) بيفضل ٧ مهما قال السيرفر.
    /// </summary>
    [Fact]
    public void A_missing_grace_days_means_ten_days_not_thirty()
    {
        CloudLicenseClient.EffectiveGraceDays(null).Should().Be(10, "الحقل الناقص = ١٠ أيام");
        CloudLicenseClient.EffectiveGraceDays(0).Should().Be(10, "الصفر معناه مفيش رقم، مش مهلة صفر");
        CloudLicenseClient.EffectiveGraceDays(-3).Should().Be(10);
        CloudLicenseClient.EffectiveGraceDays(400).Should().Be(10, "بره المدى = الافتراضي مش رقم عشوائي");
        CloudLicenseClient.EffectiveGraceDays(7).Should().Be(7, "رقم المالك بيتحترم زي ما هو");
        CloudLicenseClient.EffectiveGraceDays(10).Should().Be(10);
    }

    [Fact]
    public async Task Activation_with_no_grace_days_anywhere_ends_up_at_ten_days()
    {
        var expires = _clock.UtcNow.AddDays(365);
        // مظروف من غير رقم مهلة (صفر) + رد سيرفر من غير الرقم (بيفتح على ١٠).
        _cloud.Activation = new CloudActivation("ALLAM-GRACE-0001", "ورشة النور", "annual",
            CloudLicenseClient.EffectiveGraceDays(null),
            Envelope("ALLAM-GRACE-0001", "ورشة النور", Service.MachineId, expires, graceDays: 0),
            _clock.UtcNow);

        var result = await Service.ActivateSerialAsync("ALLAM-GRACE-0001");

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        Service.CloudSummary!.GraceDays.Should().Be(10);
        Store.Load()!.GraceDays.Should().Be(10, "الرقم الفعّال بيتحفظ مع السجل");
    }

    [Fact]
    public async Task A_grace_the_owner_chose_is_never_widened_by_the_server()
    {
        var expires = _clock.UtcNow.AddDays(365);
        _cloud.Activation = new CloudActivation("ALLAM-GRACE-0002", "ورشة النور", "annual", 30,
            Envelope("ALLAM-GRACE-0002", "ورشة النور", Service.MachineId, expires, graceDays: 7),
            _clock.UtcNow);

        var result = await Service.ActivateSerialAsync("ALLAM-GRACE-0002");

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        Service.CloudSummary!.GraceDays.Should().Be(7, "الحمولة الموقّعة هي المرجع ومحدش بيوسّعها");
        Store.Load()!.GraceDays.Should().Be(7);
    }

    // ===== الإلغاء والمهلة =====

    [Fact]
    public async Task A_revoked_serial_blocks_writes_but_keeps_data_readable()
    {
        await ActivateAsync();
        await SeedCustomerAsync();

        _cloud.Check = new CloudCheck(CloudLicenseStatus.Revoked, null, "ورشة النور", "annual", 10,
            _clock.UtcNow, "السيريال ملغي");
        (await Service.RefreshCloudAsync()).IsSuccess.Should().BeTrue();

        await Service.GetStoredLicenseAsync();
        Service.ReadOnlyReason.Should().Contain("ملغي");
        Gate.BlockReason.Should().Contain("ملغي");

        var write = async () => await SeedCustomerAsync("T2");
        await write.Should().ThrowAsync<LicenseWriteBlockedException>();

        // القراءة والتصدير فاضلين شغالين.
        Db.Customers.AsNoTracking().CountAsync().Result.Should().Be(1);
    }

    [Fact]
    public async Task Offline_beyond_the_grace_period_blocks_writes_and_coming_back_clears_it()
    {
        await ActivateAsync();

        // ٤٠ يوم من غير نت: بره المهلة.
        _clock.UtcNow = _clock.UtcNow.AddDays(40);
        await Service.GetStoredLicenseAsync();
        Service.ReadOnlyReason.Should().Contain("من غير اتصال");
        Gate.BlockReason.Should().NotBeNull();

        // أول ما النت يرجع والفحص ينجح، القفل يتفك تلقائي.
        _cloud.Check = ActiveCheck();
        (await Service.RefreshCloudAsync()).IsSuccess.Should().BeTrue();
        await Service.GetStoredLicenseAsync();

        Service.ReadOnlyReason.Should().BeNull();
        Gate.BlockReason.Should().BeNull();
    }

    [Fact]
    public async Task Inside_the_grace_period_everything_keeps_working()
    {
        await ActivateAsync();
        _clock.UtcNow = _clock.UtcNow.AddDays(5);

        await Service.GetStoredLicenseAsync();

        Service.ReadOnlyReason.Should().BeNull();
        Gate.BlockReason.Should().BeNull();
        await SeedCustomerAsync();
        Db.Customers.CountAsync().Result.Should().Be(1);
    }

    [Fact]
    public async Task A_network_failure_never_changes_the_licence()
    {
        await ActivateAsync();
        _cloud.FailWithNetwork = true;

        var result = await Service.RefreshCloudAsync();
        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("license.network");

        await Service.GetStoredLicenseAsync();
        Service.ReadOnlyReason.Should().BeNull();
        Gate.BlockReason.Should().BeNull();
    }

    [Fact]
    public async Task An_expired_offline_licence_blocks_writes_like_the_cloud_serial()
    {
        // ترخيص أوفلاين منتهي: قراءة فقط، والكتابة مقفولة زي السيريال السحابي.
        Db.Licenses.Add(new LicenseRecord
        {
            LicenseKey = "OFFLINE-1",
            MachineId = Service.MachineId,
            IssuedAt = _clock.UtcNow.AddYears(-2),
            ExpiresAt = _clock.UtcNow.AddDays(-5),
            Status = "active",
            SignedPayload = "file:" + Envelope("OFFLINE-1", "ورشة قديمة", Service.MachineId,
                _clock.UtcNow.AddDays(-5))
        });
        await Db.SaveChangesAsync();

        var stored = await Service.GetStoredLicenseAsync();

        stored.Should().NotBeNull();
        Service.ReadOnlyReason.Should().NotBeNull("الترخيص منتهي");
        // قرار محمد: الترخيص المنتهي = قراءة وطباعة شغالين والكتابة تتقفل زي السيريال السحابي.
        Gate.BlockReason.Should().NotBeNull("الترخيص المنتهي لازم يقفل الكتابة");
        await Assert.ThrowsAsync<AllamErp.Application.Abstractions.LicenseWriteBlockedException>(
            async () => await SeedCustomerAsync());
    }

    [Fact]
    public async Task A_revoked_serial_wins_over_an_older_offline_record_with_a_later_expiry()
    {
        Db.Licenses.Add(new LicenseRecord
        {
            LicenseKey = "OFFLINE-OLD",
            MachineId = Service.MachineId,
            IssuedAt = _clock.UtcNow.AddYears(-1),
            ExpiresAt = _clock.UtcNow.AddYears(5),
            Status = "active",
            SignedPayload = "file:" + Envelope("OFFLINE-OLD", "ورشة قديمة", Service.MachineId,
                _clock.UtcNow.AddYears(5))
        });
        await Db.SaveChangesAsync();

        await ActivateAsync();
        _cloud.Check = new CloudCheck(CloudLicenseStatus.Revoked, null, "ورشة النور", "annual", 10,
            _clock.UtcNow, null);
        await Service.RefreshCloudAsync();
        await Service.GetStoredLicenseAsync();

        Gate.BlockReason.Should().NotBeNull("السيريال الملغي مايترجعش لترخيص قديم بيفضل شغال");
    }

    // ===== مقاومة التلاعب =====

    [Fact]
    public async Task A_replayed_older_response_is_rejected()
    {
        await ActivateAsync();

        var stale = LicenseService.SignPayload(new LicensePayload
        {
            LicenseKey = "ALLAM-7K3M-9QRT-2WXZ",
            CustomerName = "ورشة النور",
            MachineId = Service.MachineId,
            IssuedAt = _clock.UtcNow,
            ExpiresAt = _clock.UtcNow.AddDays(300),
            Counter = 1,
            GraceDays = 10
        }, _signer);
        _cloud.Check = new CloudCheck(CloudLicenseStatus.Active, stale, "ورشة النور", "annual", 10,
            _clock.UtcNow, null);

        var result = await Service.RefreshCloudAsync();

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("license.replay");
        await Service.GetStoredLicenseAsync();
        Gate.BlockReason.Should().NotBeNull("الرد المكرر بيتعامل كتلاعب");
    }

    [Fact]
    public async Task A_tampered_licence_file_blocks_writes()
    {
        await ActivateAsync();
        var path = Store.Path;
        File.Exists(path).Should().BeTrue();

        var bytes = TestFiles.ReadAllBytes(path);
        bytes[^1] ^= 0xFF;
        File.WriteAllBytes(path, bytes);

        var stored = await Service.GetStoredLicenseAsync();

        stored.Should().BeNull();
        Service.ReadOnlyReason.Should().Contain("اتعدّل");
        Gate.BlockReason.Should().NotBeNull();
        var write = async () => await SeedCustomerAsync();
        await write.Should().ThrowAsync<LicenseWriteBlockedException>();
    }

    [Fact]
    public async Task A_clock_rollback_is_treated_as_tampering()
    {
        await ActivateAsync();
        _clock.UtcNow = _clock.UtcNow.AddDays(-30);

        await Service.GetStoredLicenseAsync();

        Service.ReadOnlyReason.Should().Contain("رجعت لورا");
        Gate.BlockReason.Should().NotBeNull();
        var write = async () => await SeedCustomerAsync();
        await write.Should().ThrowAsync<LicenseWriteBlockedException>();
    }

    [Fact]
    public async Task A_forward_clock_jump_cannot_extend_the_term_and_costs_the_offline_allowance()
    {
        await ActivateAsync(termDays: 365);

        _clock.UtcNow = _clock.UtcNow.AddDays(400);
        await Service.GetStoredLicenseAsync();

        Service.ReadOnlyReason.Should().Contain("من غير اتصال");
        Service.ReadOnlyReason.Should().NotContain("انتهى في");

        _cloud.Check = ActiveCheck();
        (await Service.RefreshCloudAsync()).IsSuccess.Should().BeTrue();
        await Service.GetStoredLicenseAsync();
        Gate.BlockReason.Should().BeNull();
    }

    [Fact]
    public async Task Deleting_the_licence_file_does_not_give_a_fresh_trial()
    {
        await ActivateAsync();
        Store.Delete();
        Store.HasActivationMarker().Should().BeTrue("العلامة مش بتتمسح مع الملف");

        var stored = await Service.GetStoredLicenseAsync();

        stored.Should().BeNull();
        Service.ReadOnlyReason.Should().Contain("مش موجودة");
        var write = async () => await SeedCustomerAsync();
        await write.Should().ThrowAsync<LicenseWriteBlockedException>(
            "مسح الملف مش بيرجّع نسخة تجريبية");

        var check = await Service.RefreshCloudAsync();
        check.Error.Code.Should().Be("license.record.missing");
    }

    // ===== أدوات =====

    private async Task ActivateAsync(int graceDays = 10, int termDays = 300)
    {
        _cloud.Activation = new CloudActivation("ALLAM-7K3M-9QRT-2WXZ", "ورشة النور", "annual", graceDays,
            Envelope("ALLAM-7K3M-9QRT-2WXZ", "ورشة النور", Service.MachineId, _clock.UtcNow.AddDays(termDays), graceDays),
            _clock.UtcNow);
        var result = await Service.ActivateSerialAsync("ALLAM-7K3M-9QRT-2WXZ");
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
    }

    private CloudCheck ActiveCheck(int termDays = 300, int graceDays = 10)
        => new(CloudLicenseStatus.Active,
            Envelope("ALLAM-7K3M-9QRT-2WXZ", "ورشة النور", Service.MachineId, _clock.UtcNow.AddDays(termDays), graceDays),
            "ورشة النور", "annual", graceDays, _clock.UtcNow, null);

    private async Task SeedCustomerAsync(string code = "T1")
    {
        Db.Customers.Add(new Customer { Code = code, Name = "عميل تجريبي" });
        await Db.SaveChangesAsync();
    }

    private sealed class FakeCloudClient : ICloudLicenseClient
    {
        public bool IsConfigured => true;
        public bool FailWithNetwork { get; set; }
        public CloudActivation? Activation { get; set; }
        public CloudCheck? Check { get; set; }

        public Task<Result<CloudActivation>> ActivateAsync(string serial, string machineId, string appVersion,
            CancellationToken cancellationToken = default)
        {
            if (FailWithNetwork)
                return Task.FromResult(Result.Failure<CloudActivation>(
                    new Error("license.network", "مفيش اتصال بسيرفر الترخيص.")));

            return Task.FromResult(Activation is null
                ? Result.Failure<CloudActivation>(new Error("license.invalid_code", "السيريال غير موجود"))
                : Result.Success(Activation));
        }

        public Task<Result<CloudCheck>> CheckAsync(string serial, string machineId, string appVersion,
            CancellationToken cancellationToken = default)
        {
            if (FailWithNetwork)
                return Task.FromResult(Result.Failure<CloudCheck>(
                    new Error("license.network", "مفيش اتصال بسيرفر الترخيص.")));

            return Task.FromResult(Check is null
                ? Result.Failure<CloudCheck>(new Error("license.invalid_code", "السيريال غير موجود"))
                : Result.Success(Check));
        }
    }

    private sealed class FixedClock : IClock
    {
        public FixedClock(DateTime utcNow) => UtcNow = utcNow;

        public DateTime UtcNow { get; set; }

        public DateOnly Today => DateOnly.FromDateTime(UtcNow);
    }

    // ===== مفتاحان موثوقان: مفتاح اللوحة القديم + مفتاح السيرفر السحابي =====

    private static string FingerprintOf(string pem)
    {
        using var key = ECDsa.Create();
        key.ImportFromPem(pem);
        return Convert.ToHexString(SHA256.HashData(key.ExportSubjectPublicKeyInfo())).ToLowerInvariant();
    }

    private static LicensePayload Payload(string machineId, DateTime expiresAt, string licenseKey)
        => new()
        {
            LicenseKey = licenseKey,
            CustomerName = "ورشة الاختبار",
            MachineId = machineId,
            IssuedAt = new DateTime(2026, 12, 25, 10, 0, 0, DateTimeKind.Utc),
            ExpiresAt = expiresAt,
            Features = "reports_export,cloud_backup",
            Counter = 1,
            GraceDays = 10
        };

    /// <summary>
    /// جهاز جديد بيستعيد نسخة: السيريال بيتحفظ في القاعدة وقت التفعيل، فشاشة التفعيل على
    /// الجهاز الجديد بتلاقيه متعبّي — التفعيل نفسه لسه بيتم على السيرفر (مكان الجهاز).
    /// </summary>
    [Fact]
    public async Task Activation_remembers_the_serial_so_a_restored_device_can_activate_in_one_click()
    {
        await Db.Database.EnsureCreatedAsync();
        _cloud.Activation = new CloudActivation("ALLAM-7K3M-9QRT-2WXZ", "ورشة النور", "annual", 10,
            Envelope("ALLAM-7K3M-9QRT-2WXZ", "ورشة النور", Service.MachineId, _clock.UtcNow.AddDays(300), 10),
            _clock.UtcNow);

        var activated = await Service.ActivateSerialAsync("ALLAM-7K3M-9QRT-2WXZ");
        activated.IsSuccess.Should().BeTrue(activated.IsFailure ? activated.Error.Message : string.Empty);

        (await Service.StoredSerialAsync()).Should().Be("ALLAM-7K3M-9QRT-2WXZ");
    }

    [Fact]
    public async Task A_failed_activation_message_carries_the_serial_for_support()
    {
        await Db.Database.EnsureCreatedAsync();
        _cloud.Activation = null;

        var failed = await Service.ActivateSerialAsync("ALLAM-0000-0000-0000");
        failed.IsFailure.Should().BeTrue();
        failed.Error.Message.Should().Contain("ALLAM-0000-0000-0000");
    }

    [Fact]
    public void The_app_trusts_both_the_panel_key_and_the_server_key()
    {
        var trusted = LicenseKeys.TrustedPublicKeys();
        trusted.Should().HaveCountGreaterThanOrEqualTo(2);

        var fingerprints = trusted.Select(FingerprintOf).ToList();
        fingerprints.Should().OnlyHaveUniqueItems();
        fingerprints.Should().Contain("8ba5814323f3442c8c93fabbaf78347ba7fba95097fb9966d67a59ef0f259c87",
            "مفتاح اللوحة القديم لازم يفضل موثوق عشان ملفات الترخيص اللي اتولدت بيه");
        fingerprints.Should().Contain("bc1ae159d2f40397dd7f76d6c3aa24f6337910cf62fce6267356316478512f2b",
            "مفتاح السيرفر السحابي لازم يكون موثوق");
    }

    [Fact]
    public void An_envelope_signed_by_the_server_key_verifies_and_one_from_an_unknown_key_is_rejected()
    {
        using var serverKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var strangerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        const string machineId = "A1B2C3D4E5F60718";
        var expiresAt = new DateTime(2027, 12, 25, 23, 59, 59, DateTimeKind.Utc);

        var trustedKeys = new[]
        {
            _signer.ExportSubjectPublicKeyInfoPem(),
            serverKey.ExportSubjectPublicKeyInfoPem()
        };

        var signedByServer = LicenseService.SignPayload(Payload(machineId, expiresAt, "ALLAM-SRV1-0000-0000"), serverKey);
        var serverResult = LicenseService.VerifyEnvelope(signedByServer, trustedKeys, machineId);
        serverResult.IsSuccess.Should().BeTrue("مظروف موقّع بمفتاح السيرفر لازم يتحقق");
        serverResult.Value.LicenseKey.Should().Be("ALLAM-SRV1-0000-0000");

        var signedByPanel = LicenseService.SignPayload(Payload(machineId, expiresAt, "ALLAM-PANL-0000-0000"), _signer);
        LicenseService.VerifyEnvelope(signedByPanel, trustedKeys, machineId).IsSuccess
            .Should().BeTrue("مظروف موقّع بمفتاح اللوحة القديم لازم يفضل شغال");

        var signedByStranger = LicenseService.SignPayload(Payload(machineId, expiresAt, "ALLAM-BAD1-0000-0000"), strangerKey);
        var strangerResult = LicenseService.VerifyEnvelope(signedByStranger, trustedKeys, machineId);
        strangerResult.IsFailure.Should().BeTrue("مفتاح مش في قائمة الثقة لازم يترفض");
        strangerResult.Error.Code.Should().Be("license.signature");

        // نفس المظروف على جهاز تاني لسه بيترفض حتى بمفتاح السيرفر.
        LicenseService.VerifyEnvelope(signedByServer, trustedKeys, "OTHER-MACHINE-01").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void An_activation_code_signed_by_the_server_key_verifies_and_an_unknown_key_is_rejected()
    {
        using var serverKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var strangerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        const string machineId = "A1B2C3D4E5F60718";
        var now = new DateTime(2027, 1, 10, 9, 0, 0, DateTimeKind.Utc);
        var expiresAt = new DateTime(2027, 12, 25, 23, 59, 59, DateTimeKind.Utc);

        var trustedKeys = new[]
        {
            _signer.ExportSubjectPublicKeyInfoPem(),
            serverKey.ExportSubjectPublicKeyInfoPem()
        };

        var fromServer = LicenseCode.Generate(machineId, expiresAt, 1, serverKey);
        LicenseCode.Verify(fromServer, new[] { machineId }, now, trustedKeys).IsSuccess
            .Should().BeTrue("كود موقّع بمفتاح السيرفر لازم يتحقق");

        var fromPanel = LicenseCode.Generate(machineId, expiresAt, 1, _signer);
        LicenseCode.Verify(fromPanel, new[] { machineId }, now, trustedKeys).IsSuccess
            .Should().BeTrue("كود موقّع بمفتاح اللوحة القديم لازم يفضل شغال");

        var fromStranger = LicenseCode.Generate(machineId, expiresAt, 1, strangerKey);
        var rejected = LicenseCode.Verify(fromStranger, new[] { machineId }, now, trustedKeys);
        rejected.IsFailure.Should().BeTrue("كود بمفتاح مش موثوق لازم يترفض");
        rejected.Error.Code.Should().Be("license.code.signature");
    }
}
