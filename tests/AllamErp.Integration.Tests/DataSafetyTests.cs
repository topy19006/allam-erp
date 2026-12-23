using System.IO.Compression;
using System.Reflection;
using AllamErp.Application.Abstractions;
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
/// القسم ٣ من قائمة التحسينات: سلامة البيانات والنسخ الاحتياطي — البنود ٥١ إلى ٧٠.
/// كل اختبار بيبني قاعدة SQLite حقيقية في ملف مؤقت، عشان نتحقق من سلوك الملف مش من InMemory.
/// </summary>
public sealed class DataSafetyTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-safety-{Guid.NewGuid():N}.db");
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"allam-erp-safety-{Guid.NewGuid():N}");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public DataSafetyTests()
    {
        Directory.CreateDirectory(_folder);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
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
    }

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { if (File.Exists(_path)) File.Delete(_path); } catch (IOException) { }
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private AppDbContext Db => _scope.ServiceProvider.GetRequiredService<AppDbContext>();
    private T Service<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();

    private async Task SeedAsync()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();
    }

    // ===== بند ٥١: الفلتر العام للحذف الناعم =====

    [Fact]
    public async Task Soft_deleted_rows_disappear_from_every_query_that_forgets_the_filter()
    {
        await SeedAsync();

        var customer = new Customer { Code = "C-DEL", Name = "عميل هيتحذف", Balance = 500m };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();

        customer.IsDeleted = true;
        await Db.SaveChangesAsync();

        // استعلام «ناسي» الفلتر اليدوي: لازم يرجّع صفر
        (await Db.Customers.CountAsync(c => c.Code == "C-DEL")).Should().Be(0);
        (await Db.Customers.SumAsync(c => c.Balance)).Should().Be(0m);

        // والوصول للسجل المحذوف متاح صراحةً
        var stored = await Db.Customers.IgnoreQueryFilters().SingleAsync(c => c.Code == "C-DEL");
        stored.IsDeleted.Should().BeTrue();
    }

    // ===== بند ٦٥: الكود الفريد يتحرر بعد الحذف الناعم =====

    [Fact]
    public async Task A_soft_deleted_sku_can_be_reused_by_a_new_item()
    {
        await SeedAsync();

        var first = new Item { Sku = "SKU-REUSE", Name = "صنف قديم" };
        Db.Items.Add(first);
        await Db.SaveChangesAsync();

        first.IsDeleted = true;
        await Db.SaveChangesAsync();

        Db.Items.Add(new Item { Sku = "SKU-REUSE", Name = "صنف جديد بنفس الكود" });
        var saved = await Record.ExceptionAsync(() => Db.SaveChangesAsync());
        saved.Should().BeNull("الفهرس الفريد جزئي، فالكود بيتحرر مع الحذف الناعم");
    }

    // ===== بنود ٥٢ و٥٣ و٥٤: الفحص والإصلاح =====

    [Fact]
    public async Task Integrity_check_finds_paid_amount_that_does_not_match_the_payments_and_the_fix_corrects_it()
    {
        await SeedAsync();
        var customer = new Customer { Code = "C-FIX", Name = "عميل" };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();

        var invoice = new Invoice
        {
            InvoiceNumber = "INV-FIX-1", CustomerId = customer.Id, InvoiceDate = new DateOnly(2026, 12, 1),
            Status = "issued", Subtotal = 100m, Total = 100m, PaidAmount = 999m
        };
        Db.Invoices.Add(invoice);
        await Db.SaveChangesAsync();
        Db.InvoicePayments.Add(new InvoicePayment
        {
            InvoiceId = invoice.Id, PaymentDate = new DateOnly(2026, 12, 2), Amount = 40m, Method = "cash"
        });
        await Db.SaveChangesAsync();

        var integrity = Service<DataIntegrityService>();
        var issues = await integrity.CheckAsync();
        issues.Should().Contain(i => i.Code == "invoice.paidMismatch" && i.Reference == "INV-FIX-1");
        issues.Single(i => i.Code == "invoice.paidMismatch").FixKey.Should().Be(FixKeys.InvoicePaid);

        var preview = await integrity.PreviewFixAsync(FixKeys.InvoicePaid);
        preview.IsSuccess.Should().BeTrue();
        preview.Value.Affected.Should().Be(1);

        (await integrity.ApplyFixAsync(FixKeys.InvoicePaid)).IsSuccess.Should().BeTrue();
        var fixedInvoice = await Db.Invoices.AsNoTracking().SingleAsync(i => i.InvoiceNumber == "INV-FIX-1");
        fixedInvoice.PaidAmount.Should().Be(40m);
    }

    [Fact]
    public async Task Extra_checks_catch_an_invoice_without_an_entry_and_a_negative_cash_box()
    {
        await SeedAsync();
        var customer = new Customer { Code = "C-2", Name = "عميل" };
        Db.Customers.Add(customer);
        Db.CashBoxes.Add(new CashBox { Code = "BOX-1", Name = "خزنة", Balance = -5m, AccountCode = "1110" });
        await Db.SaveChangesAsync();

        Db.Invoices.Add(new Invoice
        {
            InvoiceNumber = "INV-NOENTRY", CustomerId = customer.Id, InvoiceDate = new DateOnly(2026, 12, 2),
            Status = "issued", Subtotal = 50m, Total = 50m
        });
        await Db.SaveChangesAsync();

        var issues = await Service<DataIntegrityService>().CheckAsync();
        issues.Should().Contain(i => i.Code == "invoice.noEntry");
        issues.Should().Contain(i => i.Code == "cash.negative");
    }

    [Fact]
    public async Task Every_check_is_recorded_with_its_counts_and_trigger()
    {
        await SeedAsync();

        var run = await Service<DataIntegrityService>().RunAndRecordAsync("startup");

        run.Id.Should().BeGreaterThan(0);
        run.TriggerType.Should().Be("startup");
        (await Db.IntegrityCheckRuns.CountAsync()).Should().Be(1);
        (await Service<DataIntegrityService>().LatestAsync("data")).Should().NotBeNull();
    }

    // ===== بنود ٥٥ و٥٦ و٥٧: النسخ الاحتياطي =====

    [Fact]
    public async Task A_stale_backup_is_flagged_and_a_fresh_one_clears_it()
    {
        await SeedAsync();
        var clock = Service<IClock>();

        Db.BackupLogs.Add(new BackupLog
        {
            FilePath = Path.Combine(_folder, "old.db"), TriggerType = "scheduled", IntegrityOk = true,
            At = clock.UtcNow.AddHours(-30), SizeBytes = 10
        });
        await Db.SaveChangesAsync();

        var health = Service<BackupHealthService>();
        var stale = await health.HealthAsync();
        stale.IsStale.Should().BeTrue();
        stale.HeadlineAr.Should().Contain("ساعة");

        (await Service<BackupService>().BackupAsync(_folder, "manual")).IsSuccess.Should().BeTrue();
        (await health.HealthAsync()).IsStale.Should().BeFalse();
    }

    [Fact]
    public async Task A_backup_is_copied_to_the_off_machine_folder_when_configured()
    {
        await SeedAsync();
        var mirror = Path.Combine(_folder, "mirror");
        Db.AppSettings.Add(new AppSetting { Key = BackupHealthService.MirrorFolderKey, Value = mirror });
        await Db.SaveChangesAsync();

        var backup = await Service<BackupService>().BackupAsync(_folder, "manual");
        backup.IsSuccess.Should().BeTrue();

        Directory.Exists(mirror).Should().BeTrue();
        Directory.GetFiles(mirror).Should().ContainSingle(f => Path.GetFileName(f) == Path.GetFileName(backup.Value));
    }

    [Fact]
    public async Task Restore_test_opens_the_backup_and_counts_its_rows()
    {
        await SeedAsync();
        Db.Customers.Add(new Customer { Code = "C-RT", Name = "عميل" });
        await Db.SaveChangesAsync();

        var backup = await Service<BackupService>().BackupAsync(_folder, "manual");
        backup.IsSuccess.Should().BeTrue();

        var health = Service<DatabaseHealthService>();
        var result = await health.TestRestoreAsync(backup.Value);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        result.Value.TableCount.Should().BeGreaterThan(10);
        result.Value.RowCount.Should().BeGreaterThan(0);

        (await health.LastRestoreTestAsync())!.Ok.Should().BeTrue();
    }

    [Fact]
    public async Task Restore_test_rejects_a_file_that_is_not_a_database()
    {
        await SeedAsync();
        var junk = Path.Combine(_folder, "junk.db");
        await File.WriteAllTextAsync(junk, "not a database");

        var result = await Service<DatabaseHealthService>().TestRestoreAsync(junk);
        result.IsFailure.Should().BeTrue();
        (await Service<DatabaseHealthService>().LastRestoreTestAsync())!.Ok.Should().BeFalse();
    }

    // ===== بند ٦٣: الترقية على قاعدة قديمة =====

    [Fact]
    public async Task Upgrade_adds_missing_tables_and_indexes_to_a_legacy_database()
    {
        await SeedAsync();
        Db.Customers.Add(new Customer { Code = "C-UP", Name = "عميل قبل الترقية" });
        await Db.SaveChangesAsync();

        // بنشيل جداول القسم الجديدة وبنرجّع إصدار القاعدة لأصفار — زي قاعدة محمد القديمة
        await Db.Database.ExecuteSqlRawAsync("DROP TABLE IF EXISTS \"IntegrityCheckIssues\"");
        await Db.Database.ExecuteSqlRawAsync("DROP TABLE IF EXISTS \"IntegrityCheckRuns\"");
        await Db.Database.ExecuteSqlRawAsync("DROP TABLE IF EXISTS \"RestoreTestRuns\"");
        await Db.Database.ExecuteSqlRawAsync("DROP INDEX IF EXISTS \"IX_Items_Sku\"");
        await Db.Database.ExecuteSqlRawAsync("CREATE UNIQUE INDEX \"IX_Items_Sku\" ON \"Items\" (\"Sku\")");
        await Db.Database.ExecuteSqlRawAsync("PRAGMA user_version = 0");

        var upgrade = await Service<DatabaseUpgradeService>().UpgradeAsync(_folder);
        upgrade.IsSuccess.Should().BeTrue(upgrade.IsFailure ? upgrade.Error.Message : string.Empty);
        upgrade.Value.FromVersion.Should().Be(1);
        upgrade.Value.ToVersion.Should().Be(DatabaseUpgradeService.CurrentVersion);
        File.Exists(upgrade.Value.BackupPath).Should().BeTrue("الترقية بتاخد نسخة أمان قبلها");

        // البيانات القديمة لسه موجودة، والجداول الجديدة اتعملت، والفهرس بقى جزئي
        (await Db.Customers.CountAsync(c => c.Code == "C-UP")).Should().Be(1);
        (await Db.IntegrityCheckRuns.CountAsync()).Should().Be(0);
        var indexSql = await IndexSqlAsync("IX_Items_Sku");
        indexSql.Should().Contain("WHERE", "الفهرس بقى جزئي على السجلات غير المحذوفة");
    }

    private async Task<string?> IndexSqlAsync(string name)
    {
        var connection = Db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open) await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT sql FROM sqlite_master WHERE type = 'index' AND name = '{name}'";
        return (await command.ExecuteScalarAsync())?.ToString();
    }

    // ===== بند ٦١ و٦٢: المرفقات =====

    [Fact]
    public async Task Orphan_files_on_disk_are_found_and_can_be_quarantined()
    {
        await SeedAsync();
        var attachments = Path.Combine(_folder, "attachments");
        Directory.CreateDirectory(attachments);
        var used = Path.Combine(attachments, "used.pdf");
        var orphan = Path.Combine(attachments, "orphan.pdf");
        await File.WriteAllTextAsync(used, "invoice");
        await File.WriteAllTextAsync(orphan, "nothing points here");

        Db.Expenses.Add(new Expense
        {
            Title = "مصروف", Category = "تشغيل", ExpenseDate = new DateOnly(2026, 12, 1), Amount = 100m,
            Status = "posted", AttachmentPath = used
        });
        await Db.SaveChangesAsync();

        var service = Service<AttachmentMaintenanceService>();
        var scan = await service.ScanAsync();
        scan.OrphanFiles.Should().Contain(orphan);
        scan.OrphanFiles.Should().NotContain(used);
        scan.MissingFiles.Should().BeEmpty();

        var quarantine = Path.Combine(_folder, "quarantine");
        var moved = await service.QuarantineOrphansAsync(quarantine);
        moved.IsSuccess.Should().BeTrue();
        moved.Value.Should().Be(1);
        File.Exists(Path.Combine(quarantine, "orphan.pdf")).Should().BeTrue();
        File.Exists(orphan).Should().BeFalse();
    }

    [Fact]
    public void Attachment_policy_blocks_executables_and_oversized_files()
    {
        var exe = Path.Combine(_folder, "setup.exe");
        File.WriteAllText(exe, "x");
        AttachmentPolicy.Validate(exe).Error.Code.Should().Be("attachment.blocked");

        var text = Path.Combine(_folder, "notes.txt");
        File.WriteAllText(text, "x");
        AttachmentPolicy.Validate(text).Error.Code.Should().Be("attachment.type");

        var pdf = Path.Combine(_folder, "ok.pdf");
        File.WriteAllText(pdf, "x");
        AttachmentPolicy.Validate(pdf).IsSuccess.Should().BeTrue();

        AttachmentPolicy.Validate(pdf, sizeBytes: 50L * 1024 * 1024).Error.Code.Should().Be("attachment.size");
    }

    // ===== بند ٦٦: الحذف النهائي =====

    [Fact]
    public async Task Hard_delete_needs_a_permission_a_reason_and_a_typed_name()
    {
        await SeedAsync();
        var customer = new Customer { Code = "C-HD", Name = "عميل" };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();

        var draft = new Invoice
        {
            InvoiceNumber = "INV-HD-1", CustomerId = customer.Id, InvoiceDate = new DateOnly(2026, 12, 3),
            Status = "draft", Subtotal = 10m, Total = 10m
        };
        Db.Invoices.Add(draft);
        await Db.SaveChangesAsync();

        var service = Service<HardDeleteService>();
        (await service.DeleteAsync("Invoice", draft.Id, "INV-HD-1", "")).Error.Code.Should().Be("harddelete.reason");
        (await service.DeleteAsync("Invoice", draft.Id, "غلط", "اتعملت بالغلط")).Error.Code.Should().Be("harddelete.confirm");
        (await service.DeleteAsync("Invoice", draft.Id, "INV-HD-1", "اتعملت بالغلط")).IsSuccess.Should().BeTrue();

        (await Db.Invoices.IgnoreQueryFilters().CountAsync(i => i.Id == draft.Id)).Should().Be(0);
    }

    [Fact]
    public async Task Hard_delete_is_refused_for_a_posted_document_or_one_with_movements()
    {
        await SeedAsync();
        var customer = new Customer { Code = "C-HD2", Name = "عميل" };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();

        var posted = new Invoice
        {
            InvoiceNumber = "INV-HD-2", CustomerId = customer.Id, InvoiceDate = new DateOnly(2026, 12, 3),
            Status = "issued", Subtotal = 10m, Total = 10m, JournalEntryId = 5
        };
        Db.Invoices.Add(posted);
        await Db.SaveChangesAsync();

        var preview = await Service<HardDeleteService>().PreviewAsync("Invoice", posted.Id);
        preview.IsSuccess.Should().BeTrue();
        preview.Value.Allowed.Should().BeFalse();
        preview.Value.Dependencies.Should().NotBeEmpty();
    }

    // ===== بند ٦٧: التصدير الكامل =====

    [Fact]
    public async Task Full_export_writes_a_zip_with_a_manifest_and_json_lines()
    {
        await SeedAsync();
        Db.Customers.Add(new Customer { Code = "C-EXP", Name = "عميل" });
        await Db.SaveChangesAsync();

        var result = await Service<DataExportService>().ExportBundleAsync(_folder);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        File.Exists(result.Value).Should().BeTrue();

        using var zip = ZipFile.OpenRead(result.Value);
        zip.Entries.Should().Contain(e => e.FullName == "manifest.json");
        zip.Entries.Should().Contain(e => e.FullName == "Customers.jsonl");
        var manifest = zip.Entries.Single(e => e.FullName == "manifest.json");
        manifest.Length.Should().BeGreaterThan(10);
    }

    // ===== بند ٦٩: سجل الأخطاء =====

    [Fact]
    public async Task Repeated_errors_are_grouped_and_the_support_bundle_is_one_file()
    {
        await SeedAsync();
        var errors = Service<ErrorLogService>();
        await errors.LogAsync("الفواتير", "Object reference not set", "stack 1");
        await errors.LogAsync("الفواتير", "Object reference not set", "stack 2");
        await errors.LogAsync("المخزون", "timeout", null);

        var groups = await errors.GroupedAsync();
        groups.Should().ContainSingle(g => g.Message == "Object reference not set" && g.Count == 2);

        var bundle = await errors.SupportBundleAsync(_folder);
        bundle.IsSuccess.Should().BeTrue();
        var text = await File.ReadAllTextAsync(bundle.Value);
        text.Should().Contain("Object reference not set");
    }

    // ===== بند ٧٠: حجم القاعدة =====

    [Fact]
    public async Task Size_report_reads_the_file_and_the_tables()
    {
        await SeedAsync();
        var report = await Service<DatabaseHealthService>().SizeAsync();

        report.FileBytes.Should().BeGreaterThan(0);
        report.Tables.Should().NotBeEmpty();
        report.LimitMegabytes.Should().Be(DatabaseHealthService.DefaultLimitMegabytes);
    }

    // ===== بند ٥٩: تخزين المبالغ على SQLite =====

    [Fact]
    public async Task Money_sums_and_ordering_stay_exact_on_sqlite()
    {
        await SeedAsync();
        var customer = new Customer { Code = "C-DEC", Name = "عميل" };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();

        foreach (var (number, total) in new[] { ("INV-D1", 0.1m), ("INV-D2", 0.2m), ("INV-D3", 9m) })
        {
            Db.Invoices.Add(new Invoice
            {
                InvoiceNumber = number, CustomerId = customer.Id, InvoiceDate = new DateOnly(2026, 12, 1),
                Status = "draft", Subtotal = total, Total = total
            });
        }
        await Db.SaveChangesAsync();

        // الجمع على السيرفر: لازم يطلع ٩.٣ بالظبط مش ٩.٣٠٠٠٠٠٠٠٠٠٠٠٠٠١
        (await Db.Invoices.SumAsync(i => i.Total)).Should().Be(9.3m);

        // الترتيب: ٩ لازم تيجي بعد ٠.٢ (الترتيب النصي كان هيحطها قبلهم)
        var ordered = await Db.Invoices.OrderBy(i => i.Total).Select(i => i.Total).ToListAsync();
        ordered.Should().ContainInOrder(0.1m, 0.2m, 9m);
    }

    // ===== بند ٦٨: فحص ملف القاعدة =====

    [Fact]
    public async Task File_integrity_check_passes_on_a_healthy_database_and_is_recorded()
    {
        await SeedAsync();
        var health = Service<DatabaseHealthService>();

        var result = await health.CheckFileAsync(full: true);
        result.Ok.Should().BeTrue(result.Message);
        (await Db.IntegrityCheckRuns.CountAsync(r => r.Scope == "database")).Should().Be(1);
    }
}
