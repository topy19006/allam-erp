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
/// حراسات الإعدادات والموارد البشرية: مجلد نسخ غير موجود، حضور بتاريخ مستقبلي،
/// استعادة نسخة بكلمة سر قاعدة مختلفة، وكلمة سر قاعدة فيها «;».
/// </summary>
[Collection(BackupCryptoStaticsCollection.Name)]
public sealed class SettingsAndHrGuardsTests : IDisposable
{
    private const string AdminPassword = "Manager#2026x";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"allam-guards-{Guid.NewGuid():N}");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;
    private readonly AppDbContext _db;

    public SettingsAndHrGuardsTests()
    {
        Directory.CreateDirectory(_folder);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={Path.Combine(_folder, "erp.db")}");
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();
        _db = _scope.ServiceProvider.GetRequiredService<AppDbContext>();
        _db.Database.EnsureCreated();
        _scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync().GetAwaiter().GetResult();
        _scope.ServiceProvider.GetRequiredService<FirstRunSetupService>()
            .CompleteAsync("admin", AdminPassword, AdminPassword).GetAwaiter().GetResult();
        var login = _scope.ServiceProvider.GetRequiredService<AuthService>()
            .LoginAsync("admin", AdminPassword).GetAwaiter().GetResult();
        login.IsSuccess.Should().BeTrue(login.IsFailure ? login.Error.Message : string.Empty);
        _scope.ServiceProvider.GetRequiredService<ICurrentUser>().SignIn(login.Value);
    }

    public void Dispose()
    {
        BackupCrypto.ExtraSecret = null;
        _scope.Dispose();
        _provider.Dispose();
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

    [Fact]
    public async Task Backup_schedule_refuses_a_folder_that_does_not_exist()
    {
        var settings = _scope.ServiceProvider.GetRequiredService<AdminSettingsService>();

        var missing = await settings.SaveBackupScheduleAsync(new BackupScheduleSettings(true, "03:00",
            Path.Combine(_folder, "no-such-folder"), 14));
        missing.IsFailure.Should().BeTrue("النسخة المجدولة هتفشل كل يوم لو المجلد مش موجود");
        missing.Error.Message.Should().Contain("مش موجود");

        var empty = await settings.SaveBackupScheduleAsync(new BackupScheduleSettings(true, "03:00", "", 14));
        empty.IsFailure.Should().BeTrue("مفيش مجلد خالص");
        empty.Error.Message.Should().Contain("اختار مجلد");

        var ok = await settings.SaveBackupScheduleAsync(new BackupScheduleSettings(true, "03:00", _folder, 14));
        ok.IsSuccess.Should().BeTrue(ok.IsFailure ? ok.Error.Message : string.Empty);
    }

    [Fact]
    public async Task Attendance_on_a_future_date_is_refused()
    {
        var employee = new Employee
        {
            Code = "E-FUTURE", FullName = "موظف مستقبل", Department = "خياطة", PayType = "monthly",
            BaseSalaryOrRate = 1000m, HireDate = new DateOnly(2025, 1, 1), Status = "active",
            BadgeCode = "B-FUTURE", CreatedAt = DateTime.UtcNow
        };
        _db.Employees.Add(employee);
        await _db.SaveChangesAsync();

        var attendance = _scope.ServiceProvider.GetRequiredService<AttendanceService>();
        var clock = _scope.ServiceProvider.GetRequiredService<IClock>();
        var tomorrow = clock.Today.AddDays(1);

        var status = await attendance.SetStatusAsync(employee.Id, tomorrow, "present", null);
        status.IsFailure.Should().BeTrue("تسجيل حضور بتاريخ مستقبلي بيلخبط خصم الغياب");
        status.Error.Message.Should().Contain("مستقبلي");

        var clocked = await attendance.ClockAsync("B-FUTURE", null, tomorrow, new TimeOnly(8, 0));
        clocked.IsFailure.Should().BeTrue();
        clocked.Error.Message.Should().Contain("مستقبلي");

        var today = await attendance.SetStatusAsync(employee.Id, clock.Today, "present", null);
        today.IsSuccess.Should().BeTrue(today.IsFailure ? today.Error.Message : string.Empty);
    }

    [Fact]
    public async Task Restoring_a_backup_taken_with_another_backup_passphrase_explains_why_and_accepts_it()
    {
        var backups = _scope.ServiceProvider.GetRequiredService<BackupService>();
        _db.Customers.Add(new Customer { Code = "KEY-1", Name = "عميل" });
        await _db.SaveChangesAsync();

        // النسخة بتتاخد بكلمة سر النسخ بتاعة الجهاز.
        BackupCrypto.Passphrase = "FirstPass@2026";
        var backup = await backups.BackupAsync(_folder, "manual");
        backup.IsSuccess.Should().BeTrue(backup.IsFailure ? backup.Error.Message : string.Empty);

        // وبعدين كلمة سر النسخ بتتغير (أو النسخة بتتفتح على جهاز تاني).
        BackupCrypto.Passphrase = "SecondPass@2026";
        try
        {
            (await _scope.ServiceProvider.GetRequiredService<SensitiveActionService>()
                    .ConfirmAsync(AdminPassword, SensitiveActionService.BackupRestore))
                .IsSuccess.Should().BeTrue();

            var refused = await _scope.ServiceProvider.GetRequiredService<RestoreService>()
                .RestoreAsync(backup.Value, _folder);

            refused.IsFailure.Should().BeTrue();
            refused.Error.Message.Should().Contain("كلمة سر نسخ",
                "المستخدم لازم يفهم إن السبب كلمة سر النسخة مش إن النسخة تالفة");

            (await _scope.ServiceProvider.GetRequiredService<SensitiveActionService>()
                    .ConfirmAsync(AdminPassword, SensitiveActionService.BackupRestore))
                .IsSuccess.Should().BeTrue();

            // ولما يكتب كلمة سر النسخة اللي اتاخدت بيها، الاستعادة بتنجح على أي جهاز.
            var restored = await _scope.ServiceProvider.GetRequiredService<RestoreService>()
                .RestoreAsync(backup.Value, _folder, "FirstPass@2026");
            restored.IsSuccess.Should().BeTrue(restored.IsFailure ? restored.Error.Message : string.Empty);
        }
        finally
        {
            BackupCrypto.Passphrase = null;
        }
    }

    [Fact]
    public void Database_password_with_a_semicolon_is_refused_with_the_reason()
    {
        var path = Path.Combine(_folder, "semi.db");
        DatabaseEncryption.EnsureSqlCipher();
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE T (Id INTEGER PRIMARY KEY);";
            command.ExecuteNonQuery();
        }

        DatabaseEncryption.ConvertToEncrypted(path, "Good@2026Pass").IsSuccess.Should().BeTrue();

        var changed = DatabaseEncryption.ChangePassphrase(path, "Good@2026Pass", "Bad;Pass@2026");
        changed.IsFailure.Should().BeTrue();
        changed.Error.Message.Should().MatchRegex("[;؛]");
        DatabaseEncryption.VerifyPassphrase(path, "Good@2026Pass").IsSuccess
            .Should().BeTrue("القاعدة لازم تفضل زي ما هي بعد الرفض");
    }
}
