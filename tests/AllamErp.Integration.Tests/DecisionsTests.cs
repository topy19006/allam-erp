using System.Security.Cryptography;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Backup;
using AllamErp.Infrastructure.Licensing;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// قرارات محمد الخمسة: الترخيص المنتهي بيقفل الكتابة + تنبيه ٧ أيام، نسخة تجريبية ١٤ يوم،
/// تحذير موظف براتب صفر، اختيار الأيام اللي ملهاش سجل حضور، وكلمة سر نسخ مستقلة.
/// </summary>
[Collection(BackupCryptoStaticsCollection.Name)]
public sealed class DecisionsTests : IDisposable
{
    private const string AdminPassword = "Manager#2026x";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"allam-decisions-{Guid.NewGuid():N}");

    public DecisionsTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        BackupCrypto.Passphrase = null;
        BackupCrypto.ExtraSecret = null;
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // مجلد مؤقت مقفل لحظيًا
        }
    }

    private (ServiceProvider Provider, IServiceScope Scope, AppDbContext Db, string Path) BuildApp(string name)
    {
        var path = Path.Combine(_folder, name + ".db");
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={path}");
        // مخزن علامات في الذاكرة: SetTrialStart تحت كان بيكتب TrialStart في ريجستري الجهاز،
        // فكل عملية تانية على الماكينة كانت بتفتكر إن التجربة بدأت من ١٥ يوم وتقفل الكتابة.
        services.AddSingleton(new LicenseRecordStore(Path.Combine(_folder, name + "-license.dat"),
            new AesGcmLicenseRecordProtector(RandomNumberGenerator.GetBytes(32)))
        { MarkerStore = new InMemoryLicenseMarkerStore() });
        var provider = services.BuildServiceProvider();
        var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Database.EnsureCreated();
        scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync().GetAwaiter().GetResult();
        scope.ServiceProvider.GetRequiredService<FirstRunSetupService>()
            .CompleteAsync("admin", AdminPassword, AdminPassword).GetAwaiter().GetResult();
        var login = scope.ServiceProvider.GetRequiredService<AuthService>()
            .LoginAsync("admin", AdminPassword).GetAwaiter().GetResult();
        login.IsSuccess.Should().BeTrue(login.IsFailure ? login.Error.Message : string.Empty);
        scope.ServiceProvider.GetRequiredService<ICurrentUser>().SignIn(login.Value);
        return (provider, scope, db, path);
    }

    // ---------------------------------------------------------------- ١) الترخيص المنتهي

    [Fact]
    public async Task Expired_licence_blocks_writes_and_warns_seven_days_before()
    {
        var (provider, scope, db, _) = BuildApp("licence");
        using var _p = provider;

        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var publicKey = key.ExportSubjectPublicKeyInfoPem();
        // الخدمة من الحاوية: بوابة الكتابة اللي الـDbContext بيقراها هي نفسها (Singleton).
        var service = (LicenseService)scope.ServiceProvider.GetRequiredService<ILicenseService>();
        service.PublicKeyProvider = () => publicKey;
        service.ExtraPublicKeysProvider = () => Array.Empty<string>();

        // ترخيص ينتهي بعد ٥ أيام: تنبيه ٧ أيام + الكتابة شغالة
        var soon = DateTime.UtcNow.Date.AddDays(5);
        (await service.ImportAsync(WriteLicence("SOON-1", service.MachineId, soon, key))).IsSuccess.Should().BeTrue();
        await service.GetStoredLicenseAsync();
        service.IsReadOnly.Should().BeFalse();
        service.ExpiryWarning.Should().NotBeNull("تنبيه قبل الانتهاء بـ٧ أيام");
        service.ExpiryWarning.Should().Contain("ينتهي بعد");

        // ترخيص منتهي: قراءة فقط + الكتابة مقفولة (بنشيل ترخيص «قرب ينتهي» عشان ما يغلبش بالتاريخ الأبعد)
        await db.Licenses.ExecuteDeleteAsync();
        var expired = DateTime.UtcNow.Date.AddDays(-2);
        (await service.ImportAsync(WriteLicence("OLD-1", service.MachineId, expired, key))).IsSuccess.Should().BeTrue();
        await service.GetStoredLicenseAsync();
        service.IsReadOnly.Should().BeTrue();
        service.ExpiryWarning.Should().BeNull("الترخيص خلص خلاص");

        db.Items.Add(new Item { Sku = "AFTER-EXPIRY", Name = "صنف" });
        var write = await Assert.ThrowsAsync<LicenseWriteBlockedException>(() => db.SaveChangesAsync());
        write.Message.Should().Contain("قراءة فقط");
    }

    // ---------------------------------------------------------------- ٢) النسخة التجريبية

    [Fact]
    public async Task Trial_lasts_fourteen_days_then_the_program_is_read_only()
    {
        var (provider, scope, db, _) = BuildApp("trial");
        using var _p = provider;
        var clock = scope.ServiceProvider.GetRequiredService<IClock>();

        var store = scope.ServiceProvider.GetRequiredService<LicenseRecordStore>();
        // العلامة على ويندوز في الريجستري: جهاز الـCI ممكن يكون اشتغل عليه ترخيص قبل كده،
        // والاختبار ده بيفترض جهاز جديد.
        store.MarkerOverride = false;
        var service = (LicenseService)scope.ServiceProvider.GetRequiredService<ILicenseService>();

        await service.GetStoredLicenseAsync();
        service.IsReadOnly.Should().BeFalse("أول ١٤ يوم تجربة كاملة");
        service.TrialDaysLeft.Should().Be(14);
        service.TrialNotice.Should().Contain("تجريبية");

        db.Customers.Add(new Customer { Code = "TRIAL-1", Name = "عميل في التجربة" });
        await db.SaveChangesAsync();   // الكتابة مسموحة في التجربة

        // نقدّم بداية التجربة ١٥ يوم لورا: التجربة خلصت
        store.SetTrialStart(clock.UtcNow.AddDays(-15));
        var restarted = (LicenseService)scope.ServiceProvider.GetRequiredService<ILicenseService>();
        await restarted.GetStoredLicenseAsync();
        restarted.IsReadOnly.Should().BeTrue("التجربة خلصت والبرنامج لسه ما اتفعّلش");
        restarted.ReadOnlyReason.Should().Contain("التجربة");

        db.Items.Add(new Item { Sku = "AFTER-TRIAL", Name = "صنف" });
        await Assert.ThrowsAsync<LicenseWriteBlockedException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task A_machine_that_was_activated_before_gets_no_new_trial()
    {
        var (provider, scope, _, _) = BuildApp("trial-marker");
        using var _p = provider;

        // علامة التفعيل على ويندوز في الريجستري (على مستوى الجهاز)، فبنحاكيها هنا.
        var store = scope.ServiceProvider.GetRequiredService<LicenseRecordStore>();
        store.MarkerOverride = true;

        var service = (LicenseService)scope.ServiceProvider.GetRequiredService<ILicenseService>();
        await service.GetStoredLicenseAsync();

        service.IsReadOnly.Should().BeTrue("مسح ملف الترخيص مش بيرجّع نسخة تجريبية جديدة");
        service.ReadOnlyReason.Should().Contain("أعد التفعيل");
        service.TrialDaysLeft.Should().BeNull("مفيش تجربة على جهاز اتفعّل قبل كده");
    }

    // ---------------------------------------------------------------- ٣) موظف براتب صفر

    [Fact]
    public async Task Zero_salary_employee_is_reported_in_the_draft_instead_of_disappearing()
    {
        var (provider, scope, db, _) = BuildApp("zero-salary");
        using var _p = provider;
        var payroll = scope.ServiceProvider.GetRequiredService<PayrollService>();

        db.Employees.AddRange(
            new Employee
            {
                Code = "E-ZERO", FullName = "موظف بدون راتب", Department = "خياطة", PayType = "monthly",
                BaseSalaryOrRate = 0m, HireDate = new DateOnly(2025, 1, 1), Status = "active",
                CreatedAt = DateTime.UtcNow
            },
            new Employee
            {
                Code = "E-OK", FullName = "موظف براتب", Department = "خياطة", PayType = "monthly",
                BaseSalaryOrRate = 6000m, HireDate = new DateOnly(2025, 1, 1), Status = "active",
                CreatedAt = DateTime.UtcNow
            });
        await db.SaveChangesAsync();

        var draft = await payroll.DraftAsync("2026-10");
        draft.IsSuccess.Should().BeTrue(draft.IsFailure ? draft.Error.Message : string.Empty);
        draft.Value.SkippedEmployees.Should().Contain("موظف بدون راتب");
        draft.Value.Employees.Should().Be(1);
    }

    // ---------------------------------------------------------------- ٤) أيام من غير سجل حضور

    [Fact]
    public async Task Days_without_attendance_need_an_explicit_choice_at_approval()
    {
        var (provider, scope, db, _) = BuildApp("no-record");
        using var _p = provider;
        var payroll = scope.ServiceProvider.GetRequiredService<PayrollService>();
        var clock = scope.ServiceProvider.GetRequiredService<IClock>();

        var employee = new Employee
        {
            Code = "E-NOREC", FullName = "موظف بلا سجل", Department = "خياطة", PayType = "monthly",
            BaseSalaryOrRate = 6000m, HireDate = new DateOnly(2025, 1, 1), Status = "active",
            CreatedAt = DateTime.UtcNow
        };
        db.Employees.Add(employee);
        await db.SaveChangesAsync();

        var draft = await payroll.DraftAsync("2026-11");
        draft.IsSuccess.Should().BeTrue(draft.IsFailure ? draft.Error.Message : string.Empty);
        draft.Value.NoRecordDays.Should().BeGreaterThan(0, "الشهر كله من غير سجل حضور");

        // اعتماد من غير اختيار: مرفوض
        var noChoice = await payroll.ApproveAsync(draft.Value.Run.Id);
        noChoice.IsFailure.Should().BeTrue();
        noChoice.Error.Code.Should().Be("payroll.norecord.choice");

        // اختيار مختلف عن اللي المسودة اتحسبت بيه: لازم إعادة احتساب
        var stale = await payroll.ApproveAsync(draft.Value.Run.Id, PayrollService.NoRecordAbsent);
        stale.IsFailure.Should().BeTrue();
        stale.Error.Code.Should().Be("payroll.norecord.stale");

        // إعادة احتساب بخصم الأيام كغياب ثم الاعتماد بنفس الاختيار
        var absentDraft = await payroll.DraftAsync("2026-11", null, PayrollService.NoRecordAbsent);
        absentDraft.IsSuccess.Should().BeTrue(absentDraft.IsFailure ? absentDraft.Error.Message : string.Empty);

        var line = await db.PayrollLines.AsNoTracking()
            .FirstAsync(l => l.PayrollRunId == absentDraft.Value.Run.Id && l.EmployeeId == employee.Id);
        line.AbsenceDeduction.Should().BeGreaterThan(0m, "الاختيار كان خصم الأيام كغياب");
        line.NetPay.Should().BeLessThan(6000m);

        var approved = await payroll.ApproveAsync(absentDraft.Value.Run.Id, PayrollService.NoRecordAbsent);
        approved.IsSuccess.Should().BeTrue(approved.IsFailure ? approved.Error.Message : string.Empty);
    }

    // ---------------------------------------------------------------- ٥) كلمة سر النسخ

    [Fact]
    public async Task Backups_use_their_own_passphrase_not_the_database_password()
    {
        var (provider, scope, db, _) = BuildApp("backup-key");
        using var _p = provider;

        db.Customers.Add(new Customer { Code = "BK-KEY", Name = "عميل" });
        await db.SaveChangesAsync();

        BackupCrypto.Passphrase = "BackupPass@2026";
        var backup = await scope.ServiceProvider.GetRequiredService<BackupService>().BackupAsync(_folder, "manual");
        backup.IsSuccess.Should().BeTrue(backup.IsFailure ? backup.Error.Message : string.Empty);

        // تغيير كلمة سر القاعدة مايأثرش على النسخة (المفتاح مستقل): بنحاكيه بتغيير السر القديم
        BackupCrypto.ExtraSecret = "AnotherDbPass@2027";
        (await scope.ServiceProvider.GetRequiredService<SensitiveActionService>()
                .ConfirmAsync(AdminPassword, SensitiveActionService.BackupRestore))
            .IsSuccess.Should().BeTrue();
        var restore = scope.ServiceProvider.GetRequiredService<RestoreService>();
        var afterPasswordChange = await restore.RestoreAsync(backup.Value, _folder);
        afterPasswordChange.IsSuccess.Should().BeTrue(
            "كلمة سر النسخ مستقلة عن كلمة سر القاعدة — " +
            (afterPasswordChange.IsFailure ? afterPasswordChange.Error.Message : string.Empty));

        // جهاز تاني: كلمة سر النسخ مختلفة → بيطلب الكلمة الصح، والصح بيفتح
        (await scope.ServiceProvider.GetRequiredService<SensitiveActionService>()
                .ConfirmAsync(AdminPassword, SensitiveActionService.BackupRestore))
            .IsSuccess.Should().BeTrue();
        BackupCrypto.Passphrase = "OtherMachinePass@2026";
        var wrongKey = await restore.RestoreAsync(backup.Value, _folder);
        wrongKey.IsFailure.Should().BeTrue();
        wrongKey.Error.Code.Should().Be("restore.key");
        wrongKey.Error.Message.Should().Contain("كلمة سر النسخ");

        (await scope.ServiceProvider.GetRequiredService<SensitiveActionService>()
                .ConfirmAsync(AdminPassword, SensitiveActionService.BackupRestore))
            .IsSuccess.Should().BeTrue();
        var withPassphrase = await restore.RestoreAsync(backup.Value, _folder, "BackupPass@2026");
        withPassphrase.IsSuccess.Should().BeTrue(
            withPassphrase.IsFailure ? withPassphrase.Error.Message : string.Empty);
    }

    private static byte[] ReadKey(string storePath)
    {
        var path = storePath + ".key";
        return File.Exists(path) ? TestFiles.ReadAllBytes(path) : RandomNumberGenerator.GetBytes(32);
    }

    private string WriteLicence(string key, string machineId, DateTime expiresAt, ECDsa privateKey)
    {
        var payload = new LicensePayload
        {
            LicenseKey = key,
            MachineId = machineId,
            IssuedAt = DateTime.UtcNow.AddDays(-30),
            ExpiresAt = expiresAt,
            Features = "core"
        };
        var path = Path.Combine(_folder, key + ".lic");
        File.WriteAllText(path, LicenseService.SignPayload(payload, privateKey));
        return path;
    }

    private sealed class NoCloudClient : ICloudLicenseClient
    {
        public bool IsConfigured => false;

        public Task<Result<CloudActivation>> ActivateAsync(string serial, string machineId, string appVersion,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Result.Failure<CloudActivation>(new Error("license.cloud.disabled", "disabled")));

        public Task<Result<CloudCheck>> CheckAsync(string serial, string machineId, string appVersion,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Result.Failure<CloudCheck>(new Error("license.cloud.disabled", "disabled")));
    }
}
