using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Backup;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// سيناريو النسخ والاستعادة من الأول للآخر على قاعدة SQLite حقيقية مشفّرة بكلمة سر:
/// بيانات → نسخة من نفس كود الواجهة → مسح القاعدة → استعادة → مقارنة كل الأرقام.
/// </summary>
[Collection("backup-serial")]
public sealed class BackupRestoreEndToEndTests : IDisposable
{
    private const string Passphrase = "Allam-2026-Strong";
    private const string AdminPassword = "Test-Admin-2026";

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"allam-backup-{Guid.NewGuid():N}");
    private readonly string _database;
    private readonly string _backupFolder;
    private readonly string _safetyFolder;
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public BackupRestoreEndToEndTests()
    {
        Directory.CreateDirectory(_root);
        _database = Path.Combine(_root, "allam.db");
        _backupFolder = Path.Combine(_root, "backups");
        _safetyFolder = Path.Combine(_root, "safety");
        Directory.CreateDirectory(_backupFolder);
        Directory.CreateDirectory(_safetyFolder);

        // زي App.xaml.cs بالظبط: كلمة سر القاعدة + كلمة سر النسخ المحفوظة على الجهاز.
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
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private AppDbContext Db => _scope.ServiceProvider.GetRequiredService<AppDbContext>();
    private T Service<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();

    /// <summary>البصمة الرقمية للبيانات: عدد كل جدول ومجموع كل مبلغ — أي فرق ولو قرش بيبان.</summary>
    private async Task<Dictionary<string, decimal>> FingerprintAsync()
    {
        var db = Db;
        var print = new Dictionary<string, decimal>
        {
            ["customers"] = await db.Customers.CountAsync(),
            ["items"] = await db.Items.CountAsync(),
            ["invoices"] = await db.Invoices.CountAsync(),
            ["invoice.total"] = await db.Invoices.SumAsync(i => (decimal?)i.Total) ?? 0m,
            ["stock.qty"] = await db.StockBalances.SumAsync(s => (decimal?)s.Qty) ?? 0m,
            ["journal.lines"] = await db.JournalLines.CountAsync(),
            ["journal.debit"] = await db.JournalLines.SumAsync(l => (decimal?)l.Debit) ?? 0m,
            ["payroll.net"] = await db.PayrollLines.SumAsync(p => (decimal?)p.NetPay) ?? 0m,
            ["orders"] = await db.ProductionOrders.CountAsync()
        };
        return print;
    }

    private async Task SeedBusinessDataAsync()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();

        for (var i = 1; i <= 12; i++)
        {
            Db.Customers.Add(new Customer
            {
                Code = $"C{i:D3}", Name = $"عميل {i}", Phone = "01000000000", OpeningBalance = 0m,
                CreditLimit = 50000m, CreatedAt = new DateTime(2026, 1, 1)
            });
            Db.Items.Add(new Item
            {
                Sku = $"ITM-{i:D3}", Name = $"صنف {i}", BaseUnit = "قطعة", SalePrice = 100m + i, AvgCost = 60m,
                IsActive = true, CreatedAt = new DateTime(2026, 1, 1)
            });
        }

        await Db.SaveChangesAsync();

        for (var i = 1; i <= 30; i++)
        {
            Db.Invoices.Add(new Invoice
            {
                InvoiceNumber = $"INV-{i:D5}", CustomerId = 1 + i % 12, InvoiceDate = new DateOnly(2026, 3, 1 + i % 28),
                Kind = "sale", Status = "posted", Subtotal = 1000m * i, VatAmount = 140m * i, Total = 1140m * i,
                VatRatePct = 14m, FxRate = 1m, CurrencyCode = "EGP", PaidAmount = 0m, DiscountKind = "amount",
                CreatedAt = new DateTime(2026, 3, 1)
            });
        }

        await Db.SaveChangesAsync();

        var warehouse = await Db.Warehouses.Select(w => w.Id).FirstOrDefaultAsync();
        if (warehouse != 0)
        {
            for (var i = 1; i <= 12; i++)
            {
                Db.StockBalances.Add(new StockBalance
                {
                    ItemId = i, WarehouseId = warehouse, Qty = 100m + i, AvgCost = 60m, UpdatedAt = new DateTime(2026, 3, 1)
                });
            }
        }

        var run = new PayrollRun { Month = "2026-03", Status = "approved", CreatedAt = new DateTime(2026, 3, 31) };
        Db.PayrollRuns.Add(run);
        await Db.SaveChangesAsync();
        for (var i = 1; i <= 5; i++)
        {
            Db.PayrollLines.Add(new PayrollLine
            {
                PayrollRunId = run.Id, EmployeeId = i, BaseAmount = 5000m + i, GrossAmount = 5000m + i, NetPay = 4500m + i
            });
        }

        await Db.SaveChangesAsync();
    }

    /// <summary>كلمة سر المدير معروفة للاختبار، وتأكيد الاستعادة زي ما المستخدم بيكتبها في النافذة.</summary>
    private async Task ConfirmRestoreAsync()
    {
        var admin = await Db.Users.FirstAsync(u => u.UserName == DbSeeder.DefaultAdminUserName);
        admin.PasswordHash = Service<IPasswordHasher>().Hash(AdminPassword);
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();
        var confirm = await Service<SensitiveActionService>().ConfirmAsync(AdminPassword, SensitiveActionService.BackupRestore);
        confirm.IsSuccess.Should().BeTrue(confirm.IsFailure ? confirm.Error.Message : string.Empty);
    }

    private static byte[] Head(string path, int length = 16)
    {
        using var stream = File.OpenRead(path);
        var buffer = new byte[length];
        var read = stream.Read(buffer, 0, length);
        return read == length ? buffer : buffer[..read];
    }

    private static bool IsPlainSqlite(string path) =>
        System.Text.Encoding.ASCII.GetString(Head(path)).StartsWith("SQLite format 3", StringComparison.Ordinal);

    [Fact]
    public async Task Backup_wipe_restore_gives_back_every_number()
    {
        await SeedBusinessDataAsync();
        var before = await FingerprintAsync();

        var backup = await Service<BackupService>().BackupAsync(_backupFolder, "manual");
        backup.IsSuccess.Should().BeTrue(backup.IsFailure ? backup.Error.Message : string.Empty);
        File.Exists(backup.Value).Should().BeTrue();
        BackupService.IsEncryptedBackup(backup.Value).Should().BeTrue("النسخة لازم تكون مشفرة افتراضيًا");

        // مسح القاعدة زي ما بيحصل في الكارثة: الملف وملفات WAL/SHM
        await Db.Database.CloseConnectionAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" })
        {
            var path = _database + suffix;
            if (File.Exists(path)) File.Delete(path);
        }
        File.Exists(_database).Should().BeFalse();

        // زي ما البرنامج بيعمل لما يتفتح على قاعدة ممسوحة: بيعمل مخطط فاضي الأول،
        // وبعدها المستخدم بيعمل استعادة من الشاشة.
        Db.ChangeTracker.Clear();
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();
        Db.ChangeTracker.Clear();
        (await Db.Customers.CountAsync()).Should().Be(0);

        // البرنامج بيعمل حساب مدير أول مرة بكلمة سر مولّدة. الاختبار بيحط كلمة سر معروفة
        // وبعدها بيأكدها زي ما المستخدم بيكتبها في نافذة التأكيد قبل الاستعادة.
        var admin = await Db.Users.FirstAsync(u => u.UserName == DbSeeder.DefaultAdminUserName);
        admin.PasswordHash = Service<IPasswordHasher>().Hash(AdminPassword);
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();
        (await Service<SensitiveActionService>().ConfirmAsync(AdminPassword, SensitiveActionService.BackupRestore))
            .IsSuccess.Should().BeTrue();

        var restore = await Service<RestoreService>().RestoreAsync(backup.Value, _safetyFolder);
        Console.WriteLine("RESTORE: " + (restore.IsSuccess ? "OK " + restore.Value : "FAIL " + restore.Error.Code + " " + restore.Error.Message));
        Console.WriteLine("DB exists=" + File.Exists(_database) + " size=" + (File.Exists(_database) ? new FileInfo(_database).Length : 0));
        Console.WriteLine("BACKUP files: " + string.Join(", ", Directory.GetFiles(_backupFolder).Select(Path.GetFileName)));
        Console.WriteLine("SAFETY files: " + string.Join(", ", Directory.GetFiles(_safetyFolder).Select(Path.GetFileName)));
        restore.IsSuccess.Should().BeTrue(restore.IsFailure ? restore.Error.Message : string.Empty);
        File.Exists(_database).Should().BeTrue();

        var after = await FingerprintAsync();
        after.Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task Database_and_backup_files_are_never_plain_sqlite()
    {
        await SeedBusinessDataAsync();

        IsPlainSqlite(_database).Should().BeFalse("قاعدة الشغل لازم تكون مشفرة بكلمة سر");

        var backup = await Service<BackupService>().BackupAsync(_backupFolder, "manual");
        backup.IsSuccess.Should().BeTrue();

        var plain = Directory.GetFiles(_backupFolder)
            .Where(f => !f.EndsWith(".manifest.json", StringComparison.OrdinalIgnoreCase))
            .Where(IsPlainSqlite)
            .ToList();
        plain.Should().BeEmpty("مفيش ملف صريح (غير مشفر) بيتساب في مجلد النسخ: " + string.Join(", ", plain));
    }

    [Fact]
    public async Task Corrupt_backup_is_refused_and_live_data_stays()
    {
        await SeedBusinessDataAsync();
        var before = await FingerprintAsync();

        var backup = await Service<BackupService>().BackupAsync(_backupFolder, "manual");
        backup.IsSuccess.Should().BeTrue();

        // تلف الملف: نكتب بايتات في نصه
        var bytes = await File.ReadAllBytesAsync(backup.Value);
        for (var i = bytes.Length / 2; i < Math.Min(bytes.Length, bytes.Length / 2 + 200); i++) bytes[i] = 0x00;
        await File.WriteAllBytesAsync(backup.Value, bytes);

        var restore = await Service<RestoreService>().RestoreAsync(backup.Value, _safetyFolder);
        restore.IsFailure.Should().BeTrue("نسخة تالفة ما توصلش لقاعدة الشغل");

        var after = await FingerprintAsync();
        after.Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task Restore_on_another_device_works_with_the_saved_backup_passphrase()
    {
        await SeedBusinessDataAsync();
        var before = await FingerprintAsync();
        var devicePassphrase = BackupCrypto.Passphrase!;
        var backup = await Service<BackupService>().BackupAsync(_backupFolder, "manual");
        backup.IsSuccess.Should().BeTrue();

        // جهاز تاني: مفيش ملف مفتاح النسخ بتاع الجهاز الأول، فالمفتاح الافتراضي مختلف.
        BackupCrypto.Passphrase = BackupKeyStore.Generate();
        await ConfirmRestoreAsync();
        var restore = await Service<RestoreService>().RestoreAsync(backup.Value, _safetyFolder, devicePassphrase);
        restore.IsSuccess.Should().BeTrue(restore.IsFailure ? restore.Error.Message : string.Empty);

        var after = await FingerprintAsync();
        after.Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task Backup_while_the_database_is_being_written_is_still_restorable()
    {
        await SeedBusinessDataAsync();

        using var stop = new CancellationTokenSource();
        // DbContext مش آمن على أكتر من ثريد: الكاتب بيفتح كونتكست بتاعه على نفس الملف.
        var writerOptions = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={_database};Password={Passphrase}").Options;
        var writing = Task.Run(async () =>
        {
            await using var writerDb = new AppDbContext(writerOptions);
            var number = 1000;
            while (!stop.IsCancellationRequested)
            {
                writerDb.Invoices.Add(new Invoice
                {
                    InvoiceNumber = $"INV-B{number++}", CustomerId = 1, InvoiceDate = new DateOnly(2026, 4, 1),
                    Kind = "sale", Status = "posted", Subtotal = 100m, VatAmount = 14m, Total = 114m,
                    VatRatePct = 14m, FxRate = 1m, CurrencyCode = "EGP", PaidAmount = 0m, DiscountKind = "amount",
                    CreatedAt = DateTime.UtcNow
                });
                try { await writerDb.SaveChangesAsync(); } catch (DbUpdateException) { }
                await Task.Delay(15);
            }
        });

        await Task.Delay(200);
        var backup = await Service<BackupService>().BackupAsync(_backupFolder, "manual");
        stop.Cancel();
        await writing;

        backup.IsSuccess.Should().BeTrue(backup.IsFailure ? backup.Error.Message : string.Empty);

        // النسخة لازم تفتح وتكون متسقة: نستعيدها في مجلد تاني ونتأكد إن القاعدة سليمة وفيها فواتير.
        await Db.Database.CloseConnectionAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Db.ChangeTracker.Clear();
        await ConfirmRestoreAsync();
        var restore = await Service<RestoreService>().RestoreAsync(backup.Value, _safetyFolder);
        restore.IsSuccess.Should().BeTrue(restore.IsFailure ? restore.Error.Message : string.Empty);

        // النسخة لحظة متسقة: الفواتير اللي كانت محفوظة وقت النسخة كلها موجودة، ومفيش صف نصّه.
        var invoices = await Db.Invoices.CountAsync();
        invoices.Should().BeGreaterThanOrEqualTo(30);
        (await Db.Database.SqlQueryRaw<string>("PRAGMA integrity_check").ToListAsync())
            .Should().ContainSingle().Which.Should().Be("ok");
    }

    [Fact]
    public async Task Restore_with_wrong_passphrase_is_refused()
    {
        await SeedBusinessDataAsync();
        var before = await FingerprintAsync();
        var backup = await Service<BackupService>().BackupAsync(_backupFolder, "manual");
        backup.IsSuccess.Should().BeTrue();

        // جهاز تاني: مفتاح النسخ مختلف، والمستخدم كتب كلمة سر غلط
        BackupCrypto.Passphrase = "wrong-device-passphrase";
        try
        {
            var restore = await Service<RestoreService>().RestoreAsync(backup.Value, _safetyFolder, "another-wrong-one");
            restore.IsFailure.Should().BeTrue("مفتاح غلط ما يفتحش النسخة");
        }
        finally
        {
            BackupCrypto.Passphrase = null;
        }

        var after = await FingerprintAsync();
        after.Should().BeEquivalentTo(before);
    }
}


/// <summary>
/// النسخ المجدول: بيتنفذ لما الميعاد يجي، بيتخزن في المجلد اللي المستخدم اختاره،
/// والنسخ القديمة بتتقلم — بس بالكامل (قاعدة + ملفات + بيان) مش ملف ملف.
/// </summary>
[Collection("backup-serial")]
public sealed class ScheduledBackupTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"allam-sched-{Guid.NewGuid():N}");
    private readonly string _database;
    private readonly string _backupFolder;
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;
    private readonly MutableClock _clock = new(new DateTime(2026, 3, 1, 6, 0, 0, DateTimeKind.Utc));

    public ScheduledBackupTests()
    {
        Directory.CreateDirectory(_root);
        _database = Path.Combine(_root, "allam.db");
        _backupFolder = Path.Combine(_root, "backups");
        Directory.CreateDirectory(_backupFolder);

        BackupCrypto.ExtraSecret = "Sched-2026-Strong";
        BackupCrypto.Passphrase = BackupKeyStore.LoadOrCreate(BackupKeyStore.PathFor(_database));

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_database};Password=Sched-2026-Strong");
        services.AddSingleton<IClock>(_clock);
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();

        var user = _scope.ServiceProvider.GetRequiredService<ICurrentUser>();
        user.SignIn(new SessionUser
        {
            UserId = 1, UserName = "admin", FullName = "مدير", RoleName = "مدير النظام", CanViewCost = true,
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
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private AppDbContext Db => _scope.ServiceProvider.GetRequiredService<AppDbContext>();
    private T Service<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();

    private sealed class MutableClock : IClock
    {
        public MutableClock(DateTime start) => UtcNow = start;
        public DateTime UtcNow { get; set; }
        public DateOnly Today => DateOnly.FromDateTime(UtcNow);
    }

    [Fact]
    public async Task Scheduled_backup_runs_and_prunes_whole_sets()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();

        var settings = Service<AdminSettingsService>();
        (await settings.SaveBackupScheduleAsync(new BackupScheduleSettings(true, "00:00", _backupFolder, 2)))
            .IsSuccess.Should().BeTrue();

        for (var day = 0; day < 3; day++)
        {
            _clock.UtcNow = new DateTime(2026, 3, 1 + day, 6, 0, 0, DateTimeKind.Utc);
            var run = await Service<ScheduledBackupService>().RunDueAsync();
            run.IsSuccess.Should().BeTrue(run.IsFailure ? run.Error.Message : string.Empty);
            run.Value.Should().NotBeNull($"النسخة المجدولة لازم تشتغل يوم {1 + day}");
        }

        var files = Directory.GetFiles(_backupFolder).Select(Path.GetFileName).ToList();
        var sets = files.Where(f => f!.EndsWith(".db.enc", StringComparison.Ordinal)).ToList();
        sets.Should().HaveCount(2, "المحفوظ نسختين بس حسب الإعداد");

        foreach (var set in sets)
        {
            var baseName = set![..^".enc".Length];
            files.Should().Contain(set + ".manifest.json", "كل نسخة محفوظة لازم بيانها يفضل");
            files.Should().Contain(baseName + "_assets.zip.enc", "كل نسخة محفوظة لازم ملفاتها تفضل");
        }

        var orphans = files
            .Where(f => f!.EndsWith(".manifest.json", StringComparison.Ordinal))
            .Where(f => !sets.Any(s => f!.StartsWith(s![..^".enc".Length], StringComparison.Ordinal)))
            .ToList();
        orphans.Should().BeEmpty("مفيش بيان بيتمسح صاحبه أو بيفضل لوحده");
    }
}
