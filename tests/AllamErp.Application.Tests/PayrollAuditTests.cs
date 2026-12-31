using System;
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
/// اعتماد مسير الرواتب: أهم عملية فلوس في البرنامج — بيخصم سلف، بيرحّل قيد، وبيقفل الشهر.
/// لازم يتسجل باسم اللي اعتمده، والقيد لازم يترحّل فعلاً.
/// </summary>
public sealed class PayrollAuditTests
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

    private static async Task SeedChartAndYearAsync(AppDbContext db)
    {
        var chart = new (string Key, string Code, string Name, string Type, string Side)[]
        {
            (AccountKeys.Cash, "1110", "خزينة", "asset", "debit"),
            (AccountKeys.LoansReceivable, "1230", "سلف عاملين", "asset", "debit"),
            (AccountKeys.SalariesPayable, "2150", "رواتب مستحقة", "liability", "credit"),
            (AccountKeys.IncomeTaxPayable, "2160", "ضريبة كسب العمل", "liability", "credit"),
            (AccountKeys.SocialInsurancePayable, "2170", "تأمينات مستحقة", "liability", "credit"),
            (AccountKeys.EndOfServiceProvision, "2190", "مخصص نهاية الخدمة", "liability", "credit"),
            (AccountKeys.SalariesExpense, "6110", "أجور", "expense", "debit"),
            (AccountKeys.SocialInsuranceExpense, "6120", "تأمينات — حصة الشركة", "expense", "debit"),
            (AccountKeys.EndOfServiceExpense, "6130", "مصروف نهاية الخدمة", "expense", "debit")
        };

        foreach (var row in chart)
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
    }

    private static PayrollService Payroll(AppDbContext db, FixedClock clock) =>
        new(db, new JournalPostingService(db, new DocumentSequenceService(db), clock), Writer(db),
            new Manager(), clock, new SettingsService(db));

    [Fact]
    public async Task Approving_the_payroll_run_is_audited_and_posts_the_entry()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        var clock = new FixedClock();
        await SeedChartAndYearAsync(db);

        db.Employees.Add(new Employee
        {
            Code = "E-1", FullName = "موظف اختبار", Department = "تشطيب", PayType = "monthly",
            BaseSalaryOrRate = 5000m, HireDate = new DateOnly(2025, 1, 1), Status = "active"
        });
        await db.SaveChangesAsync();

        var payroll = Payroll(db, clock);
        // أيام من غير سجل حضور: بنختار «إجازة» صراحةً في الاحتساب والاعتماد عشان الأرقام تفضل هي هي.
        var draft = await payroll.DraftAsync("2026-06", null, PayrollService.NoRecordLeave);
        draft.IsSuccess.Should().BeTrue(draft.IsFailure ? draft.Error.Message : string.Empty);

        var approved = await payroll.ApproveAsync(draft.Value.Run.Id, PayrollService.NoRecordLeave);
        approved.IsSuccess.Should().BeTrue(approved.IsFailure ? approved.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "payroll.approve");
        row.EntityName.Should().Be(nameof(PayrollRun));
        row.EntityId.Should().Be(draft.Value.Run.Id.ToString());
        row.UserId.Should().Be(3, "اعتماد مسير الرواتب لازم يتسجل باسم اللي اعتمده");
        row.NewValueJson.Should().Contain("month=2026-06");
        row.NewValueJson.Should().Contain("net=");

        var run = await db.PayrollRuns.AsNoTracking().SingleAsync(r => r.Id == draft.Value.Run.Id);
        run.Status.Should().Be("locked");
        run.JournalEntryId.Should().NotBeNull("اعتماد المسير بيرحّل قيد الرواتب");
    }
}
