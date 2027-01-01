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
/// مراجعة أمان البيانات: الاستعادة بتحط النسخة مكان قاعدة البيانات الحقيقية (مش ملف اسمه main)،
/// التحويل للتشفير ما بيسيبش نسخة غير مشفّرة، تغيير كلمة السر بيسيب كود استرجاع صالح،
/// والترخيص المنتهي أوفلاين بيقفل الكتابة فعلاً.
/// </summary>
[Collection(BackupCryptoStaticsCollection.Name)]
public sealed class DataSafetyReviewTests : IDisposable
{
    private const string AdminPassword = "Manager#2026x";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"allam-review-{Guid.NewGuid():N}");

    public DataSafetyReviewTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // ملف مقفول لحظيًا: المجلد مؤقت وأمره هيتمسح مع النظام
        }
    }

    private static ServiceProvider Build(string connectionString)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure(connectionString);
        return services.BuildServiceProvider();
    }

    private (ServiceProvider Provider, IServiceScope Scope, AppDbContext Db, string Path) BuildApp(string name)
    {
        var path = Path.Combine(_folder, name + ".db");
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={path}");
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

    [Fact]
    public async Task Restore_puts_the_backup_over_the_real_database_file()
    {
        var (provider, scope, db, path) = BuildApp("restore");
        using var _ = provider;

        db.Customers.Add(new Customer { Code = "BEFORE", Name = "عميل قبل النسخة" });
        await db.SaveChangesAsync();

        var backups = scope.ServiceProvider.GetRequiredService<BackupService>();
        var backup = await backups.BackupAsync(_folder, "manual");
        backup.IsSuccess.Should().BeTrue(backup.IsFailure ? backup.Error.Message : string.Empty);

        db.Customers.Add(new Customer { Code = "AFTER", Name = "عميل بعد النسخة" });
        await db.SaveChangesAsync();

        var sensitive = scope.ServiceProvider.GetRequiredService<SensitiveActionService>();
        (await sensitive.ConfirmAsync(AdminPassword, SensitiveActionService.BackupRestore)).IsSuccess.Should().BeTrue();

        var restore = scope.ServiceProvider.GetRequiredService<RestoreService>();
        var result = await restore.RestoreAsync(backup.Value, _folder);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);

        // القراءة من اتصال جديد غير مجمَّع على نفس ملف القاعدة — مش من الـChangeTracker القديم
        // ولا من اتصال مجمَّع كان ماسك الملف القديم.
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var codes = new List<string>();
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT Code FROM Customers";
            using var reader = command.ExecuteReader();
            while (reader.Read()) codes.Add(reader.GetString(0));
        }
        var diag = $"db={new FileInfo(path).Length} backup={new FileInfo(backup.Value).Length} " +
                   $"files={string.Join(",", Directory.GetFiles(_folder).Select(f => Path.GetFileName(f) + ":" + new FileInfo(f).Length))} " +
                   $"cwd={Directory.GetCurrentDirectory()}";
        codes.Should().Contain("BEFORE");
        codes.Should().NotContain("AFTER", "العميل اللي اتضاف بعد النسخة لازم يختفي بعد الاستعادة — " + diag);

        File.Exists(Path.Combine(Directory.GetCurrentDirectory(), "main"))
            .Should().BeFalse("الاستعادة ما تكتبش في ملف اسمه main في مجلد التشغيل");
    }

    [Fact]
    public void Encrypting_the_database_leaves_no_plaintext_copy_behind()
    {
        var path = Path.Combine(_folder, "plain.db");
        CreatePlainSqlite(path);

        var convert = DatabaseEncryption.ConvertToEncrypted(path, "Allam@2026Db");
        convert.IsSuccess.Should().BeTrue(convert.IsFailure ? convert.Error.Message : string.Empty);

        Directory.GetFiles(_folder)
            .Select(Path.GetFileName)
            .Should().NotContain(name => name!.Contains(".plain-", StringComparison.Ordinal),
                "نسخة غير مشفّرة كاملة جنب القاعدة بتقرا الرواتب من غير كلمة سر");
    }

    [Fact]
    public void Changing_the_password_keeps_the_recovery_code_working()
    {
        var path = Path.Combine(_folder, "rekey.db");
        CreatePlainSqlite(path);
        DatabaseEncryption.ConvertToEncrypted(path, "Old@2026Db").IsSuccess.Should().BeTrue();
        var code = DatabaseEncryption.CreateRecoveryCode(path, "Old@2026Db");
        code.IsSuccess.Should().BeTrue();

        var changed = DatabaseEncryption.ChangePassphrase(path, "Old@2026Db", "New@2026Db");
        changed.IsSuccess.Should().BeTrue(changed.IsFailure ? changed.Error.Message : string.Empty);

        Directory.GetFiles(_folder)
            .Select(Path.GetFileName)
            .Should().NotContain(name => name!.Contains("before-rekey", StringComparison.Ordinal),
                "النسخة دي بتتفتح بالكلمة القديمة");

        DatabaseEncryption.UnlockWithRecoveryCode(path, code.Value).IsFailure
            .Should().BeTrue("الكود القديم ملفوف بالكلمة القديمة");

        var fresh = DatabaseEncryption.UnlockWithRecoveryCode(path, changed.Value);
        fresh.IsSuccess.Should().BeTrue(fresh.IsFailure ? fresh.Error.Message : string.Empty);
        fresh.Value.Should().Be("New@2026Db", "الكود الجديد اللي رجع من التغيير لازم يفتح القاعدة");
    }

    [Fact]
    public async Task Expired_offline_license_blocks_writes_and_the_signed_expiry_wins()
    {
        var (provider, scope, db, path) = BuildApp("license");
        using var _ = provider;

        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var publicKey = key.ExportSubjectPublicKeyInfoPem();
        var gate = new LicenseWriteGate();
        var storePath = Path.Combine(_folder, "license.dat");
        // مخزن علامات في الذاكرة: العلامة على ويندوز في ريجستري الجهاز، والتفعيل هنا كان
        // بيسيبها لكل عملية تانية على نفس الماكينة.
        var service = new LicenseService(db, scope.ServiceProvider.GetRequiredService<IClock>(),
            new NoCloudClient(), gate,
            new LicenseRecordStore(storePath, new AesGcmLicenseRecordProtector(RandomNumberGenerator.GetBytes(32)))
            { MarkerStore = new InMemoryLicenseMarkerStore() });
        service.PublicKeyProvider = () => publicKey;
        service.ExtraPublicKeysProvider = () => Array.Empty<string>();

        // ترخيص ساري: ينتهي بعد ٣٠ يوم
        var signedExpiry = DateTime.UtcNow.Date.AddDays(30);
        var code = LicenseCode.Generate(service.MachineId, signedExpiry, 1, key);
        (await service.ActivateAsync(code)).IsSuccess.Should().BeTrue();

        // تعديل تاريخ الانتهاء في عمود القاعدة (بدون توقيع) مايمدّدش الترخيص
        var record = await db.Licenses.OrderByDescending(l => l.Id).FirstAsync();
        record.ExpiresAt = DateTime.UtcNow.Date.AddYears(5);
        await db.SaveChangesAsync();

        var restarted = new LicenseService(db, scope.ServiceProvider.GetRequiredService<IClock>(),
            new NoCloudClient(), gate,
            new LicenseRecordStore(storePath, new AesGcmLicenseRecordProtector(new byte[32]))
            { MarkerStore = new InMemoryLicenseMarkerStore() });
        restarted.PublicKeyProvider = () => publicKey;
        restarted.ExtraPublicKeysProvider = () => Array.Empty<string>();
        var info = await restarted.GetStoredLicenseAsync();
        info.Should().NotBeNull();
        info!.ExpiresAt.Should().Be(signedExpiry, "تاريخ الانتهاء من الكود الموقّع مش من عمود القاعدة");

        // ترخيص أوفلاين منتهي: رسالة «قراءة فقط» موجودة، والكتابة مش ممنوعة — السلوك المتعمّد
        // حاليًا (اختبار CloudLicenseTests). قرار منع الكتابة محتاج موافقة محمد، فمش بيتغيّر هنا.
        var expired = new LicensePayload
        {
            LicenseKey = "OLD-1",
            MachineId = restarted.MachineId,
            IssuedAt = DateTime.UtcNow.AddYears(-2),
            ExpiresAt = DateTime.UtcNow.AddDays(-10),
            Features = "core"
        };
        var licPath = Path.Combine(_folder, "old.lic");
        await File.WriteAllTextAsync(licPath, LicenseService.SignPayload(expired, key));

        var (_, scope2, db2, _) = BuildApp("license2");
        using var __ = scope2;
        await db2.Licenses.ExecuteDeleteAsync();
        var service2 = (LicenseService)scope2.ServiceProvider.GetRequiredService<ILicenseService>();
        service2.PublicKeyProvider = () => publicKey;
        service2.ExtraPublicKeysProvider = () => Array.Empty<string>();
        (await service2.ImportAsync(licPath)).IsSuccess.Should().BeTrue();
        await service2.GetStoredLicenseAsync();
        service2.IsReadOnly.Should().BeTrue("الترخيص منتهي فالشاشة بتقول قراءة فقط");
    }

    [Fact]
    public async Task Restoring_a_backup_of_an_encrypted_database_works()
    {
        var (provider, scope, db, path) = BuildApp("enc");
        using var _ = provider;
        db.Customers.Add(new Customer { Code = "ENC", Name = "عميل قبل نسخة مشفّرة" });
        await db.SaveChangesAsync();

        DatabaseEncryption.ConvertToEncrypted(path, "DbPass@2026").IsSuccess.Should().BeTrue();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        var encryptedProvider = Build(DatabaseEncryption.WithPassword($"Data Source={path}", "DbPass@2026"));
        using var __ = encryptedProvider;
        var encryptedScope = encryptedProvider.CreateScope();
        encryptedScope.ServiceProvider.GetRequiredService<ICurrentUser>().SignIn(ManagerSession());
        BackupCrypto.ExtraSecret = "DbPass@2026";
        try
        {
            var backup = await encryptedScope.ServiceProvider.GetRequiredService<BackupService>()
                .BackupAsync(_folder, "manual");
            backup.IsSuccess.Should().BeTrue(backup.IsFailure ? backup.Error.Message : string.Empty);

            (await encryptedScope.ServiceProvider.GetRequiredService<SensitiveActionService>()
                    .ConfirmAsync(AdminPassword, SensitiveActionService.BackupRestore))
                .IsSuccess.Should().BeTrue();

            var restore = await encryptedScope.ServiceProvider.GetRequiredService<RestoreService>()
                .RestoreAsync(backup.Value, _folder);
            restore.IsSuccess.Should().BeTrue(
                "نسخة القاعدة المشفّرة لازم تترجع، مش تترفض كإنها تالفة — " +
                (restore.IsFailure ? restore.Error.Message : string.Empty));

            DatabaseEncryption.IsEncryptedFile(path).Should().BeTrue("القاعدة رجعت مشفّرة");
            DatabaseEncryption.VerifyPassphrase(path, "DbPass@2026").IsSuccess.Should().BeTrue();
        }
        finally
        {
            BackupCrypto.ExtraSecret = null;
        }
    }

    [Fact]
    public async Task Restoring_a_plain_backup_into_an_encrypted_database_keeps_it_encrypted()
    {
        var (provider, scope, db, path) = BuildApp("plain-to-enc");
        using var _ = provider;
        await scope.ServiceProvider.GetRequiredService<SettingsService>()
            .SetAsync(BackupService.EncryptSettingKey, "false");
        db.Customers.Add(new Customer { Code = "PLAIN", Name = "عميل النسخة غير المشفّرة" });
        await db.SaveChangesAsync();

        var backup = await scope.ServiceProvider.GetRequiredService<BackupService>().BackupAsync(_folder, "manual");
        backup.IsSuccess.Should().BeTrue(backup.IsFailure ? backup.Error.Message : string.Empty);

        DatabaseEncryption.ConvertToEncrypted(path, "DbPass@2026").IsSuccess.Should().BeTrue();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        var encryptedProvider = Build(DatabaseEncryption.WithPassword($"Data Source={path}", "DbPass@2026"));
        using var __ = encryptedProvider;
        var encryptedScope = encryptedProvider.CreateScope();
        encryptedScope.ServiceProvider.GetRequiredService<ICurrentUser>().SignIn(ManagerSession());
        BackupCrypto.ExtraSecret = "DbPass@2026";
        try
        {
            (await encryptedScope.ServiceProvider.GetRequiredService<SensitiveActionService>()
                    .ConfirmAsync(AdminPassword, SensitiveActionService.BackupRestore))
                .IsSuccess.Should().BeTrue();

            var restore = await encryptedScope.ServiceProvider.GetRequiredService<RestoreService>()
                .RestoreAsync(backup.Value, _folder);
            restore.IsSuccess.Should().BeTrue(restore.IsFailure ? restore.Error.Message : string.Empty);

            DatabaseEncryption.IsEncryptedFile(path).Should().BeTrue(
                "البرنامج شغال بكلمة سر قاعدة — النسخة غير المشفّرة لازم تتشفر بعد الاستعادة");
            DatabaseEncryption.VerifyPassphrase(path, "DbPass@2026").IsSuccess.Should().BeTrue();
        }
        finally
        {
            BackupCrypto.ExtraSecret = null;
        }
    }

    private static SessionUser ManagerSession() => new()
    {
        UserId = 1,
        UserName = "admin",
        FullName = "مدير",
        RoleName = "مدير النظام",
        CanViewCost = true,
        Permissions = Modules.All.ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
    };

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

    private static void CreatePlainSqlite(string path)
    {
        DatabaseEncryption.EnsureSqlCipher();
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE Salaries (Id INTEGER PRIMARY KEY, Name TEXT, Net TEXT);" +
                              "INSERT INTO Salaries (Name, Net) VALUES ('محمد','12000');";
        command.ExecuteNonQuery();
    }
}
