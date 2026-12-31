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
/// المصروفات: تسجيل المصروف وسداده عمليتين فلوس — كل واحدة لازم تسيب صف في سجل التدقيق
/// باسم اللي عملها، والمصروف بيتحفظ بقيد محاسبي.
/// </summary>
public sealed class ExpenseAuditTests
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
            (AccountKeys.InputVat, "1410", "ضريبة مدخلات", "asset", "debit"),
            (AccountKeys.AccountsPayable, "2110", "موردون", "liability", "credit"),
            (AccountKeys.OperatingExpenses, "6210", "مصروفات تشغيل", "expense", "debit")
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

    private static ExpenseService Expenses(AppDbContext db, FixedClock clock) =>
        new(db, new JournalPostingService(db, new DocumentSequenceService(db), clock), new SettingsService(db),
            new ApprovalService(db, new Manager(), Writer(db), clock), new DocumentSequenceService(db),
            Writer(db), new Manager(), clock);

    private static ExpenseRequest Request(int? cashBoxId = null) =>
        new("إيجار المخزن", "إيجار", 2500m, "none", null, cashBoxId, new DateOnly(2026, 12, 20), null, "إيجار ديسمبر");

    [Fact]
    public async Task Recording_an_expense_is_audited()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        var clock = new FixedClock();
        await SeedChartAndYearAsync(db);

        var result = await Expenses(db, clock).CreateAsync(Request());
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "expense.create");
        row.EntityName.Should().Be(nameof(Expense));
        row.EntityId.Should().Be(result.Value.Id.ToString());
        row.UserId.Should().Be(3, "تسجيل مصروف لازم يتسجل باسم اللي عمله");
    }

    [Fact]
    public async Task Paying_an_expense_is_audited()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        var clock = new FixedClock();
        await SeedChartAndYearAsync(db);

        var cashBox = new CashBox { Code = "CSH-21", Name = "خزينة المصروفات", AccountCode = "1110", BoxType = "cash" };
        db.CashBoxes.Add(cashBox);
        await db.SaveChangesAsync();

        var service = Expenses(db, clock);
        var created = await service.CreateAsync(Request());
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);

        var paid = await service.PayAsync(created.Value.Id, cashBox.Id, new DateOnly(2026, 12, 21));
        paid.IsSuccess.Should().BeTrue(paid.IsFailure ? paid.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "expense.pay");
        row.EntityName.Should().Be(nameof(Expense));
        row.EntityId.Should().Be(created.Value.Id.ToString());
        row.UserId.Should().Be(3, "سداد مصروف لازم يتسجل باسم اللي عمله");
    }
}
