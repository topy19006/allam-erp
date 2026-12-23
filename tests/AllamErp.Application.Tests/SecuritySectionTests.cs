using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Backup;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// اختبارات القسم ١ (الأمان والصلاحيات): فحص الصلاحية عند الحفظ، منع تعديل القيد المرحّل،
/// قواعد كلمة المرور، حد المحاولات، تأكيد العمليات الحساسة، تشفير النسخ، قفل النسخة الواحدة،
/// نطاق المخازن، وسياسة الاحتفاظ بالسجل.
/// </summary>
public class SecuritySectionTests
{
    private sealed class FakeUser : ICurrentUser
    {
        private readonly Dictionary<string, ModulePermission> _permissions;

        public FakeUser(int? userId, params (string Module, ModulePermission Permission)[] permissions)
        {
            UserId = userId;
            _permissions = permissions.ToDictionary(p => p.Module, p => p.Permission);
        }

        public int? UserId { get; }
        public string? UserName => UserId is null ? null : "tester";
        public string? FullName => "مستخدم اختبار";
        public string? RoleName => "اختبار";
        public bool CanViewCost => false;
        public void SignIn(SessionUser user) { }
        public void SignOut() { }

        public bool HasPermission(string moduleKey, PermissionAction action)
        {
            if (!_permissions.TryGetValue(moduleKey, out var permission)) return false;
            return action switch
            {
                PermissionAction.View => permission.CanView,
                PermissionAction.Create => permission.CanCreate,
                PermissionAction.Edit => permission.CanEdit,
                PermissionAction.Delete => permission.CanDelete,
                PermissionAction.Export => permission.CanExport,
                _ => false
            };
        }
    }

    private static AppDbContext Context(string name, ICurrentUser? user = null)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(name).Options;
        return user is null ? new AppDbContext(options) : new AppDbContext(options, new PermissionEnforcer(user));
    }

    [Fact]
    public async Task Saving_a_party_without_permission_is_blocked()
    {
        await using var db = Context(nameof(Saving_a_party_without_permission_is_blocked),
            new FakeUser(7, (Modules.Sales, new ModulePermission(true, true, true, false))));

        db.Customers.Add(new Customer { Code = "C1", Name = "عميل" });

        var act = async () => await db.SaveChangesAsync();
        await act.Should().ThrowAsync<PermissionDeniedException>()
            .Where(ex => ex.ModuleKey == Modules.Parties && ex.Action == PermissionAction.Create);
    }

    [Fact]
    public async Task Saving_a_party_with_permission_passes()
    {
        await using var db = Context(nameof(Saving_a_party_with_permission_passes),
            new FakeUser(7, (Modules.Parties, new ModulePermission(true, true, true, true))));

        db.Customers.Add(new Customer { Code = "C1", Name = "عميل" });
        await db.SaveChangesAsync();

        (await db.Customers.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task A_user_can_edit_his_own_password_without_settings_permission()
    {
        const string name = nameof(A_user_can_edit_his_own_password_without_settings_permission);
        int userId;
        await using (var seed = Context(name))
        {
            var role = new Role { Name = "Sales", NameAr = "مبيعات" };
            seed.Roles.Add(role);
            await seed.SaveChangesAsync();
            var user = new User { UserName = "clerk", FullName = "كاشير", RoleId = role.Id, PasswordHash = "old" };
            seed.Users.Add(user);
            await seed.SaveChangesAsync();
            userId = user.Id;
        }

        await using var db = Context(name, new FakeUser(userId, (Modules.Sales, new ModulePermission(true, true, true, true))));
        var mine = await db.Users.SingleAsync();
        mine.PasswordHash = "new";
        await db.SaveChangesAsync();

        (await db.Users.SingleAsync()).PasswordHash.Should().Be("new");
    }

    [Fact]
    public async Task Posted_journal_entry_cannot_be_edited_or_deleted()
    {
        await using var db = Context(nameof(Posted_journal_entry_cannot_be_edited_or_deleted));

        var entry = new JournalEntry { EntryNumber = "JE-1", JournalType = "manual", EntryDate = new DateOnly(2026, 1, 1), IsPosted = true };
        db.JournalEntries.Add(entry);
        await db.SaveChangesAsync();

        entry.Description = "تعديل";
        var edit = async () => await db.SaveChangesAsync();
        await edit.Should().ThrowAsync<InvalidOperationException>();

        db.ChangeTracker.Clear();
        var stored = await db.JournalEntries.SingleAsync();
        db.JournalEntries.Remove(stored);
        var remove = async () => await db.SaveChangesAsync();
        await remove.Should().ThrowAsync<InvalidOperationException>();
    }

    [Theory]
    [InlineData("abcdefg1", false)]   // حروف وأرقام بس = نوعين
    [InlineData("Abcdefg1", true)]
    [InlineData("Strong@2027", true)]
    [InlineData("password123", false)] // شائعة
    [InlineData("Aaa11111", false)]    // تكرار
    [InlineData("Abcdefg1!", true)]
    public void Password_rules_apply_complexity_blocklist_and_repeats(string password, bool expected)
    {
        var policy = new PasswordPolicy(8, false, 0, 3, 15);
        PasswordRules.Validate(password, policy).IsSuccess.Should().Be(expected);
    }

    [Fact]
    public void Password_cannot_contain_the_user_name()
    {
        var policy = new PasswordPolicy(8, false, 0, 3, 15);
        PasswordRules.Validate("Admin@1234x", policy, "admin").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Progressive_delay_grows_and_is_capped()
    {
        LoginThrottle.DelayFor(0).Should().Be(TimeSpan.Zero);
        LoginThrottle.DelayFor(1).Should().Be(TimeSpan.FromSeconds(2));
        LoginThrottle.DelayFor(2).Should().Be(TimeSpan.FromSeconds(4));
        LoginThrottle.DelayFor(9).Should().Be(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task Confirmation_ticket_is_single_use_and_bound_to_the_action()
    {
        var store = new ConfirmationTicketStore();
        var now = new DateTime(2026, 12, 23, 8, 0, 0, DateTimeKind.Utc);
        var token = store.Issue(SensitiveActionService.PeriodClose, 3, now);

        store.IsValid(token, now).Should().BeTrue();
        store.Consume(SensitiveActionService.BackupRestore, 3, now).Should().BeFalse();
        store.Consume(SensitiveActionService.PeriodClose, 3, now).Should().BeTrue();
        store.Consume(SensitiveActionService.PeriodClose, 3, now).Should().BeFalse("التذكرة بتتستهلك مرة واحدة");
        store.IsValid(token, now.AddMinutes(5)).Should().BeFalse();
    }

    [Fact]
    public async Task Sensitive_action_needs_the_right_password()
    {
        await using var db = Context(nameof(Sensitive_action_needs_the_right_password));
        var hasher = new Pbkdf2PasswordHasher();
        var role = new Role { Name = "Admin", NameAr = "مدير" };
        db.Roles.Add(role);
        await db.SaveChangesAsync();
        var user = new User { UserName = "admin", FullName = "مدير", RoleId = role.Id, PasswordHash = hasher.Hash("Admin@1234") };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        var currentUser = new FakeUser(user.Id, (Modules.Accounting, new ModulePermission(true, true, true, true)));
        var service = new SensitiveActionService(db, hasher, currentUser, new SystemClock(),
            new ConfirmationTicketStore(), new AuditWriter(db, currentUser, new SystemClock()));

        (await service.ConfirmAsync("wrong", SensitiveActionService.PeriodClose)).IsFailure.Should().BeTrue();
        service.Require(SensitiveActionService.PeriodClose).IsFailure.Should().BeTrue();

        var ok = await service.ConfirmAsync("Admin@1234", SensitiveActionService.PeriodClose);
        ok.IsSuccess.Should().BeTrue();
        service.Require(SensitiveActionService.PeriodClose).IsSuccess.Should().BeTrue();
        service.Require(SensitiveActionService.PeriodClose).IsFailure.Should().BeTrue("التأكيد بيتستهلك مرة واحدة");
    }

    [Fact]
    public async Task Backup_encryption_round_trips_and_rejects_another_key()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"allam-backup-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        var source = Path.Combine(folder, "allam.db");
        var payload = System.Text.Encoding.UTF8.GetBytes("بيانات الرواتب والأرصدة");
        await File.WriteAllBytesAsync(source, payload);

        try
        {
            var encrypted = await BackupCrypto.EncryptFileAsync(source, "machine-key");
            File.Exists(source).Should().BeFalse("الأصل بيتمسح بعد التشفير");
            BackupCrypto.IsEncryptedFile(encrypted).Should().BeTrue();

            var decrypted = await BackupCrypto.ReadDecryptedAsync(encrypted, "machine-key");
            decrypted.Should().Equal(payload);

            var wrongKey = async () => await BackupCrypto.ReadDecryptedAsync(encrypted, "other-machine");
            await wrongKey.Should().ThrowAsync<System.Security.Cryptography.CryptographicException>();
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_second_instance_on_the_same_database_is_refused()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"allam-lock-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        var database = Path.Combine(folder, "allam.db");

        try
        {
            var acquired = SingleInstanceLock.Acquire(database);
            acquired.IsSuccess.Should().BeTrue();
            using var first = acquired.Value;

            var second = SingleInstanceLock.Acquire(database);
            second.IsFailure.Should().BeTrue();
            second.Error.Code.Should().Be("instance.running");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task Warehouse_scope_blocks_work_outside_the_allowed_warehouses()
    {
        await using var db = Context(nameof(Warehouse_scope_blocks_work_outside_the_allowed_warehouses));
        db.Warehouses.AddRange(new Warehouse { Code = "W1", NameAr = "مخزن رئيسي" },
            new Warehouse { Code = "W2", NameAr = "مخزن الورشة" });
        await db.SaveChangesAsync();

        var currentUser = new FakeUser(9, (Modules.Stock, new ModulePermission(true, true, true, true)));
        var settings = new SettingsService(db);
        var scope = new WarehouseScopeService(db, settings, currentUser);

        (await scope.AllowedAsync()).Should().BeNull("مفيش تحديد = كل المخازن");
        await scope.SaveAsync(9, new[] { 1 });

        (await scope.CanAccessAsync(1)).Should().BeTrue();
        (await scope.CanAccessAsync(2)).Should().BeFalse();
        var denied = await scope.EnsureAccessAsync(2);
        denied.IsFailure.Should().BeTrue();
        denied.Error.Code.Should().Be("scope.warehouse");
    }

    [Fact]
    public async Task Audit_retention_exports_before_it_trims()
    {
        const string name = nameof(Audit_retention_exports_before_it_trims);
        await using (var seed = Context(name))
        {
            seed.AuditLogs.AddRange(
                new AuditLog { Action = "old.one", EntityName = "X", At = DateTime.UtcNow.AddMonths(-30) },
                new AuditLog { Action = "old.two", EntityName = "X", At = DateTime.UtcNow.AddMonths(-25) },
                new AuditLog { Action = "new.one", EntityName = "X", At = DateTime.UtcNow.AddDays(-2) });
            await seed.SaveChangesAsync();
        }

        await using var db = Context(name);
        var clock = new SystemClock();
        var settings = new SettingsService(db);
        var folder = Path.Combine(Path.GetTempPath(), $"allam-audit-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        await settings.SetAsync(AuditRetentionService.FolderKey, folder);
        await settings.SetAsync(AuditRetentionService.MonthsKey, "24");

        var user = new FakeUser(1, (Modules.Settings, new ModulePermission(true, true, true, true)));

        await using var writerDb = Context(nameof(Audit_retention_exports_before_it_trims));
        var retention = new AuditRetentionService(db, settings, clock, new AuditWriter(writerDb, user, clock));

        var preview = await retention.PreviewAsync();
        preview.RowsToArchive.Should().Be(2);

        var trimmed = await retention.ArchiveAndTrimAsync();
        trimmed.IsSuccess.Should().BeTrue(trimmed.IsFailure ? trimmed.Error.Message : string.Empty);
        File.Exists(trimmed.Value).Should().BeTrue("السجل القديم بيتصدّر قبل الحذف");
        (await db.AuditLogs.CountAsync()).Should().Be(2, "اتمسح القديم واتسجل التقليم");

        Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public async Task First_run_forces_a_new_admin_password_and_clears_the_flag()
    {
        await using var db = Context(nameof(First_run_forces_a_new_admin_password_and_clears_the_flag));
        var hasher = new Pbkdf2PasswordHasher();
        var clock = new SystemClock();
        var role = new Role { Name = "Admin", NameAr = "مدير", CanViewCost = true };
        db.Roles.Add(role);
        await db.SaveChangesAsync();
        db.Users.Add(new User
        {
            UserName = "admin", FullName = "مدير", RoleId = role.Id, PasswordHash = hasher.Hash(Guid.NewGuid().ToString()),
            MustChangePassword = true
        });
        db.AppSettings.Add(new AppSetting { Key = FirstRunSetupService.PendingKey, Value = "true" });
        await db.SaveChangesAsync();

        var settings = new SettingsService(db);
        var user = new FakeUser(1, (Modules.Settings, new ModulePermission(true, true, true, true)));
        var service = new FirstRunSetupService(db, hasher, settings, clock, new AuditWriter(db, user, clock));

        (await service.IsPendingAsync()).Should().BeTrue();
        (await service.CompleteAsync("admin", "weak", "weak")).IsFailure.Should().BeTrue();
        (await service.CompleteAsync("admin", "Strong@2027", "Strong@2027")).IsSuccess.Should().BeTrue();
        (await service.IsPendingAsync()).Should().BeFalse();
        (await db.Users.SingleAsync()).MustChangePassword.Should().BeFalse();
    }
}
