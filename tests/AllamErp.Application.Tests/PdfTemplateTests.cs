using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using AllamErp.Infrastructure.Reporting;
using FluentAssertions;
using Xunit;

namespace AllamErp.Application.Tests;

public class PdfTemplateTests
{
    private static readonly CompanyHeader Company = new("مطبعة علام", "بلبيس - الشرقية", "123-456-789", "01000000000");

    private static void AssertPdf(IDocument document)
    {
        var bytes = document.GeneratePdf();
        bytes.Length.Should().BeGreaterThan(1000);
        bytes[0].Should().Be(0x25);
        bytes[1].Should().Be(0x50);
        bytes[2].Should().Be(0x44);
        bytes[3].Should().Be(0x46);
    }

    [Fact]
    public void Invoice_template_produces_a_pdf()
    {
        AssertPdf(PdfDocuments.Invoice(new InvoicePrintModel(Company, "INV-2026-0001", new DateOnly(2026, 9, 1),
            "عميل تجريبي", null,
            new[]
            {
                new InvoicePrintLine(1, "طباعة سلك سكرين", 200m, 12.5m, 0m, 2500m, 350m),
                new InvoicePrintLine(2, "شحن", 1m, 100m, 0m, 100m, 14m)
            },
            2600m, 0m, 100m, 366.45m, 3066.45m, 1000m)));
    }

    [Fact]
    public void Receipt_template_produces_a_pdf() =>
        AssertPdf(PdfDocuments.Receipt(new ReceiptPrintModel(Company, "VCH-2026-0007", new DateOnly(2026, 9, 2),
            "عميل تجريبي", 1500m, 1400m, 100m, "دفعة مقدمة")));

    [Fact]
    public void Job_traveler_template_produces_a_pdf() =>
        AssertPdf(PdfDocuments.JobTraveler(new JobTravelerPrintModel(Company, "PJ-2026-0003", "تصميم",
            "عميل تجريبي", 500, 3, 3, "بلاستيزول", "صدر", new DateOnly(2026, 9, 1), null)));

    [Fact]
    public void Printing_job_card_produces_a_pdf() =>
        AssertPdf(PdfDocuments.PrintingJobCard(Company, new PrintingJobCardPrintModel(
            "PJ-2041", "ورشة النور للملابس", "شعار أمامي - ٣ ألوان", "قماش من العميل", "أمامي - صدر",
            "بلاستيزول", 110, "160°م", 1200, 860, 24, 3, 3, 17424m,
            new[]
            {
                new PrintingJobCardColorRow(1, "أبيض أرضية", "بلاستيزول أبيض", "SC-01", true, true, 65m, 6.2m,
                    7440m, "بيندر 70% · بست 20% · مخفف 8% · ريتاردر 2%"),
                new PrintingJobCardColorRow(2, "أحمر", "بلاستيزول أحمر", "SC-02", false, false, 48m, 4.1m,
                    4920m, "بيندر 72% · بست 18% · مخفف 8% · ريتاردر 2%")
            },
            new[] { new PrintingJobCardFabricRow("أبيض", 600, 432, 8) },
            new[] { new PrintingJobCardPositionRow("أمامي - صدر", "24.0 × 18.0 سم", "يبدأ 7 سم من الرقبة") })));

    [Fact]
    public void Worker_slip_template_produces_a_pdf() =>
        AssertPdf(PdfDocuments.WorkerSlip(new WorkerSlipPrintModel(Company, "عامل تجريبي",
            new DateOnly(2026, 9, 3), "PRD-2026-0002", "خياطة", 120, 2, 2.5m, 300m)));

    [Fact]
    public void Payroll_sheet_template_produces_a_pdf() =>
        AssertPdf(PdfDocuments.PayrollSheet(new PayrollSheetPrintModel(Company, "2026-09",
            new[] { new PayrollSheetLine("عامل تجريبي", 6000m, 200m, 300m, 150m, 6350m) }, 6350m)));

    [Fact]
    public void Payslip_template_produces_a_pdf() =>
        AssertPdf(PdfDocuments.Payslip(new PayslipPrintModel(Company, "2026-09", "عامل تجريبي", 6000m, 200m,
            50m, 300m, 0m, 0m, 6550m)));

    [Fact]
    public void Expense_voucher_template_produces_a_pdf() =>
        AssertPdf(PdfDocuments.ExpenseVoucher(new ExpenseVoucherPrintModel(Company, "EXP-2026-0011",
            new DateOnly(2026, 9, 4), "كهرباء الورشة", "تشغيل", 1200m, 0m, null)));

    [Fact]
    public void Financial_report_template_produces_a_pdf() =>
        AssertPdf(PdfDocuments.FinancialReport(new FinancialReportPrintModel(Company, "ميزان المراجعة",
            new DateOnly(2026, 1, 1), new DateOnly(2026, 9, 30),
            new[] { new FinancialReportRow("1110", "الخزينة", 15000m), new FinancialReportRow("4110", "إيرادات", -15000m) },
            0m)));
}
