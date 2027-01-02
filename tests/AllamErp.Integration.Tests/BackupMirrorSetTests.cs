using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Backup;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// النسخة الخارجية (بند ٥٧) لازم تكون نفس النسخة الكاملة: قاعدة + بيان + أرشيف الملفات.
/// كانت بتاخد ملف القاعدة لوحده، فالفولدر الخارجي بياخد قاعدة من غير بيان ومن غير رسمات
/// ومرفقات — والاستعادة منه بترجّع الصفوف وتضيّع ملفاتها.
/// </summary>
[Collection(BackupCryptoStaticsCollection.Name)]
public sealed class BackupMirrorSetTests : IDisposable
{
    private const string Passphrase = "Mirror-2026-Strong";

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"allam-mirror-{Guid.NewGuid():N}");
    private readonly string _database;
    private readonly string _backupFolder;
    private readonly string _mirrorFolder;
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public BackupMirrorSetTests()
    {
        Directory.CreateDirectory(_root);
        _database = Path.Combine(_root, "allam.db");
        _backupFolder = Path.Combine(_root, "backups");
        _mirrorFolder = Path.Combine(_root, "mirror");
        Directory.CreateDirectory(_backupFolder);

        BackupCrypto.ExtraSecret = Passphrase;
        BackupCrypto.Passphrase = BackupKeyStore.LoadOrCreate(BackupKeyStore.PathFor(_database));

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_database};Password={Passphrase}");
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();

        var user = _scope.ServiceProvider.GetRequiredService<ICurrentUser>();
        user.SignIn(new SessionUser
        {
            UserId = 1,
            UserName = "admin",
            FullName = "مدير النظام",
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
        BackupCrypto.ExtraSecret = null;
        BackupCrypto.Passphrase = null;
        _scope.Dispose();
        _provider.Dispose();
        TestFiles.Delete(_root, recursive: true);
    }

    private AppDbContext Db => _scope.ServiceProvider.GetRequiredService<AppDbContext>();

    [Fact]
    public async Task Mirror_copy_carries_the_manifest_and_the_assets_archive()
    {
        await Db.Database.EnsureCreatedAsync();
        await _scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();

        Db.AppSettings.Add(new AppSetting { Key = BackupHealthService.MirrorFolderKey, Value = _mirrorFolder });
        await Db.SaveChangesAsync();

        var backup = await _scope.ServiceProvider.GetRequiredService<BackupService>()
            .BackupAsync(_backupFolder, "manual");
        backup.IsSuccess.Should().BeTrue(backup.IsFailure ? backup.Error.Message : string.Empty);

        var name = Path.GetFileName(backup.Value);
        var mirrored = Directory.GetFiles(_mirrorFolder).Select(Path.GetFileName).ToList();

        mirrored.Should().Contain(name, "ملف القاعدة لازم يوصل للنسخة الخارجية");
        mirrored.Should().Contain(name + ".manifest.json", "النسخة الخارجية لازم يكون معاها بيانها");
        mirrored.Should().Contain(Path.GetFileNameWithoutExtension(name) + "_assets.zip.enc",
            "أرشيف الرسمات والمرفقات لازم يوصل مع النسخة الخارجية");

        // والنسخة اللي في الفولدر الخارجي بتعدّي فحص البيان زي اللي في الفولدر المحلي.
        var manifestCheck = await BackupManifest.VerifyAsync(Path.Combine(_mirrorFolder, name!));
        manifestCheck.Ok.Should().BeTrue(manifestCheck.Message);
    }
}
