using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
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
/// العمليات المالية الحساسة في المبيعات: إصدار فاتورة وإلغاؤها لازم يسيبوا صف
/// في AuditLogs بالمفتاح الصح واسم اللي عملها، والإلغاء كمان بالسبب.
/// الاختبار على SQLite حقيقي لأن الترقيم وقيد اليومية بيرحّلوا فعلاً.
/// </summary>
public sealed class InvoiceIssueCancelAuditTests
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

    /// <summary>شجرة حسابات مربوطة + سنة مالية مفتوحة: الفاتورة بترحّل قيد، فالاتنين لازمین.</summary>
    private static async Task SeedChartAndYearAsync(AppDbContext db)
    {
        var chart = new (string Key, string Code, string Name, string Type, string Side)[]
        {
            (AccountKeys.Cash, "1110", "خزينة", "asset", "debit"),
            (AccountKeys.AccountsReceivable, "1210", "عملاء", "asset", "debit"),
            (AccountKeys.Inventory, "1310", "مخزون", "asset", "debit"),
            (AccountKeys.SalesRevenue, "4110", "مبيعات", "revenue", "credit"),
            (AccountKeys.OtherRevenue, "4120", "إيراد آخر", "revenue", "credit"),
            (AccountKeys.OutputVat, "4130", "ضريبة مخرجات", "liability", "credit"),
            (AccountKeys.CostOfGoodsSold, "5100", "تكلفة النشاط", "expense", "debit")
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

    private static SalesService Sales(AppDbContext db, FixedClock clock) =>
        new(db, new JournalPostingService(db, new DocumentSequenceService(db), clock),
            new DocumentSequenceService(db), new SettingsService(db), Writer(db), new Manager(), clock);

    private static InvoiceRequest SimpleInvoice(int customerId, DateOnly date) =>
        new(customerId, date, null,
            new List<SalesLineRequest> { new(1, null, "خدمة تشغيل", 10m, 100m, 0m, 0m) },
            DiscountKind.None, 0m, 0m, null);

    private static async Task<(AppDbContext Db, SqliteConnection Connection, int CustomerId, Invoice Invoice)>
        IssuedInvoiceAsync()
    {
        var (db, connection) = await NewDbAsync();
        var clock = new FixedClock();
        await SeedChartAndYearAsync(db);

        var customer = new Customer { Code = "C-9", Name = "عميل اختبار", PaymentTermsDays = 30 };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var result = await Sales(db, clock).CreateInvoiceAsync(SimpleInvoice(customer.Id, new DateOnly(2026, 12, 20)));
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        return (db, connection, customer.Id, result.Value);
    }

    [Fact]
    public async Task Issuing_an_invoice_is_audited()
    {
        var (db, connection, _, invoice) = await IssuedInvoiceAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "invoice.issue");
        row.EntityName.Should().Be(nameof(Invoice));
        row.EntityId.Should().Be(invoice.Id.ToString());
        row.UserId.Should().Be(3, "إصدار فاتورة لازم يتسجل باسم اللي أصدرها");
        row.NewValueJson.Should().Contain("total=", "السجل لازم يحمل إجمالي الفاتورة وقت الإصدار");
    }

    [Fact]
    public async Task Cancelling_an_invoice_is_audited_with_the_reason()
    {
        var (db, connection, _, invoice) = await IssuedInvoiceAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        var clock = new FixedClock();

        var guard = new DocumentGuardService(db,
            new JournalPostingService(db, new DocumentSequenceService(db), clock), Writer(db), new Manager(), clock);

        var cancelled = await guard.CancelInvoiceAsync(invoice.Id, "كمية غلط على العميل", new DateOnly(2026, 12, 21));
        cancelled.IsSuccess.Should().BeTrue(cancelled.IsFailure ? cancelled.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "invoice.cancel");
        row.EntityName.Should().Be(nameof(Invoice));
        row.EntityId.Should().Be(invoice.Id.ToString());
        row.UserId.Should().Be(3, "إلغاء فاتورة لازم يتسجل باسم اللي ألغاها");
        row.Reason.Should().Be("كمية غلط على العميل");
        row.NewValueJson.Should().Be(invoice.InvoiceNumber);
    }
}
