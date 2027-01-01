using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// أعمار الديون في كشف حساب العميل لازم تساوي رصيد الكشف، وكل فاتورة تقع في خانة واحدة بس.
/// العيب اللي اتصلح: الحساب كان بياخد <c>PaidAmount</c> الجاري، فأي دفعة بتاريخ بعد آخر الفترة
/// كانت بتطلّع «حالي» أقل من الرصيد بفرق كبير (كشف حقيقي: ٥٩٬٧٧٩٫٩٠ بدل ٩٢٬٠١٩٫٩٠).
/// </summary>
public class StatementAgingTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly AppDbContext _db;
    private readonly ReportsAnalyticsService _service;

    public StatementAgingTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options;
        _db = new AppDbContext(options);
        _db.Database.EnsureCreated();
        _service = new ReportsAnalyticsService(_db, new SystemClock());

        _db.Customers.Add(new Customer
        {
            Id = 1, Code = "C-1", Name = "براند ستريت وير", PaymentTermsDays = 0, CreatedAt = DateTime.UtcNow
        });
        // السندات بتشاور على الخزنة رقم ١ — لازم تكون موجودة.
        _db.CashBoxes.Add(new CashBox { Id = 1, Code = "CB-1", Name = "خزينة رئيسية" });
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    private void AddInvoice(int id, string number, DateOnly date, decimal total, DateOnly? dueDate = null)
    {
        _db.Invoices.Add(new Invoice
        {
            Id = id, InvoiceNumber = number, CustomerId = 1, InvoiceDate = date, DueDate = dueDate ?? date,
            Kind = InvoiceKinds.Tax, Status = InvoiceStatus.Issued, CurrencyCode = CurrencyCodes.Base, FxRate = 1m,
            Subtotal = total, VatAmount = 0m, Total = total, BaseTotal = total, PaidAmount = 0m,
            CreatedAt = DateTime.UtcNow
        });
    }

    /// <summary>لقطة حقيقية: ٤ فواتير في ديسمبر، والعميل دفع ٣٢٬٢٤٠ بعد آخر الشهر.</summary>
    [Fact]
    public async Task Aging_equals_the_statement_balance_when_a_payment_lands_after_the_period()
    {
        var from = new DateOnly(2026, 12, 1);
        var to = new DateOnly(2026, 12, 31);

        AddInvoice(1, "SO-2080", new DateOnly(2026, 12, 24), 12_240.00m, new DateOnly(2027, 1, 23));
        AddInvoice(2, "SO-2081", new DateOnly(2026, 12, 25), 39_360.00m, new DateOnly(2027, 1, 24));
        AddInvoice(3, "INV-2026-0002", new DateOnly(2026, 12, 28), 8_019.90m, new DateOnly(2027, 1, 27));
        AddInvoice(4, "SO-2086", new DateOnly(2026, 12, 30), 32_400.00m, new DateOnly(2027, 1, 29));
        await _db.SaveChangesAsync();

        // دفعة بتاريخ بعد آخر الفترة: PaidAmount الجاري بيتحدث، لكن الكشف والأعمار بتاريخ ٣١/١٢ مش شايفينها
        _db.InvoicePayments.Add(new InvoicePayment
        {
            Id = 1, InvoiceId = 4, Amount = 32_240.00m, PaymentDate = new DateOnly(2027, 1, 5),
            Method = "cash"
        });
        var invoice4 = await _db.Invoices.FindAsync(4);
        invoice4!.PaidAmount = 32_240.00m;
        invoice4.Status = InvoiceStatus.PartiallyPaid;
        await _db.SaveChangesAsync();

        var statement = await _service.StatementAsync(1, from, to);
        statement.Should().NotBeNull();
        var balance = statement!.Balance;

        var aging = await _service.CustomerAgingAsync(1, to);

        balance.Should().Be(92_019.90m, "رصيد الكشف = مجموع فواتير ديسمبر");
        aging.Total.Should().Be(balance, "مجموع خانات الأعمار لازم يساوي رصيد الكشف");
        aging.LinesTotal.Should().Be(aging.Total, "كل فاتورة في خانة واحدة بس");
        aging.Current.Should().Be(92_019.90m, "كل الفواتير في ديسمبر وميعادها لسه ما فاتش");
        aging.Days1To30.Should().Be(0m);
        aging.Over90.Should().Be(0m);
        aging.Lines.Should().OnlyContain(line => line.Bucket == "current");
    }

    /// <summary>
    /// الشكل الحقيقي في قاعدة العميل: التحصيل بيتسجل **سند قبض** (Voucher + VoucherAllocation)،
    /// مش InvoicePayment. السند بتاريخ بعد آخر الفترة كان بيقلّل «حالي» في كشف ديسمبر.
    /// </summary>
    [Fact]
    public async Task Receipt_voucher_after_the_period_does_not_reduce_this_period_aging()
    {
        var from = new DateOnly(2026, 12, 1);
        var to = new DateOnly(2026, 12, 31);
        AddInvoice(1, "SO-2086", new DateOnly(2026, 12, 30), 32_400.00m, new DateOnly(2027, 1, 29));
        await _db.SaveChangesAsync();

        var voucher = new Voucher
        {
            VoucherNumber = "RV-1", VoucherType = "receipt", CashBoxId = 1, PartyType = "customer", PartyId = 1,
            Amount = 32_240.00m, VoucherDate = new DateOnly(2027, 1, 5), Status = "posted",
            CurrencyCode = CurrencyCodes.Base, FxRate = 1m, BaseAmount = 32_240.00m, PaymentMethod = "cash",
            CreatedAt = DateTime.UtcNow
        };
        _db.Vouchers.Add(voucher);
        await _db.SaveChangesAsync();
        _db.VoucherAllocations.Add(new VoucherAllocation
        {
            VoucherId = voucher.Id, TargetType = "invoice", TargetId = 1, Amount = 32_240.00m
        });
        var invoice = await _db.Invoices.FindAsync(1);
        invoice!.PaidAmount = 32_240.00m;
        invoice.Status = InvoiceStatus.PartiallyPaid;
        await _db.SaveChangesAsync();

        var statement = await _service.StatementAsync(1, from, to);
        statement!.Balance.Should().Be(32_400.00m, "السند بتاريخ ٥/١ فمش داخل في كشف ديسمبر");

        var aging = await _service.CustomerAgingAsync(1, to);
        aging.Current.Should().Be(32_400.00m, "كله لسه مستحق في ٣١/١٢ — السند بعده");
        aging.Total.Should().Be(statement.Balance);
        aging.LinesTotal.Should().Be(aging.Total);
    }

    /// <summary>وسند جوه الفترة بيتخصم من الاتنين بنفس المقدار.</summary>
    [Fact]
    public async Task Receipt_voucher_inside_the_period_reduces_statement_and_aging_equally()
    {
        var from = new DateOnly(2026, 12, 1);
        var to = new DateOnly(2026, 12, 31);
        AddInvoice(1, "SO-2086", new DateOnly(2026, 12, 30), 32_400.00m, new DateOnly(2027, 1, 29));
        await _db.SaveChangesAsync();

        var voucher = new Voucher
        {
            VoucherNumber = "RV-2", VoucherType = "receipt", CashBoxId = 1, PartyType = "customer", PartyId = 1,
            Amount = 12_400.00m, VoucherDate = new DateOnly(2026, 12, 31), Status = "posted",
            CurrencyCode = CurrencyCodes.Base, FxRate = 1m, BaseAmount = 12_400.00m, PaymentMethod = "cash",
            CreatedAt = DateTime.UtcNow
        };
        _db.Vouchers.Add(voucher);
        await _db.SaveChangesAsync();
        _db.VoucherAllocations.Add(new VoucherAllocation
        {
            VoucherId = voucher.Id, TargetType = "invoice", TargetId = 1, Amount = 12_400.00m
        });
        var invoice = await _db.Invoices.FindAsync(1);
        invoice!.PaidAmount = 12_400.00m;
        invoice.Status = InvoiceStatus.PartiallyPaid;
        await _db.SaveChangesAsync();

        var statement = await _service.StatementAsync(1, from, to);
        statement!.Balance.Should().Be(20_000.00m);

        var aging = await _service.CustomerAgingAsync(1, to);
        aging.Current.Should().Be(20_000.00m);
        aging.Total.Should().Be(statement.Balance);
    }

    /// <summary>نفس العيب كان في تقرير «أعمار الديون» وفي «المستحق على العملاء» — الاتنين بيتحسبوا بتاريخ.</summary>
    [Fact]
    public async Task Aging_report_and_receivables_ignore_payments_after_the_date()
    {
        var asOf = new DateOnly(2026, 12, 31);
        AddInvoice(1, "INV-1", new DateOnly(2026, 12, 10), 20_000m, new DateOnly(2027, 1, 9));
        await _db.SaveChangesAsync();

        _db.InvoicePayments.Add(new InvoicePayment
        {
            Id = 1, InvoiceId = 1, Amount = 20_000m, PaymentDate = new DateOnly(2027, 1, 20), Method = "cash"
        });
        var invoice = await _db.Invoices.FindAsync(1);
        invoice!.PaidAmount = 20_000m;
        invoice.Status = InvoiceStatus.Paid;
        await _db.SaveChangesAsync();

        var insights = new AllamErp.Application.Services.Insights.ReportsInsightsService(_db, new SystemClock());
        (await insights.ReceivablesAsync(asOf)).Should().Be(20_000m,
            "الفاتورة كانت مفتوحة في ٣١/١٢ — التحصيل بتاريخ ٢٠/١");

        var clock = new SystemClock();
        var user = User();
        var posting = new JournalPostingService(_db, new DocumentSequenceService(_db), clock);
        var accounting = new AccountingSectionService(_db,
            new AccountingService(_db, posting, new AuditWriter(_db, user, clock), user, clock), posting,
            new AuditWriter(_db, user, clock), user, clock);
        var report = await accounting.DebtAgingAsync("customer", asOf);
        report.Rows.Should().ContainSingle();
        report.Rows[0].Current.Should().Be(20_000m);
        report.Totals.Total.Should().Be(20_000m);
    }

    private static ICurrentUser User()
    {
        var user = new AllamErp.Infrastructure.Security.CurrentUser();
        user.SignIn(new SessionUser
        {
            UserId = 1, UserName = "test", RoleName = "مدير",
            Permissions = new Dictionary<string, ModulePermission> { [Modules.Accounting] = new(true, true, true, true) }
        });
        return user;
    }

    /// <summary>دفعة قبل آخر الفترة بتقلّل الخانة الصح، والإشعار الدائن كمان.</summary>
    [Fact]
    public async Task Partial_payments_and_credit_notes_reduce_the_right_bucket()
    {
        var to = new DateOnly(2026, 12, 31);
        AddInvoice(1, "INV-1", new DateOnly(2026, 10, 1), 10_000m, new DateOnly(2026, 10, 1)); // متأخر ٩١ يوم
        AddInvoice(2, "INV-2", new DateOnly(2026, 12, 20), 5_000m, new DateOnly(2027, 1, 19)); // حالي (استحقاقه لسه مجاش)
        await _db.SaveChangesAsync();

        _db.InvoicePayments.Add(new InvoicePayment
        {
            Id = 1, InvoiceId = 1, Amount = 4_000m, PaymentDate = new DateOnly(2026, 11, 1),
            Method = "cash"
        });
        _db.CreditNotes.Add(new CreditNote
        {
            Id = 1, NoteNumber = "CN-1", InvoiceId = 1, CustomerId = 1, IssueDate = new DateOnly(2026, 11, 15),
            Reason = "مرتجع", Subtotal = 1_000m, VatAmount = 0m, Total = 1_000m, Status = "issued",
            CreatedAt = DateTime.UtcNow
        });
        await _db.SaveChangesAsync();

        var aging = await _service.CustomerAgingAsync(1, to);

        aging.Over90.Should().Be(5_000m, "١٠٬٠٠٠ − ٤٬٠٠٠ تحصيل − ١٬٠٠٠ إشعار = ٥٬٠٠٠ متأخر أكتر من ٩٠ يوم");
        aging.Current.Should().Be(5_000m);
        aging.Total.Should().Be(10_000m);
        aging.LinesTotal.Should().Be(aging.Total);
        aging.Lines.Should().HaveCount(2);
        aging.Lines.Select(l => l.Bucket).Should().BeEquivalentTo(new[] { "over90", "current" });
    }
}
