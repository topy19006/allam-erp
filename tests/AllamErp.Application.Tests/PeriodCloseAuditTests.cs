using System;
using System.Threading;
using System.Threading.Tasks;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// إقفال الفترة وإعادة فتحها: القفل بيمنع الترحيل، وإعادة الفتح أخطر عملية في المحاسبة
/// (بترجّع سنة مقفولة للحياة) فلازم تتسجل بالسبب والحالة القديمة والجديدة.
/// </summary>
public sealed class PeriodCloseAuditTests
{
    private sealed class FixedClock : IClock
    {
        public DateTime UtcNow { get; set; } = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
        public DateOnly Today => DateOnly.FromDateTime(UtcNow);
    }

    private sealed class Manager : ICurrentUser
    {
        public int? UserId => 3;
        public string? UserName => "manager";
        public string? FullName => "مدير";
        public string? RoleName => "مدير النظام";
        public bool CanViewCost => true;
        public void SignIn(SessionUser user) { }
        public void SignOut() { }
        public bool HasPermission(string moduleKey, PermissionAction action) => true;
    }

    /// <summary>حارس النسخة الاحتياطية: الاختبار بيحدد إذا كانت فيه نسخة حديثة ولا لأ.</summary>
    private sealed class BackupGuard : IBackupGuard
    {
        public bool Fresh { get; set; }
        public DateTime? Last { get; set; }

        public Task<DateTime?> LastSuccessAtAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Last);

        public Task<bool> HasFreshBackupAsync(int withinHours, CancellationToken cancellationToken = default) =>
            Task.FromResult(Fresh);

        public Task<Result<string>> CreateAsync(string triggerType, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result.Success($"backup-{triggerType}"));
    }

    private static async Task<(AppDbContext Db, SqliteConnection Connection, int PeriodId)> NewDbAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options,
            new PermissionEnforcer(new Manager()));
        await db.Database.EnsureCreatedAsync();

        var year = new FiscalYear
        {
            YearCode = 2026, StartDate = new DateOnly(2026, 1, 1), EndDate = new DateOnly(2026, 12, 31),
            Status = FiscalStatus.Open
        };
        for (var month = 1; month <= 12; month++)
        {
            var start = new DateOnly(2026, month, 1);
            year.Periods.Add(new FiscalPeriod
            {
                PeriodNo = month,
                NameAr = start.ToString("MMMM", System.Globalization.CultureInfo.InvariantCulture),
                StartDate = start,
                EndDate = start.AddMonths(1).AddDays(-1),
                Status = FiscalStatus.Open
            });
        }
        db.FiscalYears.Add(year);
        await db.SaveChangesAsync();

        var periodId = await db.FiscalPeriods.Where(p => p.PeriodNo == 12).Select(p => p.Id).SingleAsync();
        return (db, connection, periodId);
    }

    private static AuditWriter Writer(AppDbContext db) => new(db, new Manager(), new FixedClock());

    private static AccountingService Accounting(AppDbContext db, IBackupGuard backups)
    {
        var clock = new FixedClock();
        return new AccountingService(db, new JournalPostingService(db, new DocumentSequenceService(db), clock),
            Writer(db), new Manager(), clock, sensitive: null, backups: backups);
    }

    [Fact]
    public async Task Closing_a_period_without_a_fresh_backup_is_refused()
    {
        var (db, connection, periodId) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var backups = new BackupGuard { Fresh = false, Last = null };
        var result = await Accounting(db, backups).ClosePeriodAsync(periodId);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("period.noBackup");
        (await db.AuditLogs.CountAsync(a => a.Action == "period.close")).Should().Be(0,
            "الإقفال اللي اترفض مايسيبش أثر كأنه حصل");
        (await db.FiscalPeriods.AsNoTracking().SingleAsync(p => p.Id == periodId)).Status
            .Should().Be(FiscalStatus.Open);
    }

    [Fact]
    public async Task Closing_a_period_is_audited()
    {
        var (db, connection, periodId) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var backups = new BackupGuard { Fresh = true, Last = new DateTime(2026, 12, 30, 8, 0, 0, DateTimeKind.Utc) };
        var result = await Accounting(db, backups).ClosePeriodAsync(periodId);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "period.close");
        row.EntityName.Should().Be(nameof(FiscalPeriod));
        row.EntityId.Should().Be(periodId.ToString());
        row.UserId.Should().Be(3, "إقفال الفترة لازم يتسجل باسم اللي قفلها");
        (await db.FiscalPeriods.AsNoTracking().SingleAsync(p => p.Id == periodId)).Status
            .Should().Be(FiscalStatus.Closed);
    }

    [Fact]
    public async Task Reopening_a_period_is_audited_with_old_and_new_status_and_reason()
    {
        var (db, connection, periodId) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var backups = new BackupGuard { Fresh = true, Last = new DateTime(2026, 12, 30, 8, 0, 0, DateTimeKind.Utc) };
        var service = Accounting(db, backups);
        (await service.ClosePeriodAsync(periodId)).IsSuccess.Should().BeTrue();

        var reopened = await service.ReopenPeriodAsync(periodId, "قيد ناقص على العميل");
        reopened.IsSuccess.Should().BeTrue(reopened.IsFailure ? reopened.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "period.reopen");
        row.EntityName.Should().Be(nameof(FiscalPeriod));
        row.EntityId.Should().Be(periodId.ToString());
        row.UserId.Should().Be(3, "إعادة فتح الفترة لازم تتسجل باسم اللي فتحها");
        row.OldValueJson.Should().Be(FiscalStatus.Closed);
        row.NewValueJson.Should().Be(FiscalStatus.Open);
        row.Reason.Should().Be("قيد ناقص على العميل");
    }

    [Fact]
    public async Task Reopening_a_period_without_a_reason_is_refused()
    {
        var (db, connection, periodId) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var backups = new BackupGuard { Fresh = true };
        var service = Accounting(db, backups);
        (await service.ClosePeriodAsync(periodId)).IsSuccess.Should().BeTrue();

        var reopened = await service.ReopenPeriodAsync(periodId, "   ");
        reopened.IsFailure.Should().BeTrue();
        reopened.Error.Code.Should().Be("period.reason");
        (await db.AuditLogs.CountAsync(a => a.Action == "period.reopen")).Should().Be(0);
    }
}
