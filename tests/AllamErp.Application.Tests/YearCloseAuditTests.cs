using System;
using System.Linq;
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
/// إقفال السنة المالية وإعادة فتحها: أخطر عمليتين في البرنامج — قيد الإقفال بيحوّل صافي الربح
/// للأرباح المحتجزة، وإعادة الفتح بترجّع سنة مقفولة للحياة. الاتنين لازم يتسجلوا، وإعادة الفتح
/// لازم تاخد نسخة احتياطية إجبارية الأول.
/// </summary>
public sealed class YearCloseAuditTests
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

    private sealed class BackupGuard : IBackupGuard
    {
        public bool Fresh { get; set; } = true;
        public bool CreateSucceeds { get; set; } = true;
        public int CreateCalls { get; private set; }

        public Task<DateTime?> LastSuccessAtAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<DateTime?>(new DateTime(2026, 12, 30, 9, 0, 0, DateTimeKind.Utc));

        public Task<bool> HasFreshBackupAsync(int withinHours, CancellationToken cancellationToken = default) =>
            Task.FromResult(Fresh);

        public Task<Result<string>> CreateAsync(string triggerType, CancellationToken cancellationToken = default)
        {
            CreateCalls++;
            return Task.FromResult(CreateSucceeds
                ? Result.Success($"backup-{triggerType}.bak")
                : Result.Failure<string>(new Error("backup.failed", "النسخة الاحتياطية فشلت")));
        }
    }

    private static async Task<(AppDbContext Db, SqliteConnection Connection)> NewDbAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options,
            new PermissionEnforcer(new Manager()));
        await db.Database.EnsureCreatedAsync();
        return (db, connection);
    }

    private static AuditWriter Writer(AppDbContext db) => new(db, new Manager(), new FixedClock());

    private static async Task<int> SeedChartAndYearAsync(AppDbContext db)
    {
        foreach (var row in new (string Key, string Code, string Name, string Type, string Side)[]
                 {
                     (AccountKeys.Cash, "1110", "خزينة", "asset", "debit"),
                     (AccountKeys.SalesRevenue, "4110", "مبيعات", "revenue", "credit"),
                     (AccountKeys.RetainedEarnings, "3110", "أرباح محتجزة", "equity", "credit")
                 })
        {
            db.Accounts.Add(new Account
            {
                Code = row.Code, Name = row.Name, AccountType = row.Type, NormalSide = row.Side, IsActive = true
            });
            db.AccountMappings.Add(new AccountMapping { MappingKey = row.Key, AccountCode = row.Code });
        }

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
        return year.Id;
    }

    private static PeriodCloseService Closing(AppDbContext db, FixedClock clock, IBackupGuard backups)
    {
        var journal = new JournalPostingService(db, new DocumentSequenceService(db), clock);
        var settings = new SettingsService(db);
        var writer = Writer(db);
        var inventory = new InventoryService(db, journal, new DocumentSequenceService(db), settings, writer,
            new Manager(), clock, new ApprovalService(db, new Manager(), writer, clock));

        return new PeriodCloseService(db, journal,
            new FixedAssetService(db, journal, writer, new Manager(), clock),
            new TaxReconciliationService(db, journal),
            new InvoiceCostingService(db, journal, settings, writer, new Manager(), clock),
            settings, writer, new Manager(), clock, inventory,
            sensitive: null, backups: backups);
    }

    /// <summary>قيد إيراد مرحّل، عشان قيد الإقفال يبقى ليه سطور تتحوّل للأرباح المحتجزة.</summary>
    private static async Task PostRevenueAsync(AppDbContext db, FixedClock clock)
    {
        var cash = await db.Accounts.Where(a => a.Code == "1110").Select(a => a.Id).SingleAsync();
        var revenue = await db.Accounts.Where(a => a.Code == "4110").Select(a => a.Id).SingleAsync();
        var posted = await new JournalPostingService(db, new DocumentSequenceService(db), clock)
            .PostAsync(new PostJournalRequest(new DateOnly(2026, 6, 15), new[]
            {
                new JournalLineRequest(cash, 1000m, 0m, null, "تحصيل مبيعات"),
                new JournalLineRequest(revenue, 0m, 1000m, null, "مبيعات")
            }, "system", "مبيعات السنة", nameof(Invoice)));
        posted.IsSuccess.Should().BeTrue(posted.IsFailure ? posted.Error.Message : string.Empty);
    }

    [Fact]
    public async Task Closing_the_fiscal_year_is_audited_and_posts_the_closing_entry()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        var clock = new FixedClock();
        var yearId = await SeedChartAndYearAsync(db);
        await PostRevenueAsync(db, clock);

        var backups = new BackupGuard { Fresh = true };
        var closed = await Closing(db, clock, backups).CloseYearAsync(yearId, new DateOnly(2026, 12, 31));
        closed.IsSuccess.Should().BeTrue(closed.IsFailure ? closed.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking()
            .FirstAsync(a => a.Action == "year.close" && a.EntityName == nameof(FiscalYear));
        row.EntityId.Should().Be(yearId.ToString());
        row.UserId.Should().Be(3, "إقفال السنة لازم يتسجل باسم اللي عمله");

        (await db.FiscalYears.AsNoTracking().SingleAsync(y => y.Id == yearId)).Status
            .Should().Be(FiscalStatus.Closed);
        (await db.JournalEntries.CountAsync(e => e.JournalType == "closing")).Should().Be(1,
            "قيد إقفال واحد بيحوّل صافي الربح للأرباح المحتجزة");
    }

    [Fact]
    public async Task Closing_the_fiscal_year_without_a_fresh_backup_is_refused()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        var clock = new FixedClock();
        var yearId = await SeedChartAndYearAsync(db);
        await PostRevenueAsync(db, clock);

        var backups = new BackupGuard { Fresh = false };
        var closed = await Closing(db, clock, backups).CloseYearAsync(yearId, new DateOnly(2026, 12, 31));

        closed.IsFailure.Should().BeTrue();
        closed.Error.Code.Should().Be("year.noBackup");
        (await db.AuditLogs.CountAsync(a => a.Action == "year.close")).Should().Be(0);
        (await db.FiscalYears.AsNoTracking().SingleAsync(y => y.Id == yearId)).Status
            .Should().Be(FiscalStatus.Open);
    }

    [Fact]
    public async Task Reopening_a_closed_year_is_audited_with_the_backup_and_the_reason()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        var clock = new FixedClock();
        var yearId = await SeedChartAndYearAsync(db);
        await PostRevenueAsync(db, clock);

        var backups = new BackupGuard { Fresh = true };
        var service = Closing(db, clock, backups);
        (await service.CloseYearAsync(yearId, new DateOnly(2026, 12, 31))).IsSuccess.Should().BeTrue();

        var reopened = await service.ReopenYearAsync(yearId, "قيد إيراد ناقص اتسجل بعد الإقفال");
        reopened.IsSuccess.Should().BeTrue(reopened.IsFailure ? reopened.Error.Message : string.Empty);

        backups.CreateCalls.Should().Be(1, "إعادة فتح سنة مقفولة بتحتاج نسخة احتياطية إجبارية");

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "year.reopen");
        row.EntityName.Should().Be(nameof(FiscalYear));
        row.EntityId.Should().Be(yearId.ToString());
        row.UserId.Should().Be(3, "إعادة فتح السنة لازم تتسجل باسم اللي عملها");
        row.Reason.Should().Be("قيد إيراد ناقص اتسجل بعد الإقفال");
        row.OldValueJson.Should().Contain("status=closed");
        row.NewValueJson.Should().Contain("status=open");
        row.NewValueJson.Should().Contain("backup=backup-pre-year-reopen.bak");
    }
}
