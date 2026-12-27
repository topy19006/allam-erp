using System.IO.Compression;
using AllamErp.Infrastructure.Reporting;
using FluentAssertions;
using QuestPDF.Fluent;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// مراجعة ٢٧ ديسمبر: «خط الطباعة Noto Naskh في كل المخرجات المطبوعة».
/// المستندات دي كانت لسه على Arial (كشف الحساب والإيصال الحراري، مستندات الإنتاج والخياطة، وعرض السعر)
/// وكمان تصدير Word. الاختبار بيرندر كل نوع ويقرا الخط المضموم جوه الملف.
/// </summary>
public sealed class ReviewPrintFontCoverageTests
{
    private static readonly CompanyHeader Company = CompanyHeader.Default;

    private static string RenderPdf(string name, Action<string> write)
    {
        ArabicFonts.Prepare();
        var dir = Path.Combine(Path.GetTempPath(), "allam-font-coverage");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name + ".pdf");
        write(path);
        return path;
    }

    private static void AssertNotoEmbedded(string pdfPath, string label)
    {
        var raw = File.ReadAllText(pdfPath, System.Text.Encoding.Latin1);
        raw.Should().Contain("NotoNaskhArabic", $"{label}: الخط المضموم في الـPDF لازم يكون Noto Naskh");
        raw.Should().NotContain("Tajawal-Regular", $"{label}: Tajawal بيكسر لام-ألف");
    }

    [Fact]
    public void F1_كشف_حساب_الطرف_بيطلع_بخط_Noto()
    {
        var path = RenderPdf("party-statement", p => SalesDocuments.PartyStatement(new PartyStatementPrintModel(
            Company, "كشف حساب عميل", "مؤسسة النور", "C0001",
            new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 27), 1000m,
            new[]
            {
                new PartyStatementPrintRow(new DateOnly(2026, 12, 5), "INV-0001", "فاتورة طباعة", 500m, 0m, 1500m)
            },
            500m, 0m, 1500m)).GeneratePdf(p));

        AssertNotoEmbedded(path, "كشف حساب الطرف");
    }

    [Fact]
    public void F2_الإيصال_الحراري_بيطلع_بخط_Noto()
    {
        var path = RenderPdf("thermal-receipt", p => SalesDocuments.ThermalReceipt(new ThermalReceiptPrintModel(
            Company, "INV-0001", new DateOnly(2026, 12, 27), "عميل نقدي",
            new[] { new InvoicePrintLine(1, "تيشيرت مطبوع", 2m, 250m, 0m, 500m, 70m) },
            500m, 0m, 570m, 570m, 0m, null)).GeneratePdf(p));

        AssertNotoEmbedded(path, "الإيصال الحراري");
    }

    [Fact]
    public void F3_مستندات_الإنتاج_بتطلع_بخط_Noto()
    {
        var path = RenderPdf("production-note", p => ProductionPrints.DeliveryNote(new DeliveryNotePrintModel(
            Company, "DN-0001", new DateOnly(2026, 12, 27), "ORD-0001", "مؤسسة النور", "م. سيد",
            new[] { new DeliveryNotePrintLine("تيشيرت مطبوع", 10, "لون أبيض") }, 10, 10)).GeneratePdf(p));

        AssertNotoEmbedded(path, "إذن التسليم");
    }

    [Fact]
    public void F4_تصدير_Word_بيكتب_خط_Noto_جوه_الملف()
    {
        ArabicFonts.Prepare();
        var dir = Path.Combine(Path.GetTempPath(), "allam-font-coverage");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "report.docx");

        ReportExporter.Word("تقرير المبيعات", "الفترة 01/12/2026 — 27/12/2026",
            new[]
            {
                new ExportSection("المبيعات",
                    new[] { new ExportColumn("البيان", 2f), new ExportColumn("القيمة", 1f, Numeric: true) },
                    new[] { new[] { "إجمالي الفواتير", "5000.00" } },
                    new[] { "الإجمالي 5000.00" })
            },
            ExportHeader.Default, path);

        using var zip = ZipFile.OpenRead(path);
        var entry = zip.GetEntry("word/document.xml");
        entry.Should().NotBeNull();

        using var reader = new StreamReader(entry!.Open());
        var xml = reader.ReadToEnd();

        xml.Should().Contain("Noto Naskh Arabic", "تصدير Word لازم يطلب نفس خط المطبوعات");
        xml.Should().NotContain("Arial", "مفيش مستند مطبوع على Arial بعد التوحيد");
    }
}
