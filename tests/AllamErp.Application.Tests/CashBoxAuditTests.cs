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
/// الخزائن والتحويل بينها: التحويل بين خزينتين بحسابين مختلفين بيرحّل قيد، ولازم يتسجل
/// باسم اللي عمله. والتحويل اللي رصيده مش كافي مايسيبش صف تدقيق.
/// </summary>
public sealed class CashBoxAuditTests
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
        foreach (var row in new (string Key, string Code, string Name, string Type, string Side)[]
                 {
                     (AccountKeys.Cash, "1110", "خزينة", "asset", "debit"),
                     (AccountKeys.AccountsReceivable, "1210", "عملاء", "asset", "debit")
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
    }

    private static CashBoxService Boxes(AppDbContext db, FixedClock clock) =>
        new(db, new JournalPostingService(db, new DocumentSequenceService(db), clock),
            new DocumentSequenceService(db), Writer(db), new Manager(), clock);

    private static async Task<(int CashId, int BankId)> SeedBoxesAsync(AppDbContext db)
    {
        var cash = new CashBox { Code = "CSH-1", Name = "خزينة رئيسية", AccountCode = "1110", BoxType = "cash", Balance = 1000m };
        // حساب بنكي مختلف عن حساب الخزينة عشان التحويل يترحّل بقيد بين حسابين.
        db.Accounts.Add(new Account { Code = "1120", Name = "بنك", AccountType = "asset", NormalSide = "debit", IsActive = true });
        var bank = new CashBox { Code = "BNK-1", Name = "بنك مصر", AccountCode = "1120", BoxType = "bank", Balance = 0m };
        db.CashBoxes.Add(cash);
        db.CashBoxes.Add(bank);
        await db.SaveChangesAsync();
        return (cash.Id, bank.Id);
    }

    [Fact]
    public async Task Transferring_between_cash_boxes_is_audited()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        var clock = new FixedClock();
        await SeedChartAndYearAsync(db);
        var (cashId, bankId) = await SeedBoxesAsync(db);

        var result = await Boxes(db, clock).TransferAsync(new CashBoxTransfer(cashId, bankId, 400m,
            new DateOnly(2026, 12, 20), "تحويل إيداع"));
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "cashbox.transfer");
        row.EntityName.Should().Be(nameof(Voucher));
        row.EntityId.Should().Be(result.Value.Id.ToString());
        row.UserId.Should().Be(3, "التحويل بين الخزائن لازم يتسجل باسم اللي عمله");

        var boxes = await db.CashBoxes.AsNoTracking().ToListAsync();
        boxes.Single(b => b.Id == cashId).Balance.Should().Be(600m);
        boxes.Single(b => b.Id == bankId).Balance.Should().Be(400m);
    }

    [Fact]
    public async Task A_transfer_above_the_balance_is_refused_and_leaves_no_audit_row()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        var clock = new FixedClock();
        await SeedChartAndYearAsync(db);
        var (cashId, bankId) = await SeedBoxesAsync(db);

        var result = await Boxes(db, clock).TransferAsync(new CashBoxTransfer(cashId, bankId, 5000m,
            new DateOnly(2026, 12, 20), "تحويل أكبر من الرصيد"));

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("transfer.balance");
        (await db.AuditLogs.CountAsync(a => a.Action == "cashbox.transfer")).Should().Be(0);
    }
}
