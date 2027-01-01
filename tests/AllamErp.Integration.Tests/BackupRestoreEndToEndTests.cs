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
[Collection(BackupCryptoStaticsCollection.Name)]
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
        TestFiles.Delete(_root, recursive: true);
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

        // الموظفون اللي سطور المرتبات بتشاور عليهم — من غيرهم الربط الجديد بيمنع الحفظ.
        for (var i = 1; i <= 5; i++)
        {
            Db.Employees.Add(new Employee
            {
                Code = $"E{i:D3}", FullName = $"موظف {i}", Department = "خياطة", PayType = "monthly",
                BaseSalaryOrRate = 5000m + i, HireDate = new DateOnly(2025, 1, 1), Status = "active",
                CreatedAt = new DateTime(2026, 1, 1)
            });
        }

        await Db.SaveChangesAsync();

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

    /// <summary>
    /// قراءة رأس الملف مع مشاركة القراءة والكتابة والحذف: قاعدة الشغل ممكن تكون مفتوحة
    /// عند اتصال SQLite في نفس العملية، وFile.OpenRead الافتراضي بيفشل على ويندوز
    /// بـ«being used by another process».
    /// </summary>
    private static byte[] Head(string path, int length = 16) => TestFiles.ReadHead(path, length);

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
            TestFiles.Delete(path);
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
        var bytes = await TestFiles.ReadAllBytesAsync(backup.Value);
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
    /// <summary>
    /// المحاولة الفاشلة بتتسجل بحجم صفر — الكارت لازم يعرض آخر نسخة ناجحة مش آخر محاولة.
    /// </summary>
    [Fact]
    public void Last_successful_backup_ignores_a_later_failed_attempt()
    {
        var ok = new AllamErp.Domain.Entities.BackupLog
        {
            FilePath = "/backups/ok.db", SizeBytes = 1_500_000, IntegrityOk = true,
            TriggerType = "manual", At = new DateTime(2026, 12, 30, 23, 0, 0, DateTimeKind.Utc),
        };
        var failed = new AllamErp.Domain.Entities.BackupLog
        {
            FilePath = "/backups/failed.db", SizeBytes = 0, IntegrityOk = false,
            TriggerType = "manual", At = new DateTime(2026, 12, 30, 23, 50, 0, DateTimeKind.Utc),
        };
        var restore = new AllamErp.Domain.Entities.BackupLog
        {
            FilePath = "/backups/pre-restore.db", SizeBytes = 900_000, IntegrityOk = true,
            TriggerType = "restore", At = new DateTime(2026, 12, 30, 23, 55, 0, DateTimeKind.Utc),
        };

        var picked = BackupHealthService.LastSuccessful(new[] { ok, failed, restore });

        picked.Should().NotBeNull();
        picked!.At.Should().Be(ok.At, "المحاولة الفاشلة والنسخة اللي قبل الاستعادة مش «آخر نسخة»");
        picked.SizeBytes.Should().Be(1_500_000);
    }

    /// <summary>
    /// البانر «مفيش نسخة احتياطية ناجحة لسه» مصدره BackupHealth من سجل النسخ — لازم يختفي لوحده بعد أول نسخة ناجحة.
    /// </summary>
    [Fact]
    public async Task Backup_health_headline_clears_after_a_successful_backup()
    {
        await SeedBusinessDataAsync();

        var backup = await Service<BackupService>().BackupAsync(_backupFolder, "manual");
        backup.IsSuccess.Should().BeTrue(backup.IsFailure ? backup.Error.Message : string.Empty);

        var health = await Service<BackupHealthService>().HealthAsync();
        health.LastSuccessAt.Should().NotBeNull("النسخة الناجحة لازم تتسجل في السجل");
        health.HeadlineAr.Should().NotContain("مفيش نسخة احتياطية ناجحة لسه",
            "البانر لازم يختفي لوحده بعد أول نسخة ناجحة، من غير ما حد يقفله");
    }

    /// <summary>
    /// مجلد مش موجود/مش قابل للكتابة: الرسالة لازم تقول السبب والمسار — ممنوع فشل صامت.
    /// </summary>
    [Fact]
    public async Task Backup_into_a_missing_folder_fails_with_the_path_in_the_message()
    {
        await SeedBusinessDataAsync();

        var missing = Path.Combine(_backupFolder, "no-such-subdir", "deeper");
        var backup = await Service<BackupService>().BackupAsync(missing, "manual");

        backup.IsFailure.Should().BeTrue("النسخة مش ممكن تنجح في مجلد مش موجود");
        backup.Error.Message.Should().Contain(missing, "رسالة الفشل لازم تذكر المسار اللي فشلت فيه");
    }

    /// <summary>
    /// النسخة اليدوية لازم تتكتب على الديسك بملف حقيقي وحجم معقول — مش بس تسجّل «نجحت» في السجل.
    /// </summary>
    [Fact]
    public async Task Manual_backup_writes_a_real_file_on_disk_with_a_reasonable_size()
    {
        await SeedBusinessDataAsync();

        var backup = await Service<BackupService>().BackupAsync(_backupFolder, "manual");
        backup.IsSuccess.Should().BeTrue(backup.IsFailure ? backup.Error.Message : string.Empty);

        var info = new FileInfo(backup.Value);
        Console.WriteLine($"BACKUP PATH = {info.FullName} | SIZE = {info.Length} bytes");
        info.Exists.Should().BeTrue("النسخة لازم تكون موجودة على الديسك بعد ما السجل يقول نجحت");
        info.Length.Should().BeGreaterThan(10_000, "نسخة قاعدة فيها بيانات مش ممكن تكون أصغر من ١٠ كيلوبايت");
    }
}


/// <summary>
/// النسخ المجدول: بيتنفذ لما الميعاد يجي، بيتخزن في المجلد اللي المستخدم اختاره،
/// والنسخ القديمة بتتقلم — بس بالكامل (قاعدة + ملفات + بيان) مش ملف ملف.
/// </summary>
[Collection(BackupCryptoStaticsCollection.Name)]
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
        TestFiles.Delete(_root, recursive: true);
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

    /// <summary>
    /// الأسبوعي: بيشتغل في اليوم المختار بس. باقي الأيام مفيش نسخة ولا محاولة،
    /// وفي اليوم المختار نسخة واحدة بس.
    /// </summary>
    [Fact]
    public async Task Weekly_schedule_runs_only_on_the_chosen_day()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();

        var start = new DateTime(2026, 3, 1, 6, 0, 0, DateTimeKind.Utc);
        var chosen = DayOfWeek.Friday;
        var other = chosen == DayOfWeek.Sunday ? DayOfWeek.Monday : DayOfWeek.Sunday;

        var settings = Service<AdminSettingsService>();
        (await settings.SaveBackupScheduleAsync(new BackupScheduleSettings(true, "00:00", _backupFolder, 5,
                "weekly", chosen.ToString())))
            .IsSuccess.Should().BeTrue();

        var skipDay = NextWeekday(start, other);
        _clock.UtcNow = skipDay;
        var skipped = await Service<ScheduledBackupService>().RunDueAsync();
        skipped.IsSuccess.Should().BeTrue();
        skipped.Value.Should().BeNull("اليوم ده مش يوم النسخة");
        Directory.GetFiles(_backupFolder).Should().BeEmpty("مفيش نسخة في يوم مش مختار");
        (await settings.BackupLastAttemptAsync()).Should().BeNull("يوم مش مختار ميتحسبش محاولة");

        _clock.UtcNow = NextWeekday(skipDay, chosen);
        var ran = await Service<ScheduledBackupService>().RunDueAsync();
        ran.IsSuccess.Should().BeTrue(ran.IsFailure ? ran.Error.Message : string.Empty);
        ran.Value.Should().NotBeNull("اليوم المختار يوم النسخة");

        var again = await Service<ScheduledBackupService>().RunDueAsync();
        again.Value.Should().BeNull("نسخة واحدة في اليوم حتى لو المؤقت نادى تاني");
    }

    /// <summary>
    /// الفشل المتتالي: بيتحسب مرة واحدة في اليوم، وبعد ٣ فشل تنبيه واحد لكل المستخدمين،
    /// وأول نسخة ناجحة بتصفّر العدّاد وتفتح سلسلة جديدة.
    /// </summary>
    [Fact]
    public async Task Three_consecutive_failures_alert_once_and_success_resets()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();

        var settings = Service<AdminSettingsService>();
        (await settings.SaveBackupScheduleAsync(new BackupScheduleSettings(true, "00:00", _backupFolder, 5)))
            .IsSuccess.Should().BeTrue();

        Directory.Delete(_backupFolder, recursive: true);

        const string alertTitle = "النسخ الاحتياطي فشل";
        var start = new DateTime(2026, 3, 1, 6, 0, 0, DateTimeKind.Utc);

        for (var day = 0; day < 3; day++)
        {
            _clock.UtcNow = start.AddDays(day);
            var failed = await Service<ScheduledBackupService>().RunDueAsync();
            failed.IsFailure.Should().BeTrue("النسخة لازم تفشل والمجلد مش موجود");
            (await settings.BackupConsecutiveFailuresAsync()).Should().Be(day + 1);
        }

        var activeUsers = await Db.Users.CountAsync(u => u.IsActive);
        activeUsers.Should().BeGreaterThan(0);
        var alerts = await Db.UserNotifications.AsNoTracking()
            .Where(n => n.Title.StartsWith(alertTitle)).CountAsync();
        alerts.Should().Be(activeUsers, "بعد ٣ فشل متتالي تنبيه واحد لكل مستخدم نشط");

        var failedLogs = await Db.BackupLogs.AsNoTracking()
            .Where(b => b.TriggerType == "scheduled-failed").CountAsync();
        failedLogs.Should().Be(3, "كل فشل بيتسجل في سجل النسخ");

        _clock.UtcNow = start.AddDays(3);
        (await Service<ScheduledBackupService>().RunDueAsync()).IsFailure.Should().BeTrue();
        (await settings.BackupConsecutiveFailuresAsync()).Should().Be(4);
        (await Db.UserNotifications.AsNoTracking().Where(n => n.Title.StartsWith(alertTitle)).CountAsync())
            .Should().Be(activeUsers, "التنبيه مرة واحدة لكل سلسلة فشل مش كل يوم");

        Directory.CreateDirectory(_backupFolder);
        _clock.UtcNow = start.AddDays(4);
        var ok = await Service<ScheduledBackupService>().RunDueAsync();
        ok.IsSuccess.Should().BeTrue(ok.IsFailure ? ok.Error.Message : string.Empty);
        ok.Value.Should().NotBeNull();
        (await settings.BackupConsecutiveFailuresAsync()).Should().Be(0, "النجاح بيصفّر عدّاد الفشل");
        (await settings.BackupFailureAlertedAsync()).Should().BeFalse("سلسلة فشل جديدة تبدأ من الأول");

        Directory.Delete(_backupFolder, recursive: true);
        _clock.UtcNow = start.AddDays(5);
        (await Service<ScheduledBackupService>().RunDueAsync()).IsFailure.Should().BeTrue();
        (await settings.BackupConsecutiveFailuresAsync()).Should().Be(1);
        (await Db.UserNotifications.AsNoTracking().Where(n => n.Title.StartsWith(alertTitle)).CountAsync())
            .Should().Be(activeUsers, "فشل واحد جديد مش كفاية لتنبيه");
    }

    /// <summary>أول تاريخ من <paramref name="from"/> (شامل) بيوافق اليوم المطلوب.</summary>
    private static DateTime NextWeekday(DateTime from, DayOfWeek day)
    {
        var date = from;
        for (var i = 0; i < 8; i++)
        {
            if (date.DayOfWeek == day) return date;
            date = date.AddDays(1);
        }

        return date;
    }
}


/// <summary>
/// سيناريو العميل الجديد: جهاز نضيف (قاعدة فاضية + مفتاح نسخ جديد) → استعادة نسخة جهاز تاني →
/// البيانات والرسومات ترجع، والترخيص **مش** بيرجع مع القاعدة لأنه مربوط بالجهاز ومخزّن في ملف
/// مستقل — لازم يتفعّل على الجهاز الجديد.
/// </summary>
[Collection(BackupCryptoStaticsCollection.Name)]
public sealed class NewDeviceRestoreTests : IDisposable
{
    private const string DbPassword = "NewDevice-DB-2026";

    private readonly string _deviceA = Path.Combine(Path.GetTempPath(), $"allam-devA-{Guid.NewGuid():N}");
    private readonly string _deviceB = Path.Combine(Path.GetTempPath(), $"allam-devB-{Guid.NewGuid():N}");
    private readonly string _assetsRoot = Path.Combine(WorkspaceAssets.Root, "designs", $"probe-{Guid.NewGuid():N}");
    private readonly string _backupFolder;

    public NewDeviceRestoreTests()
    {
        Directory.CreateDirectory(_deviceA);
        Directory.CreateDirectory(_deviceB);
        Directory.CreateDirectory(_assetsRoot);
        _backupFolder = Path.Combine(_deviceA, "backups");
        Directory.CreateDirectory(_backupFolder);
    }

    public void Dispose()
    {
        BackupCrypto.ExtraSecret = null;
        BackupCrypto.Passphrase = null;
        TestFiles.Delete(_assetsRoot, recursive: true);
        TestFiles.Delete(_deviceA, recursive: true);
        TestFiles.Delete(_deviceB, recursive: true);
    }

    private static (ServiceProvider Provider, IServiceScope Scope, string Database) Device(string folder, string passphrase)
    {
        var database = Path.Combine(folder, "allam.db");
        BackupCrypto.ExtraSecret = DbPassword;
        BackupCrypto.Passphrase = passphrase;

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={database};Password={DbPassword}");
        var provider = services.BuildServiceProvider();
        var scope = provider.CreateScope();
        var user = scope.ServiceProvider.GetRequiredService<ICurrentUser>();
        user.SignIn(new SessionUser
        {
            UserId = 1, UserName = "admin", FullName = "مدير", RoleName = "مدير النظام", CanViewCost = true,
            Permissions = typeof(Modules).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.FieldType == typeof(string))
                .Select(f => (string)f.GetValue(null)!)
                .ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
        });
        return (provider, scope, database);
    }

    [Fact]
    public async Task New_device_restores_data_and_artwork_but_licence_stays_per_machine()
    {
        // ===== الجهاز الأول: بيانات + رسمة + نسخة =====
        var passphraseA = BackupKeyStore.Generate();
        var (providerA, scopeA, databaseA) = Device(_deviceA, passphraseA);
        string backupPath;
        Dictionary<string, decimal> before;
        try
        {
            var db = scopeA.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.EnsureCreatedAsync();
            await scopeA.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();

            db.Customers.Add(new Customer { Code = "C1", Name = "عميل الجهاز الأول", CreatedAt = new DateTime(2026, 1, 1) });
            db.Items.Add(new Item
            {
                Sku = "ITM-1", Name = "صنف", BaseUnit = "قطعة", SalePrice = 150m, AvgCost = 90m, IsActive = true,
                CreatedAt = new DateTime(2026, 1, 1)
            });
            await db.SaveChangesAsync();
            db.Invoices.Add(new Invoice
            {
                InvoiceNumber = "INV-1", CustomerId = 1, InvoiceDate = new DateOnly(2026, 5, 1), Kind = "sale",
                Status = "posted", Subtotal = 1500m, VatAmount = 210m, Total = 1710m, VatRatePct = 14m, FxRate = 1m,
                CurrencyCode = "EGP", PaidAmount = 0m, DiscountKind = "amount", CreatedAt = new DateTime(2026, 5, 1)
            });
            await db.SaveChangesAsync();

            // رسمة على الجهاز الأول (مش جوه القاعدة)
            await File.WriteAllBytesAsync(Path.Combine(_assetsRoot, "design.png"), new byte[] { 1, 2, 3, 4, 5 });

            before = new Dictionary<string, decimal>
            {
                ["customers"] = await db.Customers.CountAsync(),
                ["items"] = await db.Items.CountAsync(),
                ["invoices"] = await db.Invoices.CountAsync(),
                ["total"] = await db.Invoices.SumAsync(i => (decimal?)i.Total) ?? 0m
            };

            var backup = await scopeA.ServiceProvider.GetRequiredService<BackupService>()
                .BackupAsync(_backupFolder, "manual");
            backup.IsSuccess.Should().BeTrue(backup.IsFailure ? backup.Error.Message : string.Empty);
            backupPath = backup.Value;
        }
        finally
        {
            scopeA.Dispose();
            providerA.Dispose();
        }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        // الجهاز الأول «اختفى»: نمسح الرسمة وملف مفتاح النسخ بتاعه
        TestFiles.Delete(Path.Combine(_assetsRoot, "design.png"));
        File.Exists(Path.Combine(_deviceA, "backup.key")).Should().BeFalse("الجهاز الجديد مالوش مفتاح النسخ بتاع الأول");

        // ===== الجهاز الثاني: تثبيت نضيف + استعادة =====
        var passphraseB = BackupKeyStore.Generate();
        var (providerB, scopeB, databaseB) = Device(_deviceB, passphraseB);
        try
        {
            var db = scopeB.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.EnsureCreatedAsync();
            await scopeB.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();

            // الترخيص سجل مستقل مربوط بالجهاز — الجهاز الجديد ماعندهوش
            var licenceRecord = Path.Combine(_deviceB, "license.record");
            File.Exists(licenceRecord).Should().BeFalse();
            var licence = scopeB.ServiceProvider.GetRequiredService<ILicenseService>();
            licence.CloudSummary.Should().BeNull("الترخيص مش بيرجع مع القاعدة — بيتفعّل على الجهاز الجديد");

            // التأكيد زي ما المدير بيكتب كلمة سرّه
            var admin = await db.Users.FirstAsync(u => u.UserName == DbSeeder.DefaultAdminUserName);
            admin.PasswordHash = scopeB.ServiceProvider.GetRequiredService<IPasswordHasher>().Hash("Device-B-2026");
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            (await scopeB.ServiceProvider.GetRequiredService<SensitiveActionService>()
                .ConfirmAsync("Device-B-2026", SensitiveActionService.BackupRestore)).IsSuccess.Should().BeTrue();

            var safety = Path.Combine(_deviceB, "safety");
            Directory.CreateDirectory(safety);
            var restore = await scopeB.ServiceProvider.GetRequiredService<RestoreService>()
                .RestoreAsync(backupPath, safety, passphraseA);
            restore.IsSuccess.Should().BeTrue(restore.IsFailure ? restore.Error.Message : string.Empty);

            db.ChangeTracker.Clear();
            var after = new Dictionary<string, decimal>
            {
                ["customers"] = await db.Customers.CountAsync(),
                ["items"] = await db.Items.CountAsync(),
                ["invoices"] = await db.Invoices.CountAsync(),
                ["total"] = await db.Invoices.SumAsync(i => (decimal?)i.Total) ?? 0m
            };
            after.Should().BeEquivalentTo(before);

            // الرسومات رجعت من أرشيف النسخة
            File.Exists(Path.Combine(_assetsRoot, "design.png"))
                .Should().BeTrue("ملفات التصميم جزء من النسخة وترجع مع الاستعادة");
        }
        finally
        {
            scopeB.Dispose();
            providerB.Dispose();
        }
    }

}
