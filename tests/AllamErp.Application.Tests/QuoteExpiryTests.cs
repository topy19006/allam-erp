using System;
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
/// عرض السعر المنتهي: لازم يتعلّم «منتهي» ولازم يترفض تحويله لفاتورة بكود <c>sales.quoteExpired</c>.
/// الإصلاح في #694 كان من غير تغطية: التيست الموجود بيفشل لسبب تاني خالص (العرض اتحوّل لأمر
/// تشغيل قبله)، فشرط الانتهاء كان ممكن يتكسر بصمت ومحمد يبعت عرض منتهي من غير ما يعرف.
/// </summary>
public sealed class QuoteExpiryTests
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

    [Fact]
    public async Task Expired_quote_is_labelled_and_blocked()
    {
        var (db, connection) = await NewDbAsync();
        using var _ = connection;
        using var __ = db;
        await SeedChartAndYearAsync(db);

        var customer = new Customer { Code = "C-Q1", Name = "عميل عرض", PaymentTermsDays = 30 };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var clock = new FixedClock();
        var sales = Sales(db, clock);

        var quote = await sales.CreateQuoteAsync(new QuoteRequest(customer.Id, new DateOnly(2026, 12, 20),
            new DateOnly(2026, 12, 29),
            new[] { new SalesLineRequest(1, null, "تيشيرت مطبوع", 100m, 50m, 0m, 0m) },
            DiscountKind.None, 0m, 0m, null));
        quote.IsSuccess.Should().BeTrue(quote.IsFailure ? quote.Error.Message : string.Empty);

        var detail = await sales.QuoteDetailAsync(quote.Value.Id);
        detail.Should().NotBeNull();
        detail!.Today.Should().Be(new DateOnly(2026, 12, 30), "اليوم جاي من الساعة المحقونة");
        detail.IsExpired.Should().BeTrue("ValidUntil 29/12/2026 قبل النهاردة 30/12/2026");
        detail.StatusLabel.Should().Be("منتهي");

        var convert = await sales.ConvertQuoteAsync(quote.Value.Id);
        convert.IsFailure.Should().BeTrue("عرض منتهي مينفعش يتحول لفاتورة");
        convert.Error.Code.Should().Be("sales.quoteExpired");
        convert.Error.Message.Should().Contain("29/12/2026");
    }

    [Fact]
    public async Task Valid_quote_is_live()
    {
        var (db, connection) = await NewDbAsync();
        using var _ = connection;
        using var __ = db;
        await SeedChartAndYearAsync(db);

        var customer = new Customer { Code = "C-Q2", Name = "عميل عرض ٢", PaymentTermsDays = 30 };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var clock = new FixedClock();
        var sales = Sales(db, clock);

        var quote = await sales.CreateQuoteAsync(new QuoteRequest(customer.Id, new DateOnly(2026, 12, 20),
            new DateOnly(2027, 1, 10),
            new[] { new SalesLineRequest(1, null, "تيشيرت مطبوع", 100m, 50m, 0m, 0m) },
            DiscountKind.None, 0m, 0m, null));
        quote.IsSuccess.Should().BeTrue(quote.IsFailure ? quote.Error.Message : string.Empty);

        var detail = await sales.QuoteDetailAsync(quote.Value.Id);
        detail!.IsExpired.Should().BeFalse("ValidUntil 10/01/2027 بعد النهاردة");
        detail.StatusLabel.Should().Be("ساري");
    }
}
