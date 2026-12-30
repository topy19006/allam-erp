using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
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
/// جدول النسخ المجدول: يومي/أسبوعي، محاولة واحدة في اليوم، والفشل المتتالي
/// (تنبيه بعد ٣ فشل مرة واحدة، والنجاح بيصفّر العدّاد).
/// </summary>
[Collection("backup-serial")]
public sealed class ScheduledBackupPolicyTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"allam-policy-{Guid.NewGuid():N}");
    private readonly string _database;
    private readonly string _backupFolder;
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;
    private readonly MutableClock _clock = new(new DateTime(2026, 3, 1, 6, 0, 0, DateTimeKind.Utc));

    public ScheduledBackupPolicyTests()
    {
        Directory.CreateDirectory(_root);
        _database = Path.Combine(_root, "allam.db");
        _backupFolder = Path.Combine(_root, "backups");
        Directory.CreateDirectory(_backupFolder);

        BackupCrypto.ExtraSecret = "Policy-2026-Strong";
        BackupCrypto.Passphrase = BackupKeyStore.LoadOrCreate(BackupKeyStore.PathFor(_database));

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_database};Password=Policy-2026-Strong");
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

    /// <summary>الأسبوعي بيشتغل في اليوم المختار بس: باقي الأيام مفيش نسخة ولا محاولة، واليوم المختار نسخة واحدة.</summary>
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

        _clock.UtcNow = NextWeekday(start, other);
        var skipped = await Service<ScheduledBackupService>().RunDueAsync();
        skipped.IsSuccess.Should().BeTrue();
        skipped.Value.Should().BeNull("اليوم ده مش يوم النسخة");
        Directory.GetFiles(_backupFolder).Should().BeEmpty("مفيش نسخة في يوم مش مختار");
        (await settings.BackupLastAttemptAsync()).Should().BeNull("يوم مش مختار ميتحسبش محاولة");

        _clock.UtcNow = NextWeekday(_clock.UtcNow, chosen);
        var ran = await Service<ScheduledBackupService>().RunDueAsync();
        ran.IsSuccess.Should().BeTrue(ran.IsFailure ? ran.Error.Message : string.Empty);
        ran.Value.Should().NotBeNull("اليوم المختار يوم النسخة");

        (await Service<ScheduledBackupService>().RunDueAsync()).Value
            .Should().BeNull("نسخة واحدة في اليوم حتى لو المؤقت نادى تاني");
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
            (await Service<ScheduledBackupService>().RunDueAsync()).IsFailure
                .Should().BeTrue("النسخة لازم تفشل والمجلد مش موجود");
            (await settings.BackupConsecutiveFailuresAsync()).Should().Be(day + 1);
        }

        var activeUsers = await Db.Users.CountAsync(u => u.IsActive);
        activeUsers.Should().BeGreaterThan(0);
        var alerts = await Db.UserNotifications.AsNoTracking()
            .Where(n => n.Title.StartsWith(alertTitle)).CountAsync();
        alerts.Should().Be(activeUsers, "بعد ٣ فشل متتالي تنبيه واحد لكل مستخدم نشط");

        (await Db.BackupLogs.AsNoTracking().Where(b => b.TriggerType == "scheduled-failed").CountAsync())
            .Should().Be(3, "كل فشل بيتسجل في سجل النسخ");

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
