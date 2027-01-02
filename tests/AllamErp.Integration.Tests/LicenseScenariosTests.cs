using System.Globalization;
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
/// سيناريوهات حماية الترخيص التسعة (طلب محمد، ٣٠ ديسمبر ٢٠٢٦): كل سيناريو هنا بيشتغل
/// من مدخل التطبيق الحقيقي (LicenseService) بنفس المفتاح والتحقق، وبيتأكد إن النتيجة
/// إما شغل صح أو رفض واضح — مش تعليق ولا قفل بعد أيام.
///
/// الجدول الكامل والنتيجة قبل/بعد في docs/Licensing-Hardening.md.
/// </summary>
public sealed class LicenseScenariosTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"allam-erp-scn-{Guid.NewGuid():N}.db");
    private readonly string _recordPath = Path.Combine(Path.GetTempPath(), $"allam-erp-scn-rec-{Guid.NewGuid():N}.dat");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;
    private readonly FixedClock _clock = new(new DateTime(2027, 2, 1, 8, 0, 0, DateTimeKind.Utc));
    private readonly FakeCloud _cloud = new();
    private readonly ECDsa _signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly InMemoryMarkerStore _markers = new();
    private long _counter;

    public LicenseScenariosTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_dbPath}");
        services.AddSingleton<IClock>(_clock);
        services.AddSingleton<ICloudLicenseClient>(_cloud);
        var recordStore = new LicenseRecordStore(_recordPath,
            new AesGcmLicenseRecordProtector(RandomNumberGenerator.GetBytes(32)))
        {
            // علامات الجهاز في الذاكرة: كل تست معزول تمامًا عن غيره وعن جهاز التشغيل.
            MarkerStore = _markers
        };
        services.AddSingleton(recordStore);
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
        foreach (var path in new[] { _dbPath, _recordPath, _recordPath + ".marker", _recordPath + ".trial",
                     _recordPath + ".trialmarker", _recordPath + ".key" })
        {
            try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { }
        }
    }

    private AppDbContext Db => _scope.ServiceProvider.GetRequiredService<AppDbContext>();
    private LicenseService Service => (LicenseService)_scope.ServiceProvider.GetRequiredService<ILicenseService>();
    private LicenseWriteGate Gate => _scope.ServiceProvider.GetRequiredService<LicenseWriteGate>();
    private LicenseRecordStore Store => _scope.ServiceProvider.GetRequiredService<LicenseRecordStore>();

    private string Envelope(string key, string machineId, DateTime expiresAt, int graceDays = 10,
        string customer = "ورشة النور")
        => LicenseService.SignPayload(new LicensePayload
        {
            LicenseKey = key,
            CustomerName = customer,
            MachineId = machineId,
            IssuedAt = _clock.UtcNow,
            ExpiresAt = expiresAt,
            Features = "reports_export",
            Counter = ++_counter,
            GraceDays = graceDays
        }, _signer);

    private async Task ActivateAsync(string serial = "ALLAM-7K3M-9QRT-2WXZ", int graceDays = 10, int termDays = 300)
    {
        _cloud.Activation = new CloudActivation(serial, "ورشة النور", "annual", graceDays,
            Envelope(serial, Service.MachineId, _clock.UtcNow.AddDays(termDays), graceDays), _clock.UtcNow);
        var result = await Service.ActivateSerialAsync(serial);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
    }

    private async Task SeedCustomerAsync(string code = "T1")
    {
        Db.Customers.Add(new Customer { Code = code, Name = "عميل تجريبي" });
        await Db.SaveChangesAsync();
    }

    // ===== ١) تنشيط بسيريال صحيح، ومرة تانية على نفس الجهاز =====

    [Fact]
    public async Task Scenario1_the_same_serial_activates_twice_on_the_same_device()
    {
        await ActivateAsync();
        var first = Store.Load()!.Counter;

        await ActivateAsync();
        var second = Store.Load()!;

        second.Counter.Should().BeGreaterThan(first, "كل مظروف جديد بياخد عدّاد أكبر");
        Service.ReadOnlyReason.Should().BeNull();
        Gate.BlockReason.Should().BeNull();
        (await Service.GetStoredLicenseAsync()).Should().NotBeNull();
        await SeedCustomerAsync();
        (await Db.Customers.CountAsync()).Should().Be(1, "الكتابة شغالة بعد التفعيل التاني");
    }

    // ===== ٢) نفس السيريال على جهاز تاني =====

    [Fact]
    public async Task Scenario2_the_same_serial_on_another_device_is_refused_with_a_clear_message()
    {
        _cloud.Activation = null;
        _cloud.ActivateFailure = new Error("license.device_limit",
            "السيريال مربوط بعدد أجهزة (1) — المالك يفكّ ربط جهاز قديم الأول");

        var result = await Service.ActivateSerialAsync("ALLAM-7K3M-9QRT-2WXZ");

        result.IsFailure.Should().BeTrue();
        result.Error.Message.Should().Contain("جهاز", "الرسالة لازم تقول إن السيريال مربوط بجهاز تاني");
        Store.Load().Should().BeNull("مفيش سجل ترخيص بيتحفظ لما التفعيل يترفض");
    }

    // ===== ٣) نسخ القاعدة أو مجلد البرنامج لجهاز تاني =====

    [Fact]
    public async Task Scenario3_a_licence_record_copied_to_another_machine_is_refused_immediately()
    {
        await ActivateAsync();
        var bytes = File.ReadAllBytes(_recordPath);

        // جهاز تاني = حامي مختلف (DPAPI بنطاق الجهاز على ويندوز) — الملف مش هيتفك.
        var otherStore = new LicenseRecordStore(_recordPath,
            new AesGcmLicenseRecordProtector(RandomNumberGenerator.GetBytes(32)));
        otherStore.Invoking(s => s.Load()).Should().Throw<LicenseRecordTamperedException>();

        // ونفس الشيء لو الحامي بتاع الجهاز التاني بدّل الملف: التطبيق بيقفل الكتابة على طول.
        File.WriteAllBytes(_recordPath, bytes.Select((b, i) => i == bytes.Length - 1 ? (byte)(b ^ 0xFF) : b).ToArray());
        (await Service.GetStoredLicenseAsync()).Should().BeNull();
        Service.ReadOnlyReason.Should().Contain("اتعدّل");
        Gate.BlockReason.Should().NotBeNull();
        var write = async () => await SeedCustomerAsync();
        await write.Should().ThrowAsync<LicenseWriteBlockedException>("القفل فوري مش بعد أيام");
    }

    [Fact]
    public async Task Scenario3b_a_database_copied_to_another_machine_does_not_get_a_fresh_trial()
    {
        // الجهاز اللي القاعدة اتولدت عليه اتسجل جواها.
        await Service.GetStoredLicenseAsync();
        var owner = await Db.AppSettings.AsNoTracking()
            .Where(s => s.Key == "license.databaseMachine").Select(s => s.Value).FirstAsync();
        owner.Should().Be(Service.MachineId);

        // نفس القاعدة على جهاز تاني (مفيش ملف ترخيص ولا علامة تفعيل على الجهاز الجديد).
        await Db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE [AppSettings] SET [Value] = {"FOREIGN-MACHINE-0001"} WHERE [Key] = {"license.databaseMachine"}");

        (await Service.GetStoredLicenseAsync()).Should().BeNull();
        Service.ReadOnlyReason.Should().Contain("قاعدة البيانات دي شغالة على جهاز تاني");
        var write = async () => await SeedCustomerAsync();
        await write.Should().ThrowAsync<LicenseWriteBlockedException>();
    }

    // ===== ٤) النت مقطوع بعد التنشيط =====

    [Fact]
    public async Task Scenario4_offline_inside_the_grace_works_and_after_it_the_message_is_clear()
    {
        await ActivateAsync(graceDays: 10);
        _cloud.FailWithNetwork = true;

        _clock.UtcNow = _clock.UtcNow.AddDays(9);
        (await Service.RefreshCloudAsync()).IsFailure.Should().BeTrue("مفيش نت");
        Service.ReadOnlyReason.Should().BeNull("جوه المهلة البرنامج شغال عادي");
        Gate.BlockReason.Should().BeNull();

        _clock.UtcNow = _clock.UtcNow.AddDays(2);
        (await Service.RefreshCloudAsync()).IsFailure.Should().BeTrue();
        Service.ReadOnlyReason.Should().Contain("من غير اتصال", "بعد المهلة رسالة واضحة مش تعليق");
        Service.ReadOnlyReason.Should().Contain("البيانات كلها موجودة");
        Gate.BlockReason.Should().NotBeNull();

        _cloud.FailWithNetwork = false;
        _cloud.Check = new CloudCheck(CloudLicenseStatus.Active,
            Envelope("ALLAM-7K3M-9QRT-2WXZ", Service.MachineId, _clock.UtcNow.AddDays(300)),
            "ورشة النور", "annual", 10, _clock.UtcNow, null);
        (await Service.RefreshCloudAsync()).IsSuccess.Should().BeTrue();
        Service.ReadOnlyReason.Should().BeNull("رجوع النت بيفك القفل تلقائي");
    }

    // ===== ٥) تعديل ساعة الجهاز =====

    [Fact]
    public async Task Scenario5_a_clock_change_never_extends_the_licence()
    {
        await ActivateAsync(termDays: 30);

        // لورا: تلاعب، والكتابة تتقفل.
        _clock.UtcNow = _clock.UtcNow.AddDays(-20);
        await Service.GetStoredLicenseAsync();
        Service.ReadOnlyReason.Should().Contain("رجعت لورا");

        // لقدام: بيستهلك مهلة الأوفلاين ومش بيمدّد المدة.
        _clock.UtcNow = new DateTime(2027, 2, 1, 8, 0, 0, DateTimeKind.Utc).AddDays(45);
        await Service.GetStoredLicenseAsync();
        Service.ReadOnlyReason.Should().NotBeNull();
        Service.ReadOnlyReason.Should().NotContain("انتهى في 2099");
    }

    // ===== ٦) سيريال ملغي / منتهي / جهاز مفكوك من السيرفر =====

    [Fact]
    public async Task Scenario6_a_revoked_or_expired_serial_from_the_server_locks_writes()
    {
        await ActivateAsync();

        _cloud.Check = new CloudCheck(CloudLicenseStatus.Revoked, null, "ورشة النور", "annual", 10,
            _clock.UtcNow, "السيريال ملغي");
        await Service.RefreshCloudAsync();
        Service.ReadOnlyReason.Should().Contain("ملغي");
        Gate.BlockReason.Should().NotBeNull();
    }

    [Fact]
    public async Task Scenario6b_a_device_unbound_from_the_panel_locks_at_once_not_after_the_grace()
    {
        await ActivateAsync();
        _cloud.CheckFailure = new Error("license.device_deactivated", "الجهاز ده اتفكّ ربطه من السيريال — كلّم المالك");

        var result = await Service.RefreshCloudAsync();

        result.IsFailure.Should().BeTrue();
        Store.Load()!.Status.Should().Be("unbound");
        Service.ReadOnlyReason.Should().Contain("اتفكّ ربطه");
        Gate.BlockReason.Should().NotBeNull("رفض السيرفر نهائي — مش مهلة أوفلاين");
        var write = async () => await SeedCustomerAsync();
        await write.Should().ThrowAsync<LicenseWriteBlockedException>();
    }

    [Fact]
    public async Task Scenario6c_a_serial_deleted_from_the_server_locks_at_once()
    {
        await ActivateAsync();
        _cloud.CheckFailure = new Error("license.invalid_code", "السيريال غير موجود");

        (await Service.RefreshCloudAsync()).IsFailure.Should().BeTrue();

        Store.Load()!.Status.Should().Be("revoked");
        Gate.BlockReason.Should().NotBeNull();
    }

    // ===== ٧) حذف ملفات الترخيص المحلية =====

    [Fact]
    public async Task Scenario7_deleting_the_local_licence_files_requires_reactivation()
    {
        await ActivateAsync();
        Store.Delete();
        Store.HasActivationMarker().Should().BeTrue("العلامة في الريجستري مش بتتمسح مع الملف");

        (await Service.GetStoredLicenseAsync()).Should().BeNull();
        Service.ReadOnlyReason.Should().Contain("مش موجودة");
        var write = async () => await SeedCustomerAsync();
        await write.Should().ThrowAsync<LicenseWriteBlockedException>();

        (await Service.RefreshCloudAsync()).Error.Code.Should().Be("license.record.missing");
    }

    // ===== ٨) النسخة التجريبية =====

    [Fact]
    public async Task Scenario8_the_trial_ends_and_locks_writes()
    {
        (await Service.GetStoredLicenseAsync()).Should().BeNull();
        Service.TrialDaysLeft.Should().Be(14);
        await SeedCustomerAsync();

        _clock.UtcNow = _clock.UtcNow.AddDays(15);
        await Service.GetStoredLicenseAsync();

        Service.TrialDaysLeft.Should().Be(0);
        Service.ReadOnlyReason.Should().Contain("انتهت مدة التجربة");
        var write = async () => await SeedCustomerAsync("T2");
        await write.Should().ThrowAsync<LicenseWriteBlockedException>();
    }

    [Fact]
    public async Task Scenario8b_deleting_or_corrupting_the_trial_file_does_not_restart_the_trial()
    {
        await Service.GetStoredLicenseAsync();
        var started = Store.TrialStartUtc();
        started.Should().NotBeNull();

        // مسح الملف: العلامة على مستوى الجهاز بتفضل.
        File.Delete(Store.TrialPath);
        Store.TrialStartUtc().Should().Be(started!.Value, "مسح ملف التجربة مش بيبدأ تجربة جديدة");

        // ملف تالف: التجربة بتكمل من العلامة (يوم واحد عدّى)، مش من الأول.
        File.WriteAllBytes(Store.TrialPath, new byte[] { 1, 2, 3, 4 });
        _clock.UtcNow = _clock.UtcNow.AddDays(1);
        await Service.GetStoredLicenseAsync();
        Service.TrialDaysLeft.Should().Be(13, "ملف تجربة اتعبث فيه مايفتحش تجربة جديدة");

        // وبعد ١٤ يوم من البداية الحقيقية بتقفل.
        _clock.UtcNow = started.Value.AddDays(15);
        await Service.GetStoredLicenseAsync();
        Service.ReadOnlyReason.Should().Contain("انتهت مدة التجربة");
    }

    // ===== ٩) تغيير بصمة الجهاز لعميل شرعي =====

    [Fact]
    public async Task Scenario9_a_hardware_change_inside_the_candidate_set_keeps_the_licence_working()
    {
        var candidates = MachineFingerprint.Candidates();
        candidates.Should().HaveCountGreaterThan(1, "البصمة عندها بدائل مقبولة لتغيير كارت شبكة أو اسم الجهاز");

        // ترخيص متولد على بصمة بديلة (زي جهاز اتغير اسمه) لازم يشتغل من غير إعادة تفعيل.
        var alternate = candidates[^1];
        _cloud.Activation = new CloudActivation("ALLAM-7K3M-9QRT-2WXZ", "ورشة النور", "annual", 10,
            Envelope("ALLAM-7K3M-9QRT-2WXZ", alternate, _clock.UtcNow.AddDays(300)), _clock.UtcNow);

        var result = await Service.ActivateSerialAsync("ALLAM-7K3M-9QRT-2WXZ");

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        Service.ReadOnlyReason.Should().BeNull();
        Gate.BlockReason.Should().BeNull();
    }

    // ===== ٥ب) تصحيح الساعة بعد الرجوع: القفل لازم يتفكّ لوحده =====

    [Fact]
    public async Task Scenario5b_correcting_the_clock_after_a_rollback_restores_writes()
    {
        await ActivateAsync(termDays: 300);

        _clock.UtcNow = _clock.UtcNow.AddDays(-20);
        await Service.GetStoredLicenseAsync();
        Service.ReadOnlyReason.Should().Contain("رجعت لورا");

        // العميل ظبط تاريخ الجهاز تاني (سفر أو توقيت) وأعاد تشغيل البرنامج.
        _clock.UtcNow = _clock.UtcNow.AddDays(20).AddMinutes(1);
        await Service.GetStoredLicenseAsync();

        Service.ReadOnlyReason.Should().BeNull("تصحيح الساعة لازم يفكّ القفل من غير تدخّل دعم");
        Gate.BlockReason.Should().BeNull();
        await SeedCustomerAsync();
        (await Db.Customers.CountAsync()).Should().Be(1, "الكتابة لازم ترجع بعد تصحيح الساعة");
    }

    // ===== ٧ب) إعادة التفعيل بعد مسح ملفات الترخيص =====

    [Fact]
    public async Task Scenario7b_reactivating_after_deleting_the_files_restores_writes_at_once()
    {
        await ActivateAsync();
        Store.Delete();
        (await Service.GetStoredLicenseAsync()).Should().BeNull();
        Service.ReadOnlyReason.Should().Contain("مش موجودة");

        await ActivateAsync();

        Service.ReadOnlyReason.Should().BeNull("التفعيل التاني بنفس السيريال لازم يفكّ القفل فورًا");
        Gate.BlockReason.Should().BeNull();
        await SeedCustomerAsync();
        (await Db.Customers.CountAsync()).Should().Be(1, "الكتابة لازم ترجع بعد إعادة التفعيل");
    }

    // ===== ١٣) مسح ملفات الترخيص والعلامات بعد التفعيل مش بيرجّع تجربة =====

    [Fact]
    public async Task Scenario13_deleting_the_licence_files_and_markers_after_activation_does_not_grant_a_trial()
    {
        await ActivateAsync();

        // عميل مفعّل مسح ملف الترخيص **وكمان** قيمة الريجستري (مش محتاج أدمن على HKCU).
        Store.Delete();
        _markers.Clear();

        (await Service.GetStoredLicenseAsync()).Should().BeNull();
        Service.TrialDaysLeft.Should().Be(0, "الجهاز اتفعّل قبل كده — مفيش تجربة ١٤ يوم جديدة");
        Gate.BlockReason.Should().NotBeNull();

        var write = async () => await SeedCustomerAsync();
        await write.Should().ThrowAsync<LicenseWriteBlockedException>();
    }

    // ===== ١٤) بداية تجربة متزوّرة في المستقبل مش بتفتح تجربة أبدية =====

    [Fact]
    public async Task Scenario14_a_trial_start_dated_in_the_future_does_not_create_an_endless_trial()
    {
        (await Service.GetStoredLicenseAsync()).Should().BeNull();

        // عميل عدّل بداية التجربة في القاعدة (أو في الريجستري) لتاريخ بعيد.
        var farFuture = _clock.UtcNow.AddYears(20).ToString("O", CultureInfo.InvariantCulture);
        await Db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE [AppSettings] SET [Value] = {farFuture} WHERE [Key] = {"license.trialStartUtc"}");

        await Service.GetStoredLicenseAsync();
        Service.TrialDaysLeft.Should().Be(14, "البداية المستقبلية بتتقصّر على النهاردة، مش بتفتح تجربة أبدية");

        _clock.UtcNow = _clock.UtcNow.AddDays(15);
        await Service.GetStoredLicenseAsync();
        Service.TrialDaysLeft.Should().Be(0);
        var write = async () => await SeedCustomerAsync();
        await write.Should().ThrowAsync<LicenseWriteBlockedException>();
    }

    // ===== ١٠) صف ترخيص بتوقيع مش سليم: يقفل الكتابة، مش يفتحها =====

    [Fact]
    public async Task Scenario10_a_licence_row_with_a_broken_signature_locks_writes_instead_of_opening_them()
    {
        // عميل عنده ترخيص منتهي/مش ساري، فتح القاعدة ومسح الحمولة الموقّعة من صف الترخيص.
        // قبل الإصلاح: السجل كان بيترفض ويرجع null وبوابب الكتابة تفضل مفتوحة — يعني كتابة كاملة بلا ترخيص.
        Db.Licenses.Add(new LicenseRecord
        {
            LicenseKey = "ALLAM-BROKEN-0000",
            MachineId = Service.MachineId,
            IssuedAt = _clock.UtcNow.AddYears(-1),
            ExpiresAt = _clock.UtcNow.AddYears(5),
            Status = "active",
            SignedPayload = "file:"
        });
        await Db.SaveChangesAsync();

        (await Service.GetStoredLicenseAsync()).Should().BeNull();
        Service.ReadOnlyReason.Should().NotBeNullOrWhiteSpace("لازم رسالة واضحة للعميل");
        Gate.BlockReason.Should().NotBeNull("سجل مش سليم = تلاعب، والكتابة تتقفل");

        var write = async () => await SeedCustomerAsync();
        await write.Should().ThrowAsync<LicenseWriteBlockedException>();
    }

    // ===== ١١) كود تفعيل جهاز تاني بيتحقق بالبصمة المحفوظة جوه صف الترخيص =====

    [Fact]
    public async Task Scenario11_a_code_licence_copied_with_the_database_does_not_work_on_another_machine()
    {
        // الترخيص الأوفلاين: الكود مربوط ببصمة الجهاز اللي اتصدر له، والصف في القاعدة بيحفظ
        // نفس البصمة. لما التحقق كان بياخد بصمة الصف كمان، نسخ مجلد البرنامج (القاعدة + صف
        // الترخيص) على جهاز تاني كان بيتحقق بنجاح — يعني كود واحد على أي عدد أجهزة.
        const string foreignMachine = "FOREIGN-MACHINE-0001";
        var code = LicenseCode.Generate(foreignMachine, _clock.UtcNow.AddDays(300), 1, _signer);

        Db.Licenses.Add(new LicenseRecord
        {
            LicenseKey = LicenseCode.Normalize(code),
            MachineId = foreignMachine,
            IssuedAt = _clock.UtcNow,
            ExpiresAt = _clock.UtcNow.AddDays(300),
            Status = "active",
            SignedPayload = "code:" + code
        });
        await Db.SaveChangesAsync();

        (await Service.GetStoredLicenseAsync()).Should().BeNull("الكود لجهاز تاني، مش للجهاز ده");
        Gate.BlockReason.Should().NotBeNull();
        var write = async () => await SeedCustomerAsync();
        await write.Should().ThrowAsync<LicenseWriteBlockedException>();
    }

    // ===== ١٢) مسح علامات التجربة المحلية مش بيرجّع ١٤ يوم جديدة =====

    [Fact]
    public async Task Scenario12_clearing_the_trial_marker_and_file_does_not_restart_the_trial()
    {
        (await Service.GetStoredLicenseAsync()).Should().BeNull();
        Service.TrialDaysLeft.Should().Be(14);

        // مستخدم مسح ملف التجربة وقيمة الريجستري (على ويندوز: HKCU) عشان ياخد تجربة جديدة.
        File.Delete(Store.TrialPath);
        _markers.Clear();

        _clock.UtcNow = _clock.UtcNow.AddDays(2);
        await Service.GetStoredLicenseAsync();

        Service.TrialDaysLeft.Should().Be(12, "بداية التجربة محفوظة في القاعدة كمان، فالمسح مش بيرجّعها من الأول");
    }

    private sealed class FakeCloud : ICloudLicenseClient
    {
        public bool IsConfigured => true;
        public bool FailWithNetwork { get; set; }
        public CloudActivation? Activation { get; set; }
        public CloudCheck? Check { get; set; }
        public Error? ActivateFailure { get; set; }
        public Error? CheckFailure { get; set; }

        public Task<Result<CloudActivation>> ActivateAsync(string serial, string machineId, string appVersion,
            CancellationToken cancellationToken = default)
        {
            if (FailWithNetwork)
                return Task.FromResult(Result.Failure<CloudActivation>(
                    new Error("license.network", "مفيش اتصال بسيرفر الترخيص.")));
            if (ActivateFailure is not null)
                return Task.FromResult(Result.Failure<CloudActivation>(ActivateFailure));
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
            if (CheckFailure is not null)
                return Task.FromResult(Result.Failure<CloudCheck>(CheckFailure));
            return Task.FromResult(Check is null
                ? Result.Failure<CloudCheck>(new Error("license.invalid_code", "السيريال غير موجود"))
                : Result.Success(Check));
        }
    }

    /// <summary>علامات الجهاز في الذاكرة — كل تست بياخد واحدة جديدة.</summary>
    private sealed class InMemoryMarkerStore : ILicenseMarkerStore
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

        public string? Get(string name) => _values.TryGetValue(name, out var value) ? value : null;

        public void Set(string name, string value) => _values[name] = value;

        /// <summary>مسح كل العلامات — بيحاكي مستخدم مسح قيم الريجستري.</summary>
        public void Clear() => _values.Clear();
    }

    private sealed class FixedClock : IClock
    {
        public FixedClock(DateTime utcNow) => UtcNow = utcNow;

        public DateTime UtcNow { get; set; }

        public DateOnly Today => DateOnly.FromDateTime(UtcNow);
    }
}
