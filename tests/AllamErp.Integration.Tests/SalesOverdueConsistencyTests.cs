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
/// كارت «متأخر السداد» لازم يساوي مجموع الفواتير المتأخرة في الجدول — على SQLite كمان،
/// اللي بيخزّن decimal كنص فمقارنة العمودين ببعض بتطلع نص بنص.
/// </summary>
public class SalesOverdueConsistencyTests
{
    private static AppDbContext NewSqliteContext(SqliteConnection connection)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        var db = new AppDbContext(options);
        db.Database.EnsureCreated();
        return db;
    }

    private static ICurrentUser User()
    {
        var user = new CurrentUser();
        user.SignIn(new SessionUser
        {
            UserId = 1,
            UserName = "test",
            RoleName = "مدير",
            Permissions = new Dictionary<string, ModulePermission> { [Modules.Sales] = new(true, true, true, true) }
        });
        return user;
    }

    private static SalesService Service(AppDbContext db, ICurrentUser user, IClock clock) =>
        new(db, new JournalPostingService(db, new DocumentSequenceService(db), clock), new DocumentSequenceService(db),
            new SettingsService(db), new AuditWriter(db, user, clock), user, clock);

    /// <summary>العميل اللي الفواتير بتشاور عليه (Invoice() بتكتب CustomerId = 1) — لازم يكون موجود.</summary>
    private static async Task SeedCustomerAsync(AppDbContext db)
    {
        db.Customers.Add(new Customer
        {
            Code = "C-OVERDUE", Name = "عميل متأخرات", Phone = "01000000000", OpeningBalance = 0m,
            CreditLimit = 50000m, CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
    }

    private static Invoice Invoice(string number, decimal total, decimal paid, DateOnly dueDate) => new()
    {
        InvoiceNumber = number,
        CustomerId = 1,
        InvoiceDate = dueDate.AddDays(-30),
        DueDate = dueDate,
        Kind = InvoiceKinds.Tax,
        Status = paid >= total ? InvoiceStatus.Paid : InvoiceStatus.PartiallyPaid,
        CurrencyCode = CurrencyCodes.Base,
        FxRate = 1m,
        Subtotal = total,
        VatAmount = 0m,
        Total = total,
        BaseTotal = total,
        PaidAmount = paid,
        CreatedAt = DateTime.UtcNow
    };

    [Fact]
    public async Task Overdue_card_equals_overdue_rows_on_sqlite()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = NewSqliteContext(connection);

        await SeedCustomerAsync(db);
        var clock = new FixedClock(new DateOnly(2026, 12, 30));
        var user = User();

        // ٩٠٠ مدفوع ١٠٠٠ (دفع زيادة): نص «٩٠٠» أكبر من «١٠٠٠» عند SQLite، لكنه مش متأخر.
        db.Invoices.Add(Invoice("INV-A", 900m, 1000m, new DateOnly(2026, 11, 1)));
        // ١٠٠٠ مدفوع ٩٠٠: متأخر فعلاً بمبلغ ١٠٠، ومقارنة النص بتقول العكس.
        db.Invoices.Add(Invoice("INV-B", 1000m, 900m, new DateOnly(2026, 11, 1)));
        // مسددة بالكامل: مش متأخرة.
        db.Invoices.Add(Invoice("INV-C", 500m, 500m, new DateOnly(2026, 11, 1)));
        // متبقية لكن الاستحقاق لسه مجاش: مش متأخرة.
        db.Invoices.Add(Invoice("INV-D", 2000m, 0m, new DateOnly(2027, 2, 1)));
        await db.SaveChangesAsync();

        var service = Service(db, user, clock);
        var page = await service.SalesOverviewAsync(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 30), null, null,
            1, 50);

        page.Summary.OverdueCount.Should().Be(1);
        page.Summary.Overdue.Should().Be(100m);

        var overdueRows = page.Rows.Where(r => r.Overdue).ToList();
        overdueRows.Should().ContainSingle().Which.Number.Should().Be("INV-B");
        overdueRows.Sum(r => r.Remaining).Should().Be(page.Summary.Overdue);
        overdueRows.Count.Should().Be(page.Summary.OverdueCount);
    }

    [Fact]
    public async Task Remaining_only_filter_uses_numeric_remaining_on_sqlite()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = NewSqliteContext(connection);

        await SeedCustomerAsync(db);
        var clock = new FixedClock(new DateOnly(2026, 12, 30));
        db.Invoices.Add(Invoice("INV-A", 900m, 1000m, new DateOnly(2026, 11, 1)));   // مدفوعة زيادة
        db.Invoices.Add(Invoice("INV-B", 1000m, 900m, new DateOnly(2026, 11, 1)));   // عليها متبقي
        await db.SaveChangesAsync();

        var service = Service(db, User(), clock);
        var page = await service.SalesOverviewAsync(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 30), null, null,
            1, 50, remainingOnly: true);

        page.Rows.Should().ContainSingle().Which.Number.Should().Be("INV-B");
    }
}
