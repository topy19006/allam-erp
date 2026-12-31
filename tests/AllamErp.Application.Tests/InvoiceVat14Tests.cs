using System;
using System.Collections.Generic;
using System.Linq;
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
/// ضريبة القيمة المضافة ١٤٪ — نسبة مصر الحقيقية اللي كل فواتير محمد بيها.
/// الحساب لازم يطلع: بند ١٠٠٠ × ٢ = صافي ٢٠٠٠، ضريبة ٢٨٠، إجمالي ٢٢٨٠،
/// وشاشة الفاتورة لازم تقرا نفس الأرقام من InvoiceDetail.
/// </summary>
public sealed class InvoiceVat14Tests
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
            (AccountKeys.Inventory, "1310", "مخزون", "asset", "debit"),
            (AccountKeys.SalesRevenue, "4110", "مبيعات", "revenue", "credit"),
            (AccountKeys.OtherRevenue, "4120", "إيراد آخر", "revenue", "credit"),
            (AccountKeys.OutputVat, "4130", "ضريبة مخرجات", "liability", "credit"),
            (AccountKeys.InputVat, "1410", "ضريبة مدخلات", "asset", "debit"),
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

    private static SalesService Sales(AppDbContext db, IClock clock) =>
        new(db, new JournalPostingService(db, new DocumentSequenceService(db), clock),
            new DocumentSequenceService(db), new SettingsService(db), Writer(db), new Manager(), clock);

    private static InvoiceRequest Vat14Invoice(int customerId) =>
        new(customerId, new DateOnly(2026, 12, 30), null,
            new[] { new SalesLineRequest(1, null, "بند ضريبة 14%", 2m, 1000m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, null);

    [Fact]
    public async Task Invoice_1000_times_2_at_14_percent_is_2280()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        await SeedChartAndYearAsync(db);

        var customer = new Customer { Code = "C-VAT", Name = "عميل ضريبة", PaymentTermsDays = 30 };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var sales = Sales(db, new FixedClock());
        var result = await sales.CreateInvoiceAsync(Vat14Invoice(customer.Id));
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);

        var invoice = result.Value;
        invoice.Subtotal.Should().Be(2_000m, "١٠٠٠ × ٢ قبل الضريبة");
        invoice.VatAmount.Should().Be(280m, "٢٠٠٠ × ١٤٪");
        invoice.Total.Should().Be(2_280m, "٢٠٠٠ + ٢٨٠");

        // نفس الأرقام اللي شاشة الفاتورة بتعرضها
        var detail = await sales.InvoiceDetailAsync(invoice.Id);
        detail.Should().NotBeNull();
        detail!.Net.Should().Be(2_000m);
        detail.Vat.Should().Be(280m);
        detail.Total.Should().Be(2_280m);
        detail.Remaining.Should().Be(2_280m);
    }
}
