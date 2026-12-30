using AllamErp.Infrastructure.Reporting;
using FluentAssertions;
using UglyToad.PdfPig;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// سقف الطباعة على ملفات حقيقية: PDF لتقرير ٣٠٠٠ صف لازم يطلع صفحات قليلة،
/// وExcel لنفس التقرير لازم ياخد كل الصفوف زي ما هو.
/// </summary>
public sealed class PrintCeilingPdfTests
{
    private static ExportSection Section(int rows) => new(
        "حركة المخزن",
        new[]
        {
            new ExportColumn("التاريخ", 1.2f),
            new ExportColumn("المستند", 1.4f),
            new ExportColumn("الصنف", 2.4f),
            new ExportColumn("الكمية", 1f, true),
            new ExportColumn("السعر", 1f, true),
            new ExportColumn("الإجمالي", 1.2f, true)
        },
        Enumerable.Range(1, rows)
            .Select(i => (IReadOnlyList<string>)new[]
            {
                "01/12/2026",
                $"INV-{i:000000}",
                $"تيشيرت قطن أبيض {i % 97}",
                (i % 40 + 1).ToString("N2"),
                (i % 130 + 5).ToString("N2"),
                (i * 3m).ToString("N2")
            })
            .ToList(),
        new[] { "الإجمالي", "", "", "", "", (rows * 3m).ToString("N2") });

    [Fact]
    public void PDF_مختصر_والExcel_كامل()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"allam-print-ceiling-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var fullPath = Path.Combine(directory, "full.pdf");
        var cappedPath = Path.Combine(directory, "capped.pdf");
        var xlsxPath = Path.Combine(directory, "all.xlsx");
        var sections = new[] { Section(3_000) };

        try
        {
            // قبل: PDF بكل الصفوف — ده اللي كان بيطلع مئات الصفحات.
            ReportExporter.Pdf("حركة المخزن", "ديسمبر ٢٠٢٦", sections, ExportHeader.Default, fullPath, maxRows: null);
            // بعد: سقف الطباعة الافتراضي.
            ReportExporter.Pdf("حركة المخزن", "ديسمبر ٢٠٢٦", sections, ExportHeader.Default, cappedPath);
            ReportExporter.Excel("حركة المخزن", "ديسمبر ٢٠٢٦", sections, ExportHeader.Default, xlsxPath);

            using var full = PdfDocument.Open(fullPath);
            using var capped = PdfDocument.Open(cappedPath);

            full.NumberOfPages.Should().BeGreaterThan(50, "التقرير الكامل بيطلع صفحات كتير — ده سبب السقف");
            capped.NumberOfPages.Should().BeLessThan(full.NumberOfPages);
            capped.NumberOfPages.Should().BeLessThanOrEqualTo(40, "المختصر لازم يبقى قابل للطباعة");

            using var workbook = new ClosedXML.Excel.XLWorkbook(xlsxPath);
            var lastRow = workbook.Worksheets.First().LastRowUsed()!.RowNumber();
            lastRow.Should().BeGreaterThan(3_000, "Excel بيفضل بياخد كل الصفوف");
        }
        finally
        {
            try { Directory.Delete(directory, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void التقدير_المطبوع_يطابق_عدد_صفحات_PDF_الفعلية()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"allam-print-estimate-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var fullPath = Path.Combine(directory, "full.pdf");
        var sections = new[] { Section(2_000) };

        try
        {
            // PDF كامل بكل الصفوف — ده اللي سطر التنبيه بيوصف عدد صفحاته.
            ReportExporter.Pdf("حركة المخزن", "ديسمبر ٢٠٢٦", sections, ExportHeader.Default, fullPath, maxRows: null);
            using var full = PdfDocument.Open(fullPath);

            var estimate = PrintCeiling.Plan(sections, int.MaxValue).EstimatedPages;

            estimate.Should().BeInRange(full.NumberOfPages - 1, full.NumberOfPages + 1,
                "التقدير لازم يطابق الصفحات الفعلية ±١ — لو الخط أو الهامش اتغير، الاختبار ده هو اللي هيمسك الفرق");
        }
        finally
        {
            try { Directory.Delete(directory, true); } catch (IOException) { }
        }
    }
}
