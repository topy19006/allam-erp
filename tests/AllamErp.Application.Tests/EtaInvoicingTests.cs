using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Eta;
using FluentAssertions;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// الفاتورة الإلكترونية المصرية: النسخة القانونية (canonical)، التوقيع CAdES-BES، وتحويل الفاتورة
/// لمستند ETA. المراجع الرسمية في تعليقات كل جزء من الكود (sdk.invoicing.eta.gov.eg).
/// </summary>
public sealed class EtaInvoicingTests
{
    [Fact]
    public void Canonical_string_follows_the_official_algorithm()
    {
        const string json =
            "{\"issuer\":{\"id\":\"123\"},\"invoiceLines\":[{\"a\":1},{\"a\":2}]," +
            "\"totalAmount\":1140.5000,\"signatures\":[{\"type\":\"I\",\"value\":\"xx\"}]}";

        var canonical = EtaCanonicalizer.Canonicalize(json);

        // أسماء كابيتال، كل قيمة بين تنصيص، اسم المصفوفة مكرر قبل كل عنصر، والرقم بنصه الخام،
        // وقسم signatures مش داخل الحساب.
        canonical.Should().Be(
            "\"ISSUER\"\"ID\"\"123\"" +
            "\"INVOICELINES\"\"INVOICELINES\"\"A\"\"1\"" +
            "\"INVOICELINES\"\"A\"\"2\"" +
            "\"TOTALAMOUNT\"\"1140.5000\"");
    }

    [Fact]
    public void Canonical_hash_is_stable_for_the_same_document()
    {
        const string json = "{\"netAmount\":100,\"invoiceLines\":[{\"quantity\":2}]}";
        EtaCanonicalizer.HashHex(json).Should().Be(EtaCanonicalizer.HashHex(json));
        EtaCanonicalizer.HashHex(json).Should().HaveLength(64);
    }

    [Fact]
    public void Signature_is_valid_cades_bes_and_carries_signing_certificate_v2()
    {
        using var certificate = CreateCertificate();
        const string canonical = "\"ISSUER\"\"ID\"\"123\"\"TOTALAMOUNT\"\"1140\"";

        var base64 = EtaSigner.Sign(canonical, certificate);

        var cms = new SignedCms();
        cms.Decode(Convert.FromBase64String(base64));
        cms.CheckSignature(verifySignatureOnly: true);

        cms.SignerInfos.Count.Should().Be(1);
        cms.SignerInfos[0].DigestAlgorithm.Value.Should().Be("2.16.840.1.101.3.4.2.1");
        cms.SignerInfos[0].SignedAttributes
            .Cast<CryptographicAttributeObject>()
            .Select(a => a.Oid.Value)
            .Should().Contain("1.2.840.113549.1.9.16.2.47")
            .And.Contain("1.2.840.113549.1.9.5");
    }

    [Fact]
    public void Expired_certificate_is_refused_before_signing()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=ALLAM EXPIRED", rsa, HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddYears(-2),
            DateTimeOffset.UtcNow.AddDays(-1));

        var act = () => EtaSigner.Sign("x", certificate);

        act.Should().Throw<EtaCertificateException>().WithMessage("*منتهية*");
    }

    [Fact]
    public void Builder_produces_totals_that_match_the_invoice()
    {
        var (invoice, lines, items) = SampleInvoice();
        var setup = ReadySetup();

        var outcome = new EtaDocumentBuilder().Build(new EtaBuildInput(invoice, Customer(tax: "987654321"),
            lines, items, Codes(items), setup));

        outcome.Ok.Should().BeTrue(string.Join(" | ", outcome.Problems));
        var document = outcome.Document!;

        document.DocumentType.Should().Be("i");
        document.DocumentTypeVersion.Should().Be("1.0");
        document.Issuer.Id.Should().Be("123456789");
        document.Receiver.Type.Should().Be("B");
        document.TotalSalesAmount.Should().Be(1150m);
        document.TotalDiscountAmount.Should().Be(0m);
        document.NetAmount.Should().Be(1150m);
        document.TaxTotals.Should().ContainSingle().Which.Amount.Should().Be(161m);
        document.TotalAmount.Should().Be(1311m);

        // بندان + بند الإضافات
        document.InvoiceLines.Should().HaveCount(3);
        var first = document.InvoiceLines[0];
        first.SalesTotal.Should().Be(1000m);
        first.NetTotal.Should().Be(1000m);
        first.Total.Should().Be(1140m);
        first.TaxableItems!.Single().Amount.Should().Be(140m);
        first.TaxableItems!.Single().Rate.Should().Be(14m);
        document.InvoiceLines[2].Description.Should().Be("شحن");
    }

    [Fact]
    public void Line_discount_and_invoice_discount_are_folded_into_the_line()
    {
        var (invoice, lines, items) = SampleInvoice();
        // خصم على السطر الأول ١٠٠: صافي ٩٠٠ وضريبة ١٢٦
        lines[0].Discount = 100m;
        lines[0].Net = 900m;
        lines[0].Vat = 126m;
        lines[0].Total = 1026m;
        invoice.Subtotal = 1000m;
        invoice.VatAmount = 147m;
        invoice.Total = 1197m;

        var outcome = new EtaDocumentBuilder().Build(new EtaBuildInput(invoice, Customer(tax: "987654321"),
            lines, items, Codes(items), ReadySetup()));

        outcome.Ok.Should().BeTrue(string.Join(" | ", outcome.Problems));
        var first = outcome.Document!.InvoiceLines[0];
        first.SalesTotal.Should().Be(1000m);
        first.Discount!.Amount.Should().Be(100m);
        first.NetTotal.Should().Be(900m);
        outcome.Document.TotalDiscountAmount.Should().Be(100m);
        outcome.Document.NetAmount.Should().Be(1050m);
    }

    [Fact]
    public void Missing_item_code_is_reported_with_the_item_name()
    {
        var (invoice, lines, items) = SampleInvoice();
        var setup = ReadySetup() with { DefaultItemCode = string.Empty };

        var outcome = new EtaDocumentBuilder().Build(new EtaBuildInput(invoice, Customer(tax: "987654321"),
            lines, items, new Dictionary<int, EtaItemCode>(), setup));

        outcome.Ok.Should().BeFalse();
        outcome.Problems.Should().Contain(p => p.Contains("مالوش كود ETA"));
        outcome.Problems.Should().Contain(p => p.Contains("تيشيرت مطبوع"));
    }

    [Fact]
    public void Person_without_national_id_is_blocked_above_the_threshold_only()
    {
        var (invoice, lines, items) = SampleInvoice();
        var person = Customer(tax: null);

        var strict = new EtaDocumentBuilder().Build(new EtaBuildInput(invoice, person, lines, items, Codes(items),
            ReadySetup() with { NationalIdThreshold = 0m }));
        strict.Ok.Should().BeFalse();
        strict.Problems.Should().Contain(p => p.Contains("رقم قومي"));

        var lenient = new EtaDocumentBuilder().Build(new EtaBuildInput(invoice, person, lines, items, Codes(items),
            ReadySetup() with { NationalIdThreshold = 50000m }));
        lenient.Ok.Should().BeTrue(string.Join(" | ", lenient.Problems));
        lenient.Document!.Receiver.Type.Should().Be("P");
        lenient.Document.Receiver.Id.Should().BeNull();
    }

    [Fact]
    public void An_unset_threshold_warns_but_does_not_block()
    {
        var (invoice, lines, items) = SampleInvoice();
        var person = Customer(tax: null);

        // «مش متسجل»: المنع هنا كان هيقفل كل بيع نقدي على رقم المستخدم مش عارفه،
        // فبنحذّر ونكمل — بس التحذير لازم يسمّي السبب عشان المستخدم يقرر.
        var notSet = new EtaDocumentBuilder().Build(new EtaBuildInput(invoice, person, lines, items, Codes(items),
            ReadySetup() with { NationalIdThreshold = null }));
        notSet.Ok.Should().BeTrue(string.Join(" | ", notSet.Problems));
        notSet.Problems.Should().NotContain(p => p.Contains("قومي"));
        notSet.Warnings.Should().Contain(p => p.Contains("رقم قومي"));

        // صفر مكتوب بإيد المستخدم معناه «إجباري على أي فاتورة» — منع، ومفيش تحذير.
        var zero = new EtaDocumentBuilder().Build(new EtaBuildInput(invoice, person, lines, items, Codes(items),
            ReadySetup() with { NationalIdThreshold = 0m }));
        zero.Ok.Should().BeFalse();
        zero.Problems.Should().Contain(p => p.Contains("رقم قومي"));
        zero.Warnings.Should().BeEmpty();
    }

    [Fact]
    public void Person_with_national_id_is_sent_as_person_with_that_id()    {
        var (invoice, lines, items) = SampleInvoice();
        var person = Customer(tax: "30101011234567");

        var outcome = new EtaDocumentBuilder().Build(new EtaBuildInput(invoice, person, lines, items, Codes(items),
            ReadySetup()));

        outcome.Ok.Should().BeTrue(string.Join(" | ", outcome.Problems));
        outcome.Document!.Receiver.Type.Should().Be("P");
        outcome.Document.Receiver.Id.Should().Be("30101011234567");
    }

    [Fact]
    public void Document_details_are_read_with_validation_reasons()
    {
        const string body = """
        {"uuid":"ABC","status":"Invalid","longId":"L1",
         "validationResults":{"status":"Invalid","validationSteps":[
            {"name":"Code Validator","status":"Invalid","error":{"code":"InvalidCode","message":"item code not found"}}]}}
        """;

        var parsed = EtaInvoicingService.ParseDetails(body);

        parsed.Should().NotBeNull();
        parsed!.Status.Should().Be(EtaDocumentStatus.Invalid);
        parsed.Detail.Should().Contain("Code Validator").And.Contain("item code not found");
        parsed.LongId.Should().Be("L1");
    }

    [Fact]
    public void Valid_document_is_mapped_to_valid()
    {
        var parsed = EtaInvoicingService.ParseDetails("""{"uuid":"A","status":"Valid"}""");
        parsed!.Status.Should().Be(EtaDocumentStatus.Valid);
        parsed.Detail.Should().BeNull();
    }

    [Fact]
    public void Setup_problems_list_every_missing_piece()
    {
        var problems = EtaSetup.Empty.Problems;
        problems.Should().Contain(p => p.Contains("مفعّلة"));
        problems.Should().Contain(p => p.Contains("Client ID"));
        problems.Should().Contain(p => p.Contains("eSeal"));
        problems.Should().Contain(p => p.Contains("RIN"));
    }

    // ===== أدوات الاختبار =====

    private static X509Certificate2 CreateCertificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=ALLAM PRINTING, O=ALLAM, C=EG", rsa, HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
    }

    private static EtaSetup ReadySetup() => EtaSetup.Empty with
    {
        Enabled = true,
        ClientId = "client",
        ClientSecret = "secret",
        CertificatePath = "cert.pfx",
        Rin = "123456789",
        IssuerName = "مطبعة علام",
        ActivityCode = "1811",
        Governate = "الشرقية",
        City = "بلبيس",
        Street = "شارع الجمهورية",
        BuildingNumber = "12",
        DefaultItemType = "EGS",
        DefaultItemCode = "EG-0001",
        DefaultUnitType = "EA",
        NationalIdThreshold = 0m
    };

    private static Customer Customer(string? tax) => new()
    {
        Id = 1,
        Code = "C-1",
        Name = "شركة النور",
        TaxRegNo = tax,
        Address = "شارع الجيش"
    };

    private static (Invoice Invoice, List<InvoiceLine> Lines, Dictionary<int, Item> Items) SampleInvoice()
    {
        var invoice = new Invoice
        {
            Id = 5,
            InvoiceNumber = "INV-2026-0005",
            CustomerId = 1,
            InvoiceDate = new DateOnly(2026, 12, 20),
            Status = InvoiceStatus.Issued,
            Subtotal = 1100m,
            AdditionAmount = 50m,
            AdditionNote = "شحن",
            VatAmount = 161m,
            Total = 1311m
        };

        var lines = new List<InvoiceLine>
        {
            new() { Id = 1, InvoiceId = 5, LineNo = 1, ItemId = 10, Description = "تيشيرت مطبوع", Qty = 10m, UnitPrice = 100m,
                Net = 1000m, VatRatePct = 14m, Vat = 140m, Total = 1140m },
            new() { Id = 2, InvoiceId = 5, LineNo = 2, ItemId = 11, Description = "فيلم سلك", Qty = 2m, UnitPrice = 50m,
                Net = 100m, VatRatePct = 14m, Vat = 14m, Total = 114m }
        };

        var items = new Dictionary<int, Item>
        {
            [10] = new() { Id = 10, Sku = "TS-001", Name = "تيشيرت مطبوع" },
            [11] = new() { Id = 11, Sku = "FLM-002", Name = "فيلم سلك" }
        };

        return (invoice, lines, items);
    }

    private static Dictionary<int, EtaItemCode> Codes(IReadOnlyDictionary<int, Item> items) =>
        items.Values.ToDictionary(i => i.Id, i => new EtaItemCode
        {
            ItemId = i.Id,
            ItemType = "EGS",
            ItemCode = "EG-" + i.Sku,
            UnitType = "EA",
            TaxSubType = "V009"
        });
}
