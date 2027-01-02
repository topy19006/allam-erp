using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Eta;
using FluentAssertions;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// أساس الفاتورة الإلكترونية: إجماليات المستند لازم تطابق الفاتورة، وتفصيل الضريبة
/// على السطور (بالنوع الفرعي) لازم يساوي إجمالي الضريبة اللي في المستند.
/// </summary>
public class EtaDocumentTotalsTests
{
    private static EtaSetup Setup() => EtaSetup.Empty with
    {
        Rin = "123456789",
        IssuerName = "علام تكستايل",
        ActivityCode = "1811",
        BranchId = "0",
        Governate = "الغربية",
        City = "طنطا",
        Street = "شارع الجيش",
        BuildingNumber = "12",
        DefaultItemType = "EGS",
        DefaultItemCode = "PRD-0001",
        DefaultUnitType = "EA",
        ZeroVatSubType = "V004",
        NationalIdThreshold = 0m,
        ReceiverGovernate = "الغربية",
        ReceiverCity = "طنطا",
        ReceiverBuilding = "0"
    };

    private static Invoice InvoiceWith(decimal subtotal, decimal vat, decimal addition, decimal total) => new()
    {
        InvoiceNumber = "INV-0001",
        InvoiceDate = CairoTime.Today,
        Kind = InvoiceKinds.Tax,
        Status = InvoiceStatus.Issued,
        Subtotal = subtotal,
        AdditionAmount = addition,
        VatRatePct = 14m,
        VatAmount = vat,
        Total = total
    };

    [Fact]
    public void Totals_match_the_invoice_and_the_breakdown_matches_the_document()
    {
        var invoice = InvoiceWith(300m, 21m, 50m, 371m);
        var lines = new List<InvoiceLine>
        {
            new() { LineNo = 1, Description = "طباعة", Qty = 1m, UnitPrice = 100m, Net = 100m, VatRatePct = 14m, Vat = 14m, Total = 114m },
            new() { LineNo = 2, Description = "خدمة معفاة", Qty = 1m, UnitPrice = 200m, Net = 200m, VatRatePct = 0m, Vat = 0m, Total = 200m }
        };
        invoice.Lines = lines;

        var outcome = new EtaDocumentBuilder().Build(new EtaBuildInput(invoice,
            new Customer { Name = "شركة النور", TaxRegNo = "987654321", Address = "شارع الجيش" },
            lines, new Dictionary<int, Item>(), new Dictionary<int, EtaItemCode>(), Setup()));

        outcome.Problems.Should().BeEmpty();
        var document = outcome.Document!;

        document.TotalAmount.Should().Be(371m);
        document.NetAmount.Should().Be(350m);
        document.TaxTotals.Sum(t => t.Amount).Should().Be(21m);
        document.TaxTotals.Should().HaveCount(1);

        // التفصيل بيتجمّع من taxableItems على السطور: السطر ١٤٪ + الإضافة ١٤٪ = أساس ١٥٠ وضريبة ٢١.
        var breakdown = outcome.TaxBreakdown!;
        breakdown.Should().ContainSingle();
        breakdown.Single().SubType.Should().Be("V009");
        breakdown.Single().Rate.Should().Be(14m);
        breakdown.Single().Net.Should().Be(150m);
        breakdown.Sum(g => g.Tax).Should().Be(21m);
    }

    [Fact]
    public void The_addition_line_rate_comes_from_the_invoice_not_from_dividing_the_vat_amount()
    {
        var invoice = InvoiceWith(0m, 4.66m, 33.33m, 37.99m);
        var lines = new List<InvoiceLine>();
        invoice.Lines = lines;

        var outcome = new EtaDocumentBuilder().Build(new EtaBuildInput(invoice,
            new Customer { Name = "عميل نقدي" }, lines, new Dictionary<int, Item>(),
            new Dictionary<int, EtaItemCode>(), Setup()));

        var additionLine = outcome.Document!.InvoiceLines.Single(l => l.ItemCode == "PRD-0001");
        additionLine.TaxableItems!.Single().Rate.Should().Be(14m);
        additionLine.TaxableItems!.Single().Amount.Should().Be(4.66m);
        outcome.Document!.TotalAmount.Should().Be(37.99m);
    }
}
