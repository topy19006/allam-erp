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
/// الفاتورة الملغية بتفضل في القايمة كسجل بعلامة «ملغي»، لكنها **مش داخلة في أي مجموع**:
/// لا مبيعات الشهر، ولا المستحق، ولا متأخر السداد. قبل كده كانت بتتحسب في التلاتة،
/// وشاشات الحسابات بتستثنيها — يعني رقمين مختلفين لنفس الحاجة في نفس البرنامج.
/// </summary>
public sealed class CancelledInvoiceOutOfTotalsTests
{
    private static readonly DateOnly Today = new(2026, 12, 31);

    private sealed class FixedClock : IClock
    {
        public DateTime UtcNow { get; } = new(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc);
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

    private static SalesService Service(AppDbContext db, IClock clock)
    {
        var user = new Manager();
        return new SalesService(db, new JournalPostingService(db, new DocumentSequenceService(db), clock),
            new DocumentSequenceService(db), new SettingsService(db), new AuditWriter(db, user, clock), user, clock);
    }

    private static async Task<Customer> AddCustomerAsync(AppDbContext db)
    {
        var customer = new Customer { Code = "C-1", Name = "ورشة النور للملابس", Balance = 0m };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return customer;
    }

    private static async Task<Invoice> AddInvoiceAsync(AppDbContext db, Customer customer, string number,
        decimal total, string status, DateOnly date)
    {
        var invoice = new Invoice
        {
            InvoiceNumber = number,
            CustomerId = customer.Id,
            InvoiceDate = date,
            DueDate = date.AddDays(-5),
            Status = status,
            Total = total,
            Subtotal = total,
            // فاتورة «مدفوعة» لازم يكون لها **مستند** دفع: التحصيل بيتحسب من صفوف الدفعات
            // (InvoicePayments + سندات القبض) مش من العمود المخزّن. فاتورة مدفوعة بلا صف
            // دفع هي بالظبط الانزياح اللي DataIntegrityService بيبلّغ عنه.
            PaidAmount = status == InvoiceStatus.Paid ? total : 0m,
            BaseTotal = total
        };
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync();
        if (status == InvoiceStatus.Paid)
        {
            db.InvoicePayments.Add(new InvoicePayment
            {
                InvoiceId = invoice.Id, PaymentDate = date, Amount = total, BaseAmount = total, Method = "cash"
            });
            await db.SaveChangesAsync();
        }
        return invoice;
    }

    [Fact]
    public async Task Cancelled_invoice_stays_in_the_list_but_out_of_every_total()
    {
        var (db, connection) = await NewDbAsync();
        await using var _ = connection;
        await using var __ = db;
        var clock = new FixedClock();
        var customer = await AddCustomerAsync(db);

        await AddInvoiceAsync(db, customer, "IV-1", 10_000m, InvoiceStatus.Issued, new DateOnly(2026, 12, 20));
        await AddInvoiceAsync(db, customer, "IV-2", 5_000m, InvoiceStatus.Paid, new DateOnly(2026, 12, 21));
        // ملغية: قديمة، ميعادها عدّى، وملهاش تحصيل — بالحساب القديم كانت بتزوّد المبيعات والمستحق والمتأخر.
        await AddInvoiceAsync(db, customer, "IV-3", 40_000m, InvoiceStatus.Cancelled, new DateOnly(2026, 12, 10));

        var page = await Service(db, clock).SalesOverviewAsync(new DateOnly(2026, 12, 1), Today, null, null, 1, 50);

        page.Rows.Should().HaveCount(3, "الملغية بتفضل في القايمة كسجل");
        page.Rows.Should().Contain(r => r.Status == InvoiceStatus.Cancelled);

        page.Summary.Total.Should().Be(15_000m, "10,000 + 5,000 — الـ40,000 الملغية مش مبيعات");
        page.Summary.Collected.Should().Be(5_000m);
        page.Summary.Outstanding.Should().Be(10_000m, "المستحق = 10,000 بس، من غير الملغية");
        page.Summary.Overdue.Should().Be(10_000m, "متأخر السداد من غير الملغية كمان");
        page.Summary.InvoiceCount.Should().Be(2, "عدد الفواتير المحسوبة ٢");
        page.Summary.OpenCount.Should().Be(1);
        page.Summary.OverdueCount.Should().Be(1, "فاتورة واحدة مفتوحة وميعادها عدّى — من غير الملغية");
    }
}
