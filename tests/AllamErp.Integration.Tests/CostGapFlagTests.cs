using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using FluentAssertions;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// «تكلفة مش مسجلة» لازم تطلع من الخدمة نفسها، مش من الشاشة بس: صنف متكلفته صفر
/// إيراده كله بيتحسب «من غير تكلفة»، وصنف بتكلفة مسجلة مبيتحسبش عليه ولا جنيه.
/// </summary>
[Collection("sqlserver")]
[Trait("db", "sqlserver")]
public class CostGapFlagTests
{
    private readonly SqlServerFixture _fixture;

    public CostGapFlagTests(SqlServerFixture fixture) => _fixture = fixture;

    private static readonly DateOnly From = new(2026, 6, 1);
    private static readonly DateOnly To = new(2026, 6, 30);

    private static async Task<Invoice> NewInvoiceAsync(AppDbContext db, int customerId, decimal net)
    {
        var invoice = new Invoice
        {
            InvoiceNumber = $"INV-{Guid.NewGuid():N}"[..16],
            CustomerId = customerId,
            InvoiceDate = new DateOnly(2026, 6, 10),
            Kind = "sale",
            Status = InvoiceStatus.Issued,
            Subtotal = net,
            VatAmount = 0m,
            Total = net,
            VatRatePct = 0m,
            FxRate = 1m,
            CurrencyCode = "EGP",
            DiscountKind = "none",
            CreatedAt = DateTime.UtcNow
        };
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync();
        return invoice;
    }

    // الاسم بيتحدد من التست، مش ثابت: القاعدة مشتركة على مستوى الـcollection، وتقرير المبيعات
    // بيجمّع بالاسم. اسم ثابت في تستين معناه إن إيراد الاتنين يتجمع في صف واحد والتست يفشل
    // بسبب التلوث مش بسبب الحساب.
    private static async Task<Item> NewItemAsync(AppDbContext db, decimal avgCost, string name)
    {
        var item = new Item
        {
            Sku = $"SKU-{Guid.NewGuid():N}"[..16],
            Name = name,
            AvgCost = avgCost,
            CreatedAt = DateTime.UtcNow
        };
        db.Items.Add(item);
        await db.SaveChangesAsync();
        return item;
    }

    private static async Task AddLineAsync(AppDbContext db, Invoice invoice, int? itemId, decimal qty, decimal net)
    {
        db.InvoiceLines.Add(new InvoiceLine
        {
            InvoiceId = invoice.Id,
            LineNo = 1,
            ItemId = itemId,
            Description = "سطر اختبار",
            Qty = qty,
            UnitPrice = net / qty,
            Net = net,
            VatRatePct = 0m,
            Vat = 0m,
            Total = net
        });
        await db.SaveChangesAsync();
    }

    [SkippableFact]
    public async Task Item_without_recorded_cost_reports_unknown_margin_not_full_profit()
    {
        Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason ?? "SQL Server مش متاح");

        await using var db = _fixture.CreateContext();
        var customer = new Customer
        {
            Code = $"C-{Guid.NewGuid():N}"[..20], Name = "عميل تكلفة", PaymentTermsDays = 30,
            CreatedAt = DateTime.UtcNow
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var unknown = await NewItemAsync(db, 0m, "صنف من غير تكلفة أ");
        var known = await NewItemAsync(db, 40m, "صنف بتكلفة أ");

        var invoice = await NewInvoiceAsync(db, customer.Id, 3000m);
        await AddLineAsync(db, invoice, unknown.Id, 10m, 1000m);  // ١٠٠٠ إيراد، تكلفة ٠
        await AddLineAsync(db, invoice, known.Id, 10m, 2000m);    // ٢٠٠٠ إيراد، تكلفة ٤٠٠
        // الفاتورة مرحّلت قيد تكلفة (#902) — الفراغ هنا في سطر واحد مش في الفاتورة كلها.
        invoice.CogsPosted = true;
        invoice.CogsAmount = 400m;
        await db.SaveChangesAsync();

        var sales = new SalesService(db,
            new JournalPostingService(db, new DocumentSequenceService(db), new SystemClock()),
            new DocumentSequenceService(db), new SettingsService(db),
            new AuditWriter(db, new CurrentUser(), new SystemClock()),
            new CurrentUser(), new SystemClock());

        var rows = await sales.SalesByItemAsync(From, To);

        var missing = rows.Single(r => r.Name == "صنف من غير تكلفة أ");
        missing.Revenue.Should().Be(1000m);
        missing.RevenueWithoutCost.Should().Be(1000m, "إيراد الصنف كله تكلفته مش مسجلة");
        missing.ProfitPct.Should().BeNull("التكلفة مش مسجلة ⇒ الهامش مجهول مش ١٠٠٪ — السطر كان بيقول ربح كامل على صنف تكلفته مش معروفة");

        var priced = rows.Single(r => r.Name == "صنف بتكلفة أ");
        priced.RevenueWithoutCost.Should().Be(0m, "تكلفته مسجلة — مفيش فراغ");
        priced.Cost.Should().Be(400m);
    }

    [SkippableFact]
    public async Task Customer_row_carries_the_unrecorded_revenue_too()
    {
        Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason ?? "SQL Server مش متاح");

        await using var db = _fixture.CreateContext();
        var customer = new Customer
        {
            Code = $"C-{Guid.NewGuid():N}"[..20], Name = "عميل فراغ ب", PaymentTermsDays = 30,
            CreatedAt = DateTime.UtcNow
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var unknown = await NewItemAsync(db, 0m, "صنف من غير تكلفة ب");
        var invoice = await NewInvoiceAsync(db, customer.Id, 5000m);
        await AddLineAsync(db, invoice, unknown.Id, 5m, 5000m);
        // سطر بدون صنف خالص: تكلفته مش مسجلة كمان، وكان بيختفي من حساب التكلفة.
        await AddLineAsync(db, invoice, null, 1m, 500m);

        var sales = new SalesService(db,
            new JournalPostingService(db, new DocumentSequenceService(db), new SystemClock()),
            new DocumentSequenceService(db), new SettingsService(db),
            new AuditWriter(db, new CurrentUser(), new SystemClock()),
            new CurrentUser(), new SystemClock());

        var rows = await sales.SalesByCustomerAsync(From, To);

        var row = rows.Single(r => r.Name == "عميل فراغ ب");
        row.Cost.Should().Be(0m);
        row.RevenueWithoutCost.Should().Be(5500m,
            "٥٠٠٠ صنف من غير تكلفة + ٥٠٠ سطر بدون صنف — الاتنين تكلفتهم مش مسجلة");
    }
}
