using AllamErp.Application.Abstractions;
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

namespace AllamErp.Integration.Tests;

/// <summary>
/// فلتر مدى الإجمالي في شاشة المبيعات: المقارنة على SQLite نص بنص، فـ«٩٠٠» بتطلع أكبر من «١٠٠٠».
/// </summary>
public class SalesRangeFilterTests
{
    [Fact]
    public async Task Total_range_filter_is_numeric_on_sqlite()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        db.Database.EnsureCreated();

        var clock = new FixedClock(new DateOnly(2026, 12, 30));
        var user = new CurrentUser();
        user.SignIn(new SessionUser
        {
            UserId = 1, UserName = "test", RoleName = "مدير",
            Permissions = new Dictionary<string, ModulePermission> { [Modules.Sales] = new(true, true, true, true) }
        });

        db.Customers.Add(new Customer
        {
            Code = "C001", Name = "عميل نقدي", Phone = "01000000000", OpeningBalance = 0m,
            CreditLimit = 50000m, CreatedAt = new DateTime(2026, 1, 1)
        });
        await db.SaveChangesAsync();

        db.Invoices.Add(new Invoice
        {
            InvoiceNumber = "INV-900", CustomerId = 1, InvoiceDate = new DateOnly(2026, 12, 1),
            Kind = InvoiceKinds.Tax, Status = InvoiceStatus.Paid, CurrencyCode = CurrencyCodes.Base, FxRate = 1m,
            Subtotal = 900m, Total = 900m, BaseTotal = 900m, PaidAmount = 900m, CreatedAt = DateTime.UtcNow
        });
        db.Invoices.Add(new Invoice
        {
            InvoiceNumber = "INV-1000", CustomerId = 1, InvoiceDate = new DateOnly(2026, 12, 2),
            Kind = InvoiceKinds.Tax, Status = InvoiceStatus.Paid, CurrencyCode = CurrencyCodes.Base, FxRate = 1m,
            Subtotal = 1000m, Total = 1000m, BaseTotal = 1000m, PaidAmount = 1000m, CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var sales = new SalesService(db, new JournalPostingService(db, new DocumentSequenceService(db), clock),
            new DocumentSequenceService(db), new SettingsService(db), new AuditWriter(db, user, clock), user, clock);

        var page = await sales.SalesOverviewAsync(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 30), null, null,
            1, 50, minTotal: 950m);

        page.Rows.Should().ContainSingle().Which.Number.Should().Be("INV-1000");
        page.Summary.InvoiceCount.Should().Be(1);
    }
}

/// <summary>شرائح ضريبة المرتبات: الترتيب على SQLite نص، فـ«١٠٠٠» بتسبق «٩٠٠».</summary>
public class PayrollTaxBracketOrderTests
{
    [Fact]
    public async Task Brackets_are_ordered_by_amount_numerically_on_sqlite()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        db.Database.EnsureCreated();

        db.PayrollTaxBrackets.Add(new PayrollTaxBracket { Seq = 1, FromAmount = 1000m, ToAmount = 2000m, RatePct = 10m, IsActive = true });
        db.PayrollTaxBrackets.Add(new PayrollTaxBracket { Seq = 2, FromAmount = 900m, ToAmount = 1000m, RatePct = 5m, IsActive = true });
        await db.SaveChangesAsync();

        var clock = new FixedClock(new DateOnly(2026, 12, 30));
        var user = new CurrentUser();
        user.SignIn(new SessionUser
        {
            UserId = 1, UserName = "test", RoleName = "مدير",
            Permissions = new Dictionary<string, ModulePermission> { [Modules.Payroll] = new(true, true, true, true) }
        });
        var payroll = new PayrollService(db, new JournalPostingService(db, new DocumentSequenceService(db), clock),
            new AuditWriter(db, user, clock), user, clock, new SettingsService(db));

        var rows = await payroll.TaxBracketsAsync();

        rows.Select(r => r.FromAmount).Should().ContainInOrder(900m, 1000m);
    }
}

public sealed class FixedClock : IClock
{
    public FixedClock(DateOnly day) => UtcNow = new DateTime(day.Year, day.Month, day.Day, 9, 0, 0, DateTimeKind.Utc);
    public DateTime UtcNow { get; }
    public DateOnly Today => DateOnly.FromDateTime(UtcNow);
}
