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
/// ضغط على مسار الترخيص: كل حالة لازم تسيب النظام في وضع **معروف** (شغال أو قراءة فقط)
/// والبيانات سليمة. وكمان وضع القراءة لازم يمنع **كل** أنواع الكتابة، مش بعضها.
/// </summary>
public sealed class LicenseStressTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"allam-stress-{Guid.NewGuid():N}.db");
    private readonly string _recordPath = Path.Combine(Path.GetTempPath(), $"allam-stress-rec-{Guid.NewGuid():N}.dat");
    private readonly InMemoryMarkerStore _markers = new();
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;
    private readonly FixedClock _clock = new(new DateTime(2027, 5, 1, 10, 0, 0, DateTimeKind.Utc));
    private readonly FakeCloud _cloud = new();
    private readonly ECDsa _signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private long _counter;
    private const string Serial = "ALLAM-STR3-SS01-TEST";

    public LicenseStressTests()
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
        foreach (var pattern in new[] { _dbPath, _recordPath })
        {
            foreach (var path in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(pattern) + "*"))
            {
                try { File.Delete(path); } catch (IOException) { }
            }
        }
    }

    private AppDbContext Db => _scope.ServiceProvider.GetRequiredService<AppDbContext>();
    private LicenseService Service => (LicenseService)_scope.ServiceProvider.GetRequiredService<ILicenseService>();
    private LicenseWriteGate Gate => _scope.ServiceProvider.GetRequiredService<LicenseWriteGate>();

    private string Envelope(DateTime expiresAt, int graceDays = 10, string? machineId = null)
        => LicenseService.SignPayload(new LicensePayload
        {
            LicenseKey = Serial,
            CustomerName = "ورشة الضغط",
            MachineId = machineId ?? Service.MachineId,
            IssuedAt = _clock.UtcNow,
            ExpiresAt = expiresAt,
            Features = "reports_export",
            Counter = ++_counter,
            GraceDays = graceDays
        }, _signer);

    private async Task ActivateAsync(int termDays = 300)
    {
        _cloud.Activation = new CloudActivation(Serial, "ورشة الضغط", "annual", 10,
            Envelope(_clock.UtcNow.AddDays(termDays)), _clock.UtcNow);
        var result = await Service.ActivateSerialAsync(Serial);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
    }

    // ===== ١) نفس السيريال على جهازين =====

    [Fact]
    public async Task A_serial_used_on_two_devices_leaves_the_first_device_working()
    {
        await ActivateAsync();
        var before = Service.ReadOnlyReason;
        before.Should().BeNull();

        // الجهاز التاني بيترفض من السيرفر — والجهاز الأول مابيتأثرش خالص.
        _cloud.Activation = null;
        _cloud.ActivateFailure = new Error("device_limit",
            "السيريال ALLAM-STR3-SS01-TEST مسموح له بـ1 جهاز، والمستخدم حاليًا 1.");
        var second = await Service.ActivateSerialAsync(Serial);
        second.IsFailure.Should().BeTrue();
        second.Error.Message.Should().Contain("جهاز");

        await Service.GetStoredLicenseAsync();
        Service.ReadOnlyReason.Should().BeNull("جهاز تاني حاول يتفعّل — ده مايقفلش جهاز العميل الشغال");
        await SeedCustomerAsync();
        (await Db.Customers.CountAsync()).Should().Be(1);
    }

    // ===== ٢) سيريال منتهي =====

    [Fact]
    public async Task An_expired_serial_is_read_only_and_nothing_is_lost()
    {
        await ActivateAsync(termDays: 30);
        await SeedCustomerAsync("BEFORE");
        _cloud.Check = new CloudCheck(CloudLicenseStatus.Expired, null, "ورشة الضغط", "annual", 10,
            _clock.UtcNow, "انتهى");
        _clock.UtcNow = _clock.UtcNow.AddDays(31);
        (await Service.RefreshCloudAsync()).IsSuccess.Should().BeTrue();
        await Service.GetStoredLicenseAsync();

        Gate.BlockReason.Should().NotBeNull();
        var write = async () => await SeedCustomerAsync("AFTER");
        await write.Should().ThrowAsync<LicenseWriteBlockedException>();
        (await Db.Customers.AsNoTracking().CountAsync()).Should().Be(1, "البيانات اللي قبل الانتهاء سليمة");
    }

    // ===== ٣) سيريال ملغي من اللوحة =====

    [Fact]
    public async Task A_serial_revoked_from_the_panel_locks_without_touching_data()
    {
        await ActivateAsync();
        await SeedCustomerAsync();
        _cloud.Check = new CloudCheck(CloudLicenseStatus.Revoked, null, "ورشة الضغط", "annual", 10,
            _clock.UtcNow, "ملغي");
        (await Service.RefreshCloudAsync()).IsSuccess.Should().BeTrue();
        await Service.GetStoredLicenseAsync();

        Service.ReadOnlyReason.Should().Contain("ملغي");
        (await Db.Customers.AsNoTracking().CountAsync()).Should().Be(1);
    }

    // ===== ٤) الجهاز اتغيّر الهاردوير بتاعه =====

    [Fact]
    public async Task A_hardware_change_that_stays_inside_the_candidate_set_keeps_working()
    {
        // الترخيص متولّد على بصمة بديلة للجهاز (زي ما بيحصل بعد تغيير كارت شبكة أو اسم جهاز).
        var alternate = MachineFingerprint.Candidates().Last();
        _cloud.Activation = new CloudActivation(Serial, "ورشة الضغط", "annual", 10,
            Envelope(_clock.UtcNow.AddDays(300), machineId: alternate), _clock.UtcNow);

        var result = await Service.ActivateSerialAsync(Serial);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        Service.ReadOnlyReason.Should().BeNull();
        await SeedCustomerAsync();
        (await Db.Customers.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task A_licence_for_a_foreign_machine_is_refused_and_leaves_no_record()
    {
        _cloud.Activation = new CloudActivation(Serial, "ورشة الضغط", "annual", 10,
            Envelope(_clock.UtcNow.AddDays(300), machineId: "FOREIGN-HARDWARE-0001"), _clock.UtcNow);

        var result = await Service.ActivateSerialAsync(Serial);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("license.machine");
        _scope.ServiceProvider.GetRequiredService<LicenseRecordStore>().Load().Should().BeNull(
            "الترخيص المرفوض مايتسجلش على الجهاز");
    }

    // ===== ٥) النت قطع في نص التفعيل =====

    [Fact]
    public async Task Network_cut_during_activation_leaves_a_known_state_and_no_half_licence()
    {
        _cloud.FailWithNetwork = true;

        var result = await Service.ActivateSerialAsync(Serial);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("license.network");
        _scope.ServiceProvider.GetRequiredService<LicenseRecordStore>().Load().Should().BeNull(
            "تفعيل فشل في النص مايسيبش سجل ناقص");
        await Service.GetStoredLicenseAsync();
        Service.CloudSummary.Should().BeNull();

        // ولو كان فيه ترخيص شغال قبل كده، قطع النت في نص التفعيل مايوقفوش.
        _cloud.FailWithNetwork = false;
        await ActivateAsync();
        _cloud.FailWithNetwork = true;
        (await Service.ActivateSerialAsync(Serial)).IsFailure.Should().BeTrue();
        await Service.GetStoredLicenseAsync();
        Service.ReadOnlyReason.Should().BeNull("الترخيص الشغال مايتأثرش بمحاولة فاشلة");
        await SeedCustomerAsync();
        (await Db.Customers.CountAsync()).Should().Be(1);
    }

    // ===== ٦) وضع القراءة بيمنع كل أنواع الكتابة =====

    [Fact]
    public async Task Read_only_mode_blocks_every_kind_of_write_not_just_some()
    {
        // ندخل وضع القراءة بحالة معروفة: سيريال ملغي.
        await ActivateAsync();
        _cloud.Check = new CloudCheck(CloudLicenseStatus.Revoked, null, "ورشة الضغط", "annual", 10,
            _clock.UtcNow, "ملغي");
        await Service.RefreshCloudAsync();
        await Service.GetStoredLicenseAsync();
        Gate.BlockReason.Should().NotBeNull();

        // كل نوع كتابة بيتحاول لوحده، وكل واحد لازم يترفض.
        var writes = new (string What, Func<Task> Write)[]
        {
            ("عميل", () => { Db.Customers.Add(new Customer { Code = "X1", Name = "عميل" }); return Db.SaveChangesAsync(); }),
            ("صنف", () => { Db.Items.Add(new Item { Sku = "I1", Name = "صنف" }); return Db.SaveChangesAsync(); }),
            ("فاتورة", () => { Db.Invoices.Add(new Invoice { InvoiceNumber = "INV-1", CustomerId = 1, InvoiceDate = new DateOnly(2027, 5, 1) }); return Db.SaveChangesAsync(); }),
            ("مخزون", () => { Db.StockMovements.Add(new StockMovement { ItemId = 1, WarehouseId = 1, Qty = 1 }); return Db.SaveChangesAsync(); }),
            ("پيرول", () => { Db.PayrollRuns.Add(new PayrollRun { Month = "2027-05" }); return Db.SaveChangesAsync(); }),
            ("إعدادات الورشة", () => { Db.AppSettings.Add(new AppSetting { Key = "workshop.vat", Value = "14" }); return Db.SaveChangesAsync(); }),
            ("حذف عميل", () => { Db.Customers.Remove(new Customer { Id = 999 }); return Db.SaveChangesAsync(); })
        };

        foreach (var (what, write) in writes)
        {
            var attempt = write;
            await attempt.Should().ThrowAsync<LicenseWriteBlockedException>($"وضع القراءة لازم يمنع كتابة {what}");
            Db.ChangeTracker.Clear();
        }

        // ومفاتيح الترخيص نفسها لازم تفضل قابلة للكتابة، وإلا البرنامج مايقدرش يسجّل حالته.
        var marker = await Db.AppSettings.FirstOrDefaultAsync(a => a.Key == "license.lastSeenUtc");
        if (marker is null)
        {
            Db.AppSettings.Add(new AppSetting { Key = "license.lastSeenUtc", Value = _clock.UtcNow.ToString("O") });
        }
        else
        {
            marker.Value = _clock.UtcNow.AddMinutes(1).ToString("O");
        }

        var save = async () => await Db.SaveChangesAsync();
        await save.Should().NotThrowAsync("حالة الترخيص لازم تتسجل حتى في وضع القراءة");
    }

    private async Task SeedCustomerAsync(string code = "S1")
    {
        Db.Customers.Add(new Customer { Code = code, Name = "عميل تجريبي" });
        await Db.SaveChangesAsync();
    }

    private sealed class FakeCloud : ICloudLicenseClient
    {
        public bool IsConfigured => true;
        public bool FailWithNetwork { get; set; }
        public CloudActivation? Activation { get; set; }
        public CloudCheck? Check { get; set; }
        public Error? ActivateFailure { get; set; }

        public Task<Result<CloudActivation>> ActivateAsync(string serial, string machineId, string appVersion,
            CancellationToken cancellationToken = default)
        {
            if (FailWithNetwork)
                return Task.FromResult(Result.Failure<CloudActivation>(new Error("license.network", "مفيش اتصال")));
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
                return Task.FromResult(Result.Failure<CloudCheck>(new Error("license.network", "مفيش اتصال")));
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
