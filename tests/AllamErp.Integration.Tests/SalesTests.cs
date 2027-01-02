using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Integration.Tests;

[Collection("sqlserver")]
[Trait("db", "sqlserver")]
public class SalesTests
{
    private readonly SqlServerFixture _fixture;

    public SalesTests(SqlServerFixture fixture) => _fixture = fixture;

    private static ICurrentUser SalesUser()
    {
        var user = new CurrentUser();
        user.SignIn(new SessionUser
        {
            UserId = 3,
            UserName = "sales",
            RoleName = "مبيعات",
            Permissions = new Dictionary<string, ModulePermission> { [Modules.Sales] = new(true, true, true, false) }
        });
        return user;
    }

    private static SalesService CreateService(AppDbContext db, ICurrentUser user)
    {
        var posting = new JournalPostingService(db, new DocumentSequenceService(db), new SystemClock());
        return new SalesService(db, posting, new DocumentSequenceService(db), new SettingsService(db),
            new AuditWriter(db, user, new SystemClock()), user, new SystemClock());
    }

    private static async Task<Customer> NewCustomerAsync(AppDbContext db)
    {
        var customer = new Customer
        {
            Code = $"C-{Guid.NewGuid():N}"[..20],
            Name = "عميل اختبار",
            PaymentTermsDays = 30,
            CreatedAt = DateTime.UtcNow
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return customer;
    }

    [SkippableFact]
    public async Task Invoice_total_equals_net_plus_addition_plus_vat()
    {
        Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason ?? "SQL Server مش متاح");

        await using var db = _fixture.CreateContext();
        var customer = await NewCustomerAsync(db);
        var service = CreateService(db, SalesUser());

        var result = await service.CreateInvoiceAsync(new InvoiceRequest(
            customer.Id, new DateOnly(2026, 8, 1), null,
            new[]
            {
                new SalesLineRequest(1, null, "طباعة 200 قطعة", 200m, 12.5m, 0m, 14m),
                new SalesLineRequest(2, null, "شحن", 1m, 150m, 0m, 14m)
            },
            DiscountKind.Percent, 5m, 100m, "شحن"));

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        var invoice = result.Value;

        invoice.Total.Should().Be(invoice.Subtotal + invoice.AdditionAmount + invoice.VatAmount);
        invoice.Total.Should().Be(2983.95m);
        invoice.Subtotal.Should().Be(2517.50m);
        invoice.VatAmount.Should().Be(366.45m);
        invoice.JournalEntryId.Should().NotBeNull();
    }

    [SkippableFact]
    public async Task Invoice_detail_carries_each_line_vat_rate()
    {
        Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason ?? "SQL Server مش متاح");

        await using var db = _fixture.CreateContext();
        var customer = await NewCustomerAsync(db);
        var service = CreateService(db, SalesUser());

        var result = await service.CreateInvoiceAsync(new InvoiceRequest(
            customer.Id, new DateOnly(2026, 8, 6), null,
            new[]
            {
                new SalesLineRequest(1, null, "بند ضريبي 14%", 10m, 100m, 0m, 14m),
                new SalesLineRequest(2, null, "بند معفى", 2m, 50m, 0m, 0m)
            },
            DiscountKind.None, 0m, 0m, null));

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);

        var detail = await service.InvoiceDetailAsync(result.Value.Id);
        detail.Should().NotBeNull();
        // شاشة الفاتورة بتعرض نسبة الضريبة لكل بند من السطر نفسه. لو التفصيل رجّع صفر
        // للكل، الشاشة بترجع تعرض 14% على بند معفى زي العيب اللي اتشاف في اللقطة.
        detail!.Lines.Single(l => l.LineNo == 1).VatRatePct.Should().Be(14m);
        detail.Lines.Single(l => l.LineNo == 2).VatRatePct.Should().Be(0m);
    }

    [SkippableFact]
    public async Task Converting_a_quote_to_an_invoice_keeps_the_quoted_price()
    {
        Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason ?? "SQL Server مش متاح");

        await using var db = _fixture.CreateContext();
        var customer = await NewCustomerAsync(db);
        var service = CreateService(db, SalesUser());

        var quote = await service.CreateQuoteAsync(new QuoteRequest(
            customer.Id, new DateOnly(2026, 8, 2), new DateOnly(2026, 8, 20),
            new[] { new SalesLineRequest(1, null, "تشغيل للغير", 500m, 9.75m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, null));

        quote.IsSuccess.Should().BeTrue();

        // Prices change after the quote was issued; the invoice must still use the quoted values.
        var item = new Item { Sku = $"SKU-{Guid.NewGuid():N}"[..16], Name = "خامة", SalePrice = 99m, CreatedAt = DateTime.UtcNow };
        db.Items.Add(item);
        await db.SaveChangesAsync();

        var invoice = await service.CreateInvoiceAsync(new InvoiceRequest(
            customer.Id, new DateOnly(2026, 8, 10), null, Array.Empty<SalesLineRequest>(),
            DiscountKind.None, 0m, 0m, null, SourceQuoteId: quote.Value.Id));

        invoice.IsSuccess.Should().BeTrue(invoice.IsFailure ? invoice.Error.Message : string.Empty);
        invoice.Value.Subtotal.Should().Be(4875m);
        invoice.Value.Lines.Single().UnitPrice.Should().Be(9.75m);

        var refreshedQuote = await db.Quotes.AsNoTracking().SingleAsync(q => q.Id == quote.Value.Id);
        refreshedQuote.Status.Should().Be("invoiced");
    }

    [SkippableFact]
    public async Task Invoice_payment_cannot_exceed_the_remaining_balance()
    {
        Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason ?? "SQL Server مش متاح");

        await using var db = _fixture.CreateContext();
        var customer = await NewCustomerAsync(db);
        var service = CreateService(db, SalesUser());

        var invoice = await service.CreateInvoiceAsync(new InvoiceRequest(
            customer.Id, new DateOnly(2026, 8, 3), null,
            new[] { new SalesLineRequest(1, null, "خدمة", 10m, 100m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, null));

        var over = await service.AddPaymentAsync(invoice.Value.Id, 1200m, new DateOnly(2026, 8, 4));
        over.IsFailure.Should().BeTrue();
        over.Error.Code.Should().Be("sales.overpaid");

        var partial = await service.AddPaymentAsync(invoice.Value.Id, 500m, new DateOnly(2026, 8, 5));
        partial.IsSuccess.Should().BeTrue();

        var refreshed = await db.Invoices.AsNoTracking().SingleAsync(i => i.Id == invoice.Value.Id);
        refreshed.PaidAmount.Should().Be(500m);
        refreshed.Status.Should().Be(InvoiceStatus.PartiallyPaid);
    }

    [SkippableFact]
    public async Task Credit_note_cannot_exceed_the_invoice_and_reduces_receivables()
    {
        Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason ?? "SQL Server مش متاح");

        await using var db = _fixture.CreateContext();
        var customer = await NewCustomerAsync(db);
        var service = CreateService(db, SalesUser());

        var invoice = await service.CreateInvoiceAsync(new InvoiceRequest(
            customer.Id, new DateOnly(2026, 8, 6), null,
            new[] { new SalesLineRequest(1, null, "خدمة", 4m, 250m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, null));

        var balanceBefore = (await db.Customers.AsNoTracking().SingleAsync(c => c.Id == customer.Id)).Balance;

        var tooMuch = await service.CreateCreditNoteAsync(invoice.Value.Id, 2000m, new DateOnly(2026, 8, 7), "خطأ");
        tooMuch.IsFailure.Should().BeTrue();

        var ok = await service.CreateCreditNoteAsync(invoice.Value.Id, 114m, new DateOnly(2026, 8, 8), "خصم إضافي");
        ok.IsSuccess.Should().BeTrue(ok.IsFailure ? ok.Error.Message : string.Empty);

        var balanceAfter = (await db.Customers.AsNoTracking().SingleAsync(c => c.Id == customer.Id)).Balance;
        (balanceBefore - balanceAfter).Should().Be(114m);
    }

    [SkippableFact]
    public async Task Dtf_order_issues_an_invoice_with_a_journal_entry_and_only_once()
    {
        Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason ?? "SQL Server مش متاح");

        await using var db = _fixture.CreateContext();
        var customer = await NewCustomerAsync(db);
        var service = CreateService(db, SalesUser());

        // أمر DTF جاهز للفوترة: ٢٠٠ قطعة بإجمالي ٢٬٥٠٠ — يعني ١٢٫٥ للقطعة.
        var order = new DtfOrder
        {
            OrderNumber = ("DTF-" + Guid.NewGuid().ToString("N"))[..16],
            CustomerId = customer.Id,
            JobName = "تيشيرتات",
            QtyRequired = 200,
            SellingPriceTotal = 2500m,
            Status = DtfStatus.Delivered,
            Stage = DtfStage.Pressed,
            OrderDate = new DateOnly(2026, 8, 1),
            CreatedAt = DateTime.UtcNow
        };
        db.DtfOrders.Add(order);
        await db.SaveChangesAsync();

        var issued = await service.CreateInvoiceFromDtfAsync(order.Id, new DateOnly(2026, 8, 1));
        issued.IsSuccess.Should().BeTrue(issued.IsFailure ? issued.Error.Message : string.Empty);

        var invoice = issued.Value;
        invoice.DtfOrderId.Should().Be(order.Id);
        invoice.Subtotal.Should().Be(2500m, "٢٠٠ قطعة × ١٢٫٥ = سعر الأمر بالقرش");
        invoice.JournalEntryId.Should().NotBeNull(
            "فاتورة DTF لازم تسجّل قيد يومية — من غير القيد الإيراد بيفضل خارج الحسابات");

        var again = await service.CreateInvoiceFromDtfAsync(order.Id, new DateOnly(2026, 8, 1));
        again.IsFailure.Should().BeTrue("أمر DTF مايتفورش مرتين");
        again.Error.Code.Should().Be("sales.dtfInvoiced");
    }
}
