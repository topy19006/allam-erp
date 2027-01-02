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
/// خزنة مش موجودة لازم تتقال صريحة قبل أي كتابة. قبل كده رقم الخزنة كان بيمشي على طول:
/// الصف بيتحفظ بـ<c>CashBoxId</c> معلّق، القاعدة بترفضه بـFK، والمستخدم بيشوف «الحفظ اترفض
/// من قاعدة البيانات» — أو الأسوأ، «ربط الحسابات غير مكتمل» في مسار التخصيص، وده بيودّيه
/// يدوّر في ربط الحسابات والمشكلة خزنة.
/// </summary>
public sealed class CashBoxGuardTests
{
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

    [Fact]
    public async Task A_payment_on_a_missing_cash_box_fails_before_anything_is_written()
    {
        var (db, connection) = await NewDbAsync();
        await using var _ = connection;
        await using var __ = db;
        var clock = new FixedClock();

        var customer = new Customer { Code = "C-BOX", Name = "عميل الخزنة", Balance = 0m };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        db.Invoices.Add(new Invoice
        {
            InvoiceNumber = "IV-BOX-1", CustomerId = customer.Id, InvoiceDate = new DateOnly(2026, 12, 20),
            DueDate = new DateOnly(2027, 1, 20), Status = InvoiceStatus.Issued, Kind = InvoiceKinds.Tax,
            Subtotal = 1_000m, Total = 1_140m, VatAmount = 140m, PaidAmount = 0m, BaseTotal = 1_140m
        });
        await db.SaveChangesAsync();
        var invoice = await db.Invoices.SingleAsync();

        // خزنة رقم ٩٩٩ مش موجودة في القاعدة — زي رقم جاي من طلب تكامل أو خزنة اتشالت من برّه البرنامج.
        var result = await Service(db, clock).AddPaymentAsync(invoice.Id, 500m, clock.Today, "cash", cashBoxId: 999);

        result.IsFailure.Should().BeTrue("الخزنة مش موجودة، فمفيش دفعة تتحفظ");
        result.Error.Code.Should().Be("sales.cashbox", "السبب لازم يقول «خزنة» مش «ربط الحسابات» ولا خطأ قاعدة بيانات");

        (await db.InvoicePayments.CountAsync()).Should().Be(0, "مفيش صف دفع يتكتب على خزنة مش موجودة");
        (await db.JournalEntries.CountAsync()).Should().Be(0,
            "ومفيش قيد يترحّل — قيد من غير صف دفع بيسيب البيانات مكسورة بنص");
        (await db.Invoices.SingleAsync()).PaidAmount.Should().Be(0m, "والفاتورة ما اتلمستش");
    }

    [Fact]
    public async Task Allocation_on_a_missing_cash_box_says_the_box_is_missing_not_the_account_mapping()
    {
        var (db, connection) = await NewDbAsync();
        await using var _ = connection;
        await using var __ = db;
        var clock = new FixedClock();

        var customer = new Customer { Code = "C-BOX-2", Name = "عميل التخصيص", Balance = 0m };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        db.Invoices.Add(new Invoice
        {
            InvoiceNumber = "IV-BOX-2", CustomerId = customer.Id, InvoiceDate = new DateOnly(2026, 12, 20),
            DueDate = new DateOnly(2027, 1, 20), Status = InvoiceStatus.Issued, Kind = InvoiceKinds.Tax,
            Subtotal = 1_000m, Total = 1_140m, VatAmount = 140m, PaidAmount = 0m, BaseTotal = 1_140m
        });
        await db.SaveChangesAsync();
        var invoice = await db.Invoices.SingleAsync();

        var result = await Service(db, clock).CollectAllocatedAsync(
            customer.Id, 500m, clock.Today, "cash", cashBoxId: 999, reference: null, notes: null,
            allocations: new[] { new AllocationRequest(invoice.Id, 500m) });

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("sales.cashbox",
            "قبل كده كانت بترجع «ربط الحسابات غير مكتمل» — رسالة بتودّي المستخدم لمكان غلط تمامًا");
        (await db.InvoicePayments.CountAsync()).Should().Be(0);
        (await db.JournalEntries.CountAsync()).Should().Be(0);
    }
}
