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
/// دفعة مسجّلة على الفاتورة بـPaidAmount بس (من غير سند قبض ولا دفعة مربوطة) كانت بتخلّي العميل
/// مدين بمبلغ دفعه فعلًا. الفحص بيطلع المشكلة، والإصلاح بيعمل سند قبض بتاريخ الفاتورة ويربطه بيها.
/// </summary>
public class UndatedPaymentRepairTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly AppDbContext _db;
    private readonly ICurrentUser _user;
    private readonly SystemClock _clock = new();

    public UndatedPaymentRepairTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options;
        _db = new AppDbContext(options);
        _db.Database.EnsureCreated();
        new DbSeeder(_db, new Pbkdf2PasswordHasher(), _clock).SeedAsync().GetAwaiter().GetResult();
        // التيست بيبني تواريخ بالنسبة للنهاردة، فأول السنة بيدخل في السنة اللي فاتت.
        FiscalYearTestSeed.EnsurePreviousAndCurrentYearAsync(_db, _clock).GetAwaiter().GetResult();

        _user = new CurrentUser();
        _user.SignIn(new SessionUser
        {
            UserId = 1, UserName = "admin", RoleName = "مدير النظام", CanViewCost = true,
            Permissions = new Dictionary<string, ModulePermission>
            {
                [Modules.Sales] = new(true, true, true, true),
                [Modules.Accounting] = new(true, true, true, true)
            }
        });
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    [Fact]
    public async Task Undated_payment_is_flagged_and_fixed_with_a_receipt_voucher()
    {
        var customer = new Customer { Code = "C-9", Name = "عميل دفع من غير سند", CreatedAt = _clock.UtcNow };
        _db.Customers.Add(customer);
        await _db.SaveChangesAsync();

        var date = new DateOnly(2026, 12, 20);
        var invoice = new Invoice
        {
            InvoiceNumber = "INV-UNDATED", CustomerId = customer.Id, InvoiceDate = date, DueDate = date.AddDays(30),
            Kind = InvoiceKinds.Tax, Status = InvoiceStatus.PartiallyPaid, CurrencyCode = CurrencyCodes.Base,
            FxRate = 1m, Subtotal = 10_000m, VatAmount = 0m, Total = 10_000m, BaseTotal = 10_000m,
            PaidAmount = 4_000m, CreatedAt = _clock.UtcNow
        };
        _db.Invoices.Add(invoice);
        await _db.SaveChangesAsync();

        var posting = new JournalPostingService(_db, new DocumentSequenceService(_db), _clock);
        var audit = new AuditWriter(_db, _user, _clock);
        var vouchers = new VoucherService(_db, posting, new DocumentSequenceService(_db), audit, _user, _clock,
            new SettingsService(_db));
        var integrity = new DataIntegrityService(_db, _clock, audit, vouchers);

        var issues = await integrity.CheckAsync();
        issues.Should().Contain(i => i.Code == "invoice.undatedPayment" && i.Reference == "INV-UNDATED",
            "الدفعة من غير مستند لازم تظهر في فحص السلامة");
        var issue = issues.First(i => i.Code == "invoice.undatedPayment");
        issue.Title.Should().Be("دفعة مسجلة من غير سند قبض");
        issue.Detail.Should().Contain("4,000.00");
        issue.HasFix.Should().BeTrue();

        var preview = await integrity.PreviewFixAsync(FixKeys.InvoiceUndatedReceipt);
        preview.IsSuccess.Should().BeTrue(preview.IsFailure ? preview.Error.Message : string.Empty);
        preview.Value.Affected.Should().Be(1);

        var applied = await integrity.ApplyFixAsync(FixKeys.InvoiceUndatedReceipt);
        applied.IsSuccess.Should().BeTrue(applied.IsFailure ? applied.Error.Message : string.Empty);

        var allocation = await _db.VoucherAllocations.FirstAsync(a => a.TargetType == "invoice" && a.TargetId == invoice.Id);
        allocation.Amount.Should().Be(4_000m, "السند بيتعمل بالمبلغ المسجّل نفسه");
        var voucher = await _db.Vouchers.FirstAsync(v => v.Id == allocation.VoucherId);
        voucher.VoucherDate.Should().Be(date, "بتاريخ الفاتورة");

        var reloaded = await _db.Invoices.AsNoTracking().FirstAsync(i => i.Id == invoice.Id);
        reloaded.PaidAmount.Should().Be(4_000m, "السند بيرفع المدفوع تاني، فالمدفوع لازم يفضل ٤٬٠٠٠");

        (await integrity.CheckAsync()).Should().NotContain(i => i.Code == "invoice.undatedPayment");

        // وبعد الإصلاح: رصيد الكشف وأعمار الديون بيتفقوا
        var analytics = new ReportsAnalyticsService(_db, _clock);
        var statement = await analytics.StatementAsync(customer.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31));
        var aging = await analytics.CustomerAgingAsync(customer.Id, new DateOnly(2026, 12, 31));
        statement!.Balance.Should().Be(6_000m);
        aging.Total.Should().Be(statement.Balance);
    }
}
