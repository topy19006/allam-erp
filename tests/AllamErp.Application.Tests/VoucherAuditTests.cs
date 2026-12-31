using System;
using System.Collections.Generic;
using System.Linq;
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
/// السندات: القبض والصرف بيتحفظوا بقيد محاسبي، ولازم يتسجلوا في سجل التدقيق باسم اللي عملهم.
/// وإلغاء السند (قيد عكسي) أخطر من إنشائه، فلازم يتسجل بالسبب.
/// </summary>
public sealed class VoucherAuditTests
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
            (AccountKeys.AccountsReceivable, "1210", "عملاء", "asset", "debit"),
            (AccountKeys.CustomerAdvances, "1240", "دفعات مقدمة عملاء", "liability", "credit"),
            (AccountKeys.AccountsPayable, "2110", "موردون", "liability", "credit"),
            (AccountKeys.WithholdingTax, "2195", "ضريبة خصم وإضافة", "liability", "credit"),
            (AccountKeys.RoundingDifference, "7990", "فروق تقريب", "expense", "debit")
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

    private static async Task<(int CustomerId, int SupplierId, int CashBoxId)> SeedPartiesAsync(AppDbContext db)
    {
        var customer = new Customer { Code = "C-11", Name = "عميل سند" };
        var supplier = new Supplier { Code = "S-11", Name = "مورد سند", Balance = 0m };
        var cashBox = new CashBox { Code = "CSH-11", Name = "خزينة السندات", AccountCode = "1110", BoxType = "cash" };
        db.Customers.Add(customer);
        db.Suppliers.Add(supplier);
        db.CashBoxes.Add(cashBox);
        await db.SaveChangesAsync();
        return (customer.Id, supplier.Id, cashBox.Id);
    }

    private static VoucherService Vouchers(AppDbContext db, FixedClock clock) =>
        new(db, new JournalPostingService(db, new DocumentSequenceService(db), clock),
            new DocumentSequenceService(db), Writer(db), new Manager(), clock, new SettingsService(db));

    [Fact]
    public async Task Recording_a_receipt_voucher_is_audited()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        var clock = new FixedClock();
        await SeedChartAndYearAsync(db);
        var (customerId, _, cashBoxId) = await SeedPartiesAsync(db);

        var result = await Vouchers(db, clock).CreateReceiptAsync(customerId, cashBoxId, 500m,
            new DateOnly(2026, 12, 20), Array.Empty<VoucherAllocationRequest>());
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "voucher.receipt");
        row.EntityName.Should().Be(nameof(Voucher));
        row.EntityId.Should().Be(result.Value.Id.ToString());
        row.UserId.Should().Be(3, "سند القبض لازم يتسجل باسم اللي عمله");
        result.Value.JournalEntryId.Should().NotBeNull("السند بيتحفظ بقيد محاسبي");
    }

    [Fact]
    public async Task Recording_a_payment_voucher_is_audited()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        var clock = new FixedClock();
        await SeedChartAndYearAsync(db);
        var (_, supplierId, cashBoxId) = await SeedPartiesAsync(db);

        var result = await Vouchers(db, clock).CreatePaymentAsync(supplierId, cashBoxId, 300m,
            new DateOnly(2026, 12, 20), "سداد جزء من المديونية");
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "voucher.payment");
        row.EntityName.Should().Be(nameof(Voucher));
        row.EntityId.Should().Be(result.Value.Id.ToString());
        row.UserId.Should().Be(3, "سند الصرف لازم يتسجل باسم اللي عمله");
    }

    [Fact]
    public async Task Cancelling_a_voucher_is_audited_with_the_reason()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        var clock = new FixedClock();
        await SeedChartAndYearAsync(db);
        var (customerId, _, cashBoxId) = await SeedPartiesAsync(db);

        var receipt = await Vouchers(db, clock).CreateReceiptAsync(customerId, cashBoxId, 700m,
            new DateOnly(2026, 12, 20), Array.Empty<VoucherAllocationRequest>());
        receipt.IsSuccess.Should().BeTrue(receipt.IsFailure ? receipt.Error.Message : string.Empty);

        var guard = new DocumentGuardService(db,
            new JournalPostingService(db, new DocumentSequenceService(db), clock), Writer(db), new Manager(), clock);
        var cancelled = await guard.CancelVoucherAsync(receipt.Value.Id, "اتسجل على العميل الغلط",
            new DateOnly(2026, 12, 21));
        cancelled.IsSuccess.Should().BeTrue(cancelled.IsFailure ? cancelled.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "voucher.cancel");
        row.EntityName.Should().Be(nameof(Voucher));
        row.EntityId.Should().Be(receipt.Value.Id.ToString());
        row.UserId.Should().Be(3, "إلغاء سند لازم يتسجل باسم اللي عمله");
        row.Reason.Should().Be("اتسجل على العميل الغلط");
    }
}
