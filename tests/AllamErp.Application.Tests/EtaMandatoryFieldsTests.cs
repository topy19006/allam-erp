using System.Globalization;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Eta;
using FluentAssertions;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// كل حقل إجباري في مواصفة الفاتورة الإلكترونية المصرية (ETA Invoice v1.0): لو ناقص أو غلط، المستند
/// بيتوقف قبل الإرسال برسالة عربية بتسمّي الحقل — بدل ما يتبعت وتترفضه الضريبة بعد شوية برسالة إنجليزية.
///
/// المرجع الرسمي للحقول: https://sdk.invoicing.eta.gov.eg/documents/invoice-v1-0/
/// وقواعد الفحص:        https://sdk.invoicing.eta.gov.eg/document-validation-rules/
/// وأكواد الضرائب والوحدات: https://sdk.invoicing.eta.gov.eg/codes/tax-types/ ·
///                          https://sdk.invoicing.eta.gov.eg/codes/unit-types/
/// </summary>
public sealed class EtaMandatoryFieldsTests
{
    private const string Rin = "123456789";

    // ===== المستند السليم: الأساس اللي كل اختبار بيكسر فيه حقل واحد =====

    [Fact]
    public void A_complete_invoice_passes_with_no_problems()
    {
        var outcome = Build();

        outcome.Ok.Should().BeTrue(string.Join(" | ", outcome.Problems));
        outcome.Problems.Should().BeEmpty();
    }

    // ===== بيانات المُصدر =====

    [Fact]
    public void Issuer_tax_registration_number_is_mandatory()
    {
        var outcome = Build(setup: Setup() with { Rin = string.Empty });

        outcome.Ok.Should().BeFalse();
        outcome.Problems.Should().Contain(p => p.Contains("RIN"));
    }

    [Fact]
    public void Issuer_tax_registration_number_must_be_9_to_11_digits()
    {
        var outcome = Build(setup: Setup() with { Rin = "12345ABCD" });

        outcome.Ok.Should().BeFalse();
        outcome.Problems.Should().Contain(p => p.Contains("9 لـ 11"));
    }

    [Fact]
    public void Issuer_name_is_mandatory()
    {
        var outcome = Build(setup: Setup() with { IssuerName = "  " });

        outcome.Ok.Should().BeFalse();
        outcome.Problems.Should().Contain(p => p.Contains("اسم الشركة"));
    }

    [Fact]
    public void Taxpayer_activity_code_is_mandatory_and_four_digits()
    {
        var missing = Build(setup: Setup() with { ActivityCode = string.Empty });
        missing.Problems.Should().Contain(p => p.Contains("كود النشاط"));

        var shortCode = Build(setup: Setup() with { ActivityCode = "18" });
        shortCode.Problems.Should().Contain(p => p.Contains("4 أرقام"));
    }

    [Fact]
    public void Issuer_address_needs_governate_city_street_and_building_number()
    {
        var outcome = Build(setup: Setup() with { Street = string.Empty });

        outcome.Ok.Should().BeFalse();
        outcome.Problems.Should().Contain(p => p.Contains("عنوان المُصدر"));
    }

    // ===== بيانات المستند =====

    [Fact]
    public void Internal_id_is_mandatory()
    {
        var invoice = NewInvoice();
        invoice.InvoiceNumber = string.Empty;

        var outcome = Build(invoice: invoice);

        outcome.Ok.Should().BeFalse();
        outcome.Problems.Should().Contain(p => p.Contains("internalId"));
    }

    [Fact]
    public void An_invoice_without_lines_is_refused()
    {
        var outcome = Build(lines: new List<InvoiceLine>());

        outcome.Ok.Should().BeFalse();
        outcome.Problems.Should().Contain(p => p.Contains("بنود"));
    }

    [Fact]
    public void A_future_dated_invoice_is_refused_because_eta_rejects_it()
    {
        var invoice = NewInvoice();
        invoice.InvoiceDate = CairoTime.Today.AddDays(1);

        var outcome = Build(invoice: invoice);

        outcome.Ok.Should().BeFalse();
        outcome.Problems.Should().Contain(p => p.Contains("مستقبلي"));
    }

    [Fact]
    public void Issue_stamp_is_utc_and_never_in_the_future()
    {
        var outcome = Build();

        var stamp = outcome.Document!.DateTimeIssued;
        stamp.Should().EndWith("Z", "ETA بتطلب وقت الإصدار بتوقيت UTC");

        var parsed = DateTime.Parse(stamp, CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
        parsed.Should().BeOnOrBefore(DateTime.UtcNow.AddMinutes(1));
    }

    // ===== بيانات المستلم =====

    [Fact]
    public void A_company_receiver_needs_an_address()
    {
        var customer = NewCustomer();
        customer.Address = null;
        customer.DeliveryAddress = null;

        var outcome = Build(customer: customer);

        outcome.Ok.Should().BeFalse();
        outcome.Problems.Should().Contain(p => p.Contains("عنوان العميل"));
    }

    [Fact]
    public void Receiver_cannot_be_the_issuer()
    {
        var customer = NewCustomer();
        customer.TaxRegNo = Rin;

        var outcome = Build(customer: customer);

        outcome.Ok.Should().BeFalse();
        outcome.Problems.Should().Contain(p => p.Contains("نفس رقم المُصدر"));
    }

    // ===== بيانات السطر =====

    [Fact]
    public void Line_quantity_must_be_greater_than_zero()
    {
        var lines = NewLines();
        lines[0].Qty = 0m;

        var outcome = Build(lines: lines);

        outcome.Ok.Should().BeFalse();
        outcome.Problems.Should().Contain(p => p.Contains("الكمية"));
    }

    [Fact]
    public void Line_description_is_mandatory()
    {
        var lines = NewLines();
        lines[0].Description = null;
        var items = NewItems();
        items[10].Name = string.Empty;

        var outcome = new EtaDocumentBuilder().Build(new EtaBuildInput(NewInvoice(), NewCustomer(), lines, items,
            NewCodes(), Setup()));

        outcome.Ok.Should().BeFalse();
        outcome.Problems.Should().Contain(p => p.Contains("وصف البند"));
    }

    [Fact]
    public void Item_type_must_be_gs1_or_egs()
    {
        var codes = NewCodes();
        codes[10].ItemType = "XYZ";

        var outcome = Build(codes: codes);

        outcome.Ok.Should().BeFalse();
        outcome.Problems.Should().Contain(p => p.Contains("GS1 أو EGS"));
    }

    [Fact]
    public void Unit_type_must_come_from_the_eta_code_table()
    {
        var codes = NewCodes();
        codes[10].UnitType = "PCE";

        var outcome = Build(codes: codes);

        outcome.Ok.Should().BeFalse();
        outcome.Problems.Should().Contain(p => p.Contains("وحدات ETA"));
    }

    [Fact]
    public void A_tax_subtype_must_belong_to_its_tax_type()
    {
        var codes = NewCodes();
        // W001 نوع فرعي للخصم تحت حساب الضريبة (T4) — مش لضريبة القيمة المضافة (T1).
        codes[10].TaxSubType = "W001";

        var outcome = Build(codes: codes);

        outcome.Ok.Should().BeFalse();
        outcome.Problems.Should().Contain(p => p.Contains("مش تابع لنوع الضريبة"));
    }

    [Fact]
    public void Vat_amount_must_equal_the_net_total_times_the_rate()
    {
        var lines = NewLines();
        // 1000 صافي × 14% = 140 — الفاتورة فيها 100.
        lines[0].Vat = 100m;
        lines[0].Total = 1100m;

        var outcome = Build(lines: lines);

        outcome.Ok.Should().BeFalse();
        outcome.Problems.Should().Contain(p => p.Contains("الضريبة") && p.Contains("140"));
    }

    [Fact]
    public void Line_total_must_equal_the_net_total_plus_its_tax()
    {
        var lines = NewLines();
        lines[0].Total = 1000m;

        var outcome = Build(lines: lines);

        outcome.Ok.Should().BeFalse();
        outcome.Problems.Should().Contain(p => p.Contains("إجمالي السطر المسجل"));
    }

    // ===== العملة =====

    [Fact]
    public void A_foreign_currency_invoice_without_an_exchange_rate_is_refused()
    {
        var invoice = NewInvoice();
        invoice.CurrencyCode = "USD";
        invoice.FxRate = 0m;

        var outcome = Build(invoice: invoice);

        outcome.Ok.Should().BeFalse();
        outcome.Problems.Should().Contain(p => p.Contains("سعر الصرف"));
    }

    [Fact]
    public void A_foreign_currency_invoice_carries_the_sold_currency_and_the_exchange_rate()
    {
        var invoice = NewInvoice();
        invoice.CurrencyCode = "USD";
        invoice.FxRate = 50m;

        var outcome = Build(invoice: invoice);

        outcome.Ok.Should().BeTrue(string.Join(" | ", outcome.Problems));
        var line = outcome.Document!.InvoiceLines[0];
        line.UnitValue.CurrencySold.Should().Be("USD");
        line.UnitValue.AmountSold.Should().Be(100m, "سعر الوحدة بالعملة اللي اتباعت بيها");
        line.UnitValue.CurrencyExchangeRate.Should().Be(50m);
        line.UnitValue.AmountEgp.Should().Be(5000m);
        outcome.Document.TotalAmount.Should().Be(65550m, "إجمالي المستند لازم يكون بالجنيه");
    }

    [Fact]
    public void An_egp_invoice_does_not_send_amount_sold_or_exchange_rate()
    {
        var outcome = Build();

        var unit = outcome.Document!.InvoiceLines[0].UnitValue;
        unit.CurrencySold.Should().Be("EGP");
        unit.AmountSold.Should().BeNull("المواصفة بتمنع القيمة دي لما العملة جنيه");
        unit.CurrencyExchangeRate.Should().BeNull();
    }

    // ===== الأكواد والمعفاة =====

    [Fact]
    public void Codes_are_sent_in_their_official_spelling()
    {
        var codes = NewCodes();
        codes[10].UnitType = "ea";
        codes[10].TaxSubType = "v009";
        codes[10].ItemType = "egs";

        var outcome = Build(codes: codes);

        outcome.Ok.Should().BeTrue(string.Join(" | ", outcome.Problems));
        var line = outcome.Document!.InvoiceLines[0];
        line.UnitType.Should().Be("EA");
        line.ItemType.Should().Be("EGS");
        line.TaxableItems!.Single().SubType.Should().Be("V009");
    }

    [Fact]
    public void An_exempt_invoice_declares_the_exempt_subtype()
    {
        var invoice = NewInvoice();
        invoice.Kind = InvoiceKinds.Exempt;
        invoice.VatAmount = 0m;
        invoice.Total = 1150m;

        var lines = new List<InvoiceLine>
        {
            new() { LineNo = 1, ItemId = 10, Description = "تيشيرت مطبوع", Qty = 10m, UnitPrice = 100m, Net = 1000m, VatRatePct = 0m, Vat = 0m, Total = 1000m },
            new() { LineNo = 2, ItemId = 11, Description = "فيلم سلك", Qty = 2m, UnitPrice = 50m, Net = 100m, VatRatePct = 0m, Vat = 0m, Total = 100m }
        };

        var outcome = Build(invoice: invoice, lines: lines, codes: new Dictionary<int, EtaItemCode>());

        outcome.Ok.Should().BeTrue(string.Join(" | ", outcome.Problems));
        var tax = outcome.Document!.InvoiceLines[0].TaxableItems!.Single();
        tax.SubType.Should().Be(EtaCodes.ExemptSubType, "المعفاة V003 — مش V004 اللي معناها «غير خاضعة»");
        tax.Rate.Should().Be(0m);
        tax.Amount.Should().Be(0m);
    }

    // ===== أدوات الاختبار =====

    private static EtaBuildOutcome Build(Invoice? invoice = null, Customer? customer = null,
        List<InvoiceLine>? lines = null, Dictionary<int, EtaItemCode>? codes = null, EtaSetup? setup = null)
    {
        invoice ??= NewInvoice();
        lines ??= NewLines();
        return new EtaDocumentBuilder().Build(new EtaBuildInput(invoice, customer ?? NewCustomer(), lines, NewItems(),
            codes ?? NewCodes(), setup ?? Setup()));
    }

    private static EtaSetup Setup() => EtaSetup.Empty with
    {
        Enabled = true,
        ClientId = "client",
        ClientSecret = "secret",
        CertificatePath = "cert.pfx",
        Rin = Rin,
        IssuerName = "علام تكستايل",
        ActivityCode = "1811",
        BranchId = "0",
        Governate = "الغربية",
        City = "طنطا",
        Street = "شارع الجيش",
        BuildingNumber = "12",
        DefaultItemType = EtaCodes.Egs,
        DefaultItemCode = "EG-0001",
        DefaultUnitType = "EA",
        ZeroVatSubType = "V004",
        NationalIdThreshold = 0m,
        ReceiverGovernate = "الغربية",
        ReceiverCity = "طنطا",
        ReceiverBuilding = "0"
    };

    private static Invoice NewInvoice() => new()
    {
        Id = 7,
        InvoiceNumber = "INV-2027-0001",
        CustomerId = 1,
        InvoiceDate = CairoTime.Today.AddDays(-1),
        Kind = InvoiceKinds.Tax,
        Status = InvoiceStatus.Issued,
        Subtotal = 1100m,
        AdditionAmount = 50m,
        AdditionNote = "شحن",
        VatRatePct = 14m,
        VatAmount = 161m,
        Total = 1311m,
        CurrencyCode = CurrencyCodes.Base,
        FxRate = 1m
    };

    private static List<InvoiceLine> NewLines() => new()
    {
        new()
        {
            LineNo = 1, ItemId = 10, Description = "تيشيرت مطبوع", Qty = 10m, UnitPrice = 100m,
            Net = 1000m, VatRatePct = 14m, Vat = 140m, Total = 1140m
        },
        new()
        {
            LineNo = 2, ItemId = 11, Description = "فيلم سلك", Qty = 2m, UnitPrice = 50m,
            Net = 100m, VatRatePct = 14m, Vat = 14m, Total = 114m
        }
    };

    private static Dictionary<int, Item> NewItems() => new()
    {
        [10] = new() { Id = 10, Sku = "TS-001", Name = "تيشيرت مطبوع" },
        [11] = new() { Id = 11, Sku = "FLM-002", Name = "فيلم سلك" }
    };

    private static Dictionary<int, EtaItemCode> NewCodes() => new()
    {
        [10] = new() { ItemId = 10, ItemType = EtaCodes.Egs, ItemCode = "EG-TS-001", UnitType = "EA", TaxSubType = "V009" },
        [11] = new() { ItemId = 11, ItemType = EtaCodes.Egs, ItemCode = "EG-FLM-002", UnitType = "EA", TaxSubType = "V009" }
    };

    private static Customer NewCustomer() => new()
    {
        Id = 1,
        Code = "C-1",
        Name = "شركة النور",
        TaxRegNo = "987654321",
        Address = "شارع الجمهورية"
    };
}
