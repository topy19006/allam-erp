using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Backup;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// تقوية النسخ والاستعادة والترقية: كل اختبار بيشتغل على ملف SQLite حقيقي، لأن اللي
/// بيتأكد هنا هو الملفات نفسها (بصمة، فحص، رجوع) مش سلوك في الذاكرة.
/// </summary>
[Collection(BackupCryptoStaticsCollection.Name)]
public sealed class DataSafetyHardeningTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"allam-harden-{Guid.NewGuid():N}");
    private readonly List<ServiceProvider> _providers = new();
    private readonly List<string> _databases = new();

    public DataSafetyHardeningTests()
    {
        Directory.CreateDirectory(_folder);
    }

    public void Dispose()
    {
        foreach (var provider in _providers) provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var path in _databases)
        {
            foreach (var suffix in new[] { "", "-wal", "-shm", ".manifest.json" })
            {
                TestFiles.Delete(path + suffix);
            }
        }

        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private const string AdminPassword = "Manager#2026x";

    /// <summary>حاوية كاملة زي الإنتاج: قاعدة على ملف، مدير حقيقي بكلمة سر، وجلسة داخلة.</summary>
    private (ServiceProvider Provider, IServiceScope Scope, AppDbContext Db, string Path) BuildApp(string name)
    {
        var path = Path.Combine(_folder, name + ".db");
        _databases.Add(path);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={path}");
        var provider = services.BuildServiceProvider();
        _providers.Add(provider);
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

    /// <summary>تأكيد العملية الحساسة بكلمة سر المدير — من غيره الاستعادة بترفض.</summary>
    private static void ConfirmRestore(IServiceScope scope)
    {
        var sensitive = scope.ServiceProvider.GetRequiredService<SensitiveActionService>();
        sensitive.ConfirmAsync(AdminPassword, SensitiveActionService.BackupRestore)
            .GetAwaiter().GetResult().IsSuccess.Should().BeTrue();
    }

    private static async Task SeedCustomerAsync(AppDbContext db, string code, string name)
    {
        db.Customers.Add(new Customer { Code = code, Name = name, Balance = 1250.75m });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Backup_writes_a_manifest_with_checksums_and_a_tampered_copy_is_refused()
    {
        var (_, scope, db, _) = BuildApp("manifest");
        await SeedCustomerAsync(db, "C-1", "عميل النسخة");
        var backups = scope.ServiceProvider.GetRequiredService<BackupService>();

        var backup = await backups.BackupAsync(_folder, "manual");
        backup.IsSuccess.Should().BeTrue(backup.IsFailure ? backup.Error.Message : string.Empty);

        // البيان موجود وجواه بصمة ملف القاعدة وإصدار المخطط.
        var manifestPath = BackupManifest.PathFor(backup.Value);
        File.Exists(manifestPath).Should().BeTrue("كل نسخة لازم يكون معاها بيان");
        var manifest = await BackupManifest.TryReadAsync(backup.Value);
        manifest.Should().NotBeNull();
        manifest!.Database.Should().NotBeNull();
        manifest.Database!.Sha256.Should().HaveLength(64);
        (await BackupManifest.VerifyAsync(backup.Value)).Ok.Should().BeTrue();

        // ملف اتغير بايت واحد بعد النسخ: البصمة بتمسكه.
        var bytes = await TestFiles.ReadAllBytesAsync(backup.Value);
        bytes[^1] ^= 0xFF;
        await File.WriteAllBytesAsync(backup.Value, bytes);

        ConfirmRestore(scope);
        var restore = scope.ServiceProvider.GetRequiredService<RestoreService>();
        var result = await restore.RestoreAsync(backup.Value, _folder);
        result.IsFailure.Should().BeTrue("النسخة المعدّلة مرفوضة قبل أي لمس للبيانات");
        result.Error.Code.Should().Be("restore.checksum");

        db.ChangeTracker.Clear();
        (await db.Customers.CountAsync(c => c.Code == "C-1")).Should().Be(1, "قاعدة الشغل ما اتلمستش");
    }

    [Fact]
    public async Task Restore_into_an_empty_database_brings_the_rows_back()
    {
        var (firstProvider, firstScope, firstDb, path) = BuildApp("empty");
        await SeedCustomerAsync(firstDb, "C-EMPTY", "عميل قبل النسخة");
        var backup = await firstScope.ServiceProvider.GetRequiredService<BackupService>()
            .BackupAsync(_folder, "manual");
        backup.IsSuccess.Should().BeTrue(backup.IsFailure ? backup.Error.Message : string.Empty);

        firstScope.Dispose();
        firstProvider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        TestFiles.Delete(path);

        // جهاز جديد: قاعدة فاضية اتبنت من الموديل، والاستعادة هي اللي بترجّع البيانات.
        var (_, emptyScope, emptyDb, _) = BuildApp("empty");
        ConfirmRestore(emptyScope);
        (await emptyDb.Customers.CountAsync(c => c.Code == "C-EMPTY")).Should().Be(0);

        var restore = await emptyScope.ServiceProvider.GetRequiredService<RestoreService>()
            .RestoreAsync(backup.Value, _folder);
        restore.IsSuccess.Should().BeTrue(restore.IsFailure ? restore.Error.Message : string.Empty);

        emptyDb.ChangeTracker.Clear();
        var restored = await emptyDb.Customers.SingleAsync(c => c.Code == "C-EMPTY");
        restored.Name.Should().Be("عميل قبل النسخة");
        restored.Balance.Should().Be(1250.75m);
    }

    [Fact]
    public async Task Restore_refuses_a_backup_from_a_newer_schema()
    {
        var (_, scope, db, _) = BuildApp("version");
        await SeedCustomerAsync(db, "C-VER", "عميل");

        // نسخة غير مشفّرة عشان نقدر نعدل إصدار المخطط جواها في الاختبار.
        await scope.ServiceProvider.GetRequiredService<SettingsService>()
            .SetAsync(BackupService.EncryptSettingKey, "false");
        var backup = await scope.ServiceProvider.GetRequiredService<BackupService>()
            .BackupAsync(_folder, "manual");
        backup.IsSuccess.Should().BeTrue(backup.IsFailure ? backup.Error.Message : string.Empty);

        // بيان النسخة بيتشال، وإصدار المخطط بيتحط أعلى من اللي البرنامج بيعرفه.
        TestFiles.Delete(BackupManifest.PathFor(backup.Value));
        await using (var connection = new Microsoft.Data.Sqlite.SqliteConnection(
                         $"Data Source={backup.Value}"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"PRAGMA user_version = {DatabaseUpgradeService.CurrentVersion + 5}";
            await command.ExecuteNonQueryAsync();
        }

        ConfirmRestore(scope);
        var result = await scope.ServiceProvider.GetRequiredService<RestoreService>()
            .RestoreAsync(backup.Value, _folder);
        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("restore.version");

        db.ChangeTracker.Clear();
        (await db.Customers.CountAsync(c => c.Code == "C-VER")).Should().Be(1);
    }

    [Fact]
    public async Task Upgrade_from_an_old_version_adds_the_missing_table_and_runs_twice_without_harm()
    {
        var (_, scope, db, path) = BuildApp("upgrade");
        await SeedCustomerAsync(db, "C-UP", "عميل الترقية");

        // قاعدة قديمة: جدول ناقص وإصدار ١.
        await db.Database.ExecuteSqlRawAsync("DROP TABLE IF EXISTS ImportBatches");
        await db.Database.ExecuteSqlRawAsync("PRAGMA user_version = 1");

        var upgrade = scope.ServiceProvider.GetRequiredService<DatabaseUpgradeService>();
        var first = await upgrade.UpgradeAsync(_folder);
        first.IsSuccess.Should().BeTrue(first.IsFailure ? first.Error.Message : string.Empty);
        first.Value.Upgraded.Should().BeTrue();
        first.Value.Steps.Should().Contain(s => s.Contains("ImportBatches"));

        // البيانات القديمة زي ما هي.
        db.ChangeTracker.Clear();
        (await db.Customers.CountAsync(c => c.Code == "C-UP")).Should().Be(1);
        (await db.ImportBatches.CountAsync()).Should().Be(0);

        // تشغيل تاني: مفيش ترقية، ومفيش ضرر.
        var second = await upgrade.UpgradeAsync(_folder);
        second.IsSuccess.Should().BeTrue();
        second.Value.Upgraded.Should().BeFalse();
        second.Value.Skipped.Should().BeTrue();
    }
}
