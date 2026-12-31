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
/// خصم الفاتورة بيتخصم مرة واحدة بس.
/// <c>Subtotal</c> مخزّن صافي **بعد** خصم الفاتورة (الخصم اتوزّع على السطور وقت الحساب)،
/// وأربع أماكن كانت بتطرح <c>DiscountAmount</c> تاني: شاشة تفاصيل الفاتورة، إقرار الضريبة
/// الشهري، ربحية الفواتير، وسعر أمر التشغيل الناتج من عرض سعر. فاتورة ١٠٬٠٠٠ بخصم ٧٫٥٪
/// كانت تتعرض بصافي ٨٬٥٠٠ وضريبة ٢٬٠٤٥ بدل ٩٬٢٥٠ و١٬٢٩٥.
/// </summary>
public sealed class InvoiceDiscountAccuracyTests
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

    /// <summary>فاتورة ٤ سطور × ١٠ × ٢٥٠ = ١٠٬٠٠٠ بخصم فاتورة ٣٪ = ٣٠٠ (تحت حد الدور ٥٪).</summary>
    private static InvoiceRequest DiscountedInvoice(int customerId) =>
        new(customerId, new DateOnly(2026, 12, 20), null,
            Enumerable.Range(1, 4)
                .Select(n => new SalesLineRequest(n, null, $"بند {n}", 10m, 250m, 0m, 14m)).ToList(),
            DiscountKind.Percent, 3m, 0m, null);

    private static async Task<(AppDbContext Db, SqliteConnection Connection, int CustomerId, Invoice Invoice)>
        DiscountedInvoiceAsync()
    {
        var (db, connection) = await NewDbAsync();
        await SeedChartAndYearAsync(db);

        var customer = new Customer { Code = "C-7", Name = "عميل خصم", PaymentTermsDays = 30 };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var result = await Sales(db, new FixedClock()).CreateInvoiceAsync(DiscountedInvoice(customer.Id));
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        return (db, connection, customer.Id, result.Value);
    }

    [Fact]
    public async Task Invoice_detail_shows_the_discount_once()
    {
        var (db, connection, _, invoice) = await DiscountedInvoiceAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        invoice.Subtotal.Should().Be(9_700m, "الصافي المخزّن بعد الخصم");
        invoice.DiscountAmount.Should().Be(300m);

        var detail = await Sales(db, new FixedClock()).InvoiceDetailAsync(invoice.Id);
        detail.Should().NotBeNull();
        detail!.Net.Should().Be(9_700m, "الخصم اتخصم مرة واحدة وقت الحساب");
        detail.Vat.Should().Be(1_358m);
        detail.Total.Should().Be(11_058m);
        detail.Discount.Should().Be(300m);
    }

    [Fact]
    public async Task Invoice_detail_remaining_subtracts_credit_notes()
    {
        var (db, connection, _, invoice) = await DiscountedInvoiceAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var sales = Sales(db, new FixedClock());
        var credit = await sales.CreateCreditNoteAsync(invoice.Id, 2_146.05m, new DateOnly(2026, 12, 21), "مرتجع جزئي");
        credit.IsSuccess.Should().BeTrue(credit.IsFailure ? credit.Error.Message : string.Empty);

        var detail = await sales.InvoiceDetailAsync(invoice.Id);
        detail!.Credited.Should().Be(2_146.05m);
        detail.Remaining.Should().Be(8_911.95m, "١١٬٠٥٨ − ٠ مدفوع − ٢٬١٤٦٫٠٥ مرتجع");
    }

    [Fact]
    public async Task Annual_vat_review_base_uses_net_after_the_discount()
    {
        var (db, connection, _, _) = await DiscountedInvoiceAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var service = new TaxReconciliationService(db, new JournalPostingService(db,
            new DocumentSequenceService(db), new FixedClock()));
        var review = await service.AnnualReviewAsync(2026);

        var december = review.Months.Single(r => r.Month == 12);
        december.Sales.Should().Be(9_700m, "أساس ضريبة المخرجات = الصافي بعد الخصم، مش ٩٬٤٠٠");
        december.InvoiceOutputVat.Should().Be(1_358m);
    }

    [Fact]
    public async Task Invoice_profit_uses_net_after_the_discount()
    {
        var (db, connection, _, invoice) = await DiscountedInvoiceAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;

        var clock = new FixedClock();
        var service = new InvoiceCostingService(db, new JournalPostingService(db,
            new DocumentSequenceService(db), clock), new SettingsService(db), Writer(db), new Manager(), clock);
        var rows = await service.GrossProfitAsync(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31));

        var row = rows.Single(r => r.InvoiceId == invoice.Id);
        row.NetSales.Should().Be(9_700m, "إيراد الفاتورة صافي بعد الخصم، مرة واحدة");
    }

    [Fact]
    public async Task Quote_to_order_price_uses_net_after_the_discount()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        await SeedChartAndYearAsync(db);

        var customer = new Customer { Code = "C-8", Name = "عميل عرض", PaymentTermsDays = 30 };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var clock = new FixedClock();
        var sales = Sales(db, clock);
        var quote = await sales.CreateQuoteAsync(new QuoteRequest(customer.Id, new DateOnly(2026, 12, 20), null,
            Enumerable.Range(1, 4).Select(n => new SalesLineRequest(n, null, $"بند {n}", 10m, 250m, 0m, 14m)).ToList(),
            DiscountKind.Percent, 3m, 0m, null));
        quote.IsSuccess.Should().BeTrue(quote.IsFailure ? quote.Error.Message : string.Empty);

        var order = await sales.ConvertQuoteToOrderAsync(quote.Value.Id, new DateOnly(2027, 1, 20));
        order.IsSuccess.Should().BeTrue(order.IsFailure ? order.Error.Message : string.Empty);

        // ٤٠ قطعة على صافي ٩٬٧٠٠ = ٢٤٢٫٥٠ للقطعة (مش ٩٬٤٠٠ ÷ ٤٠ = ٢٣٥).
        order.Value.SalePrice.Should().Be(242.50m);
    }
}
