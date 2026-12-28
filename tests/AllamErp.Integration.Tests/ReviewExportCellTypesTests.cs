using AllamErp.Infrastructure.Reporting;
using ClosedXML.Excel;
using FluentAssertions;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// مراجعة ٢٨ ديسمبر: تصدير الشاشة لازم يطلع أرقام حقيقية في Excel مش نص.
/// المبلغ والنسبة الاتنين بيتقاسوا من الملف نفسه (نوع الخلية)، عشان التقارير تتجمع وتتفرز.
/// </summary>
public sealed class ReviewExportCellTypesTests
{
    private static string Export()
    {
        var columns = new[]
        {
            new ExportColumn("البيان", 2.4f),
            new ExportColumn("النسبة", 1f, true),
            new ExportColumn("المبلغ", 1f, true),
        };
        var rows = new[]
        {
            new[] { "الخياطة", "-55.8%", "7,152.50" },
            new[] { "السلك سكرين", "(8.00%)", "(1,200.00)" },
            new[] { "سبليميشن", "كلام مش نسبة", "—" },
        };
        var summary = new[] { "الإجمالي", "-77.9%", "5,952.50" };

        return ReportExporter.Excel("اختبار أنواع الخلايا", "28/12/2026",
            new[] { new ExportSection("الأقسام", columns, rows, summary) }, ExportHeader.Default);
    }

    private static IXLCell? FindNumber(IXLWorksheet sheet, decimal expected)
    {
        foreach (var cell in sheet.CellsUsed())
        {
            if (cell.DataType != XLDataType.Number) continue;
            var value = (decimal)cell.GetDouble();
            if (Math.Abs(value - expected) < 0.0001m) return cell;
        }

        return null;
    }

    [Fact]
    public void المبلغ_بيتكتب_رقم_في_الإكسل()
    {
        using var workbook = new XLWorkbook(Export());
        var sheet = workbook.Worksheet(1);

        FindNumber(sheet, 7152.50m).Should().NotBeNull("المبلغ لازم يبقى خلية رقم مش نص");
        FindNumber(sheet, 5952.50m).Should().NotBeNull("إجمالي المبلغ كمان لازم يبقى رقم");
    }

    [Fact]
    public void النسبة_بتتكتب_رقم_بتنسيق_نسبة()
    {
        using var workbook = new XLWorkbook(Export());
        var sheet = workbook.Worksheet(1);

        var percent = FindNumber(sheet, -0.558m);
        percent.Should().NotBeNull("«-55.8%» لازم تتكتب -0.558");
        percent!.Style.NumberFormat.Format.Should().Be("0.0%");

        var total = FindNumber(sheet, -0.779m);
        total.Should().NotBeNull("إجمالي النسبة كمان لازم يبقى رقم");
        total!.Style.NumberFormat.Format.Should().Be("0.0%");

        var parenthesized = FindNumber(sheet, -0.08m);
        parenthesized.Should().NotBeNull("«(8.00%)» معناها سالب ٨٪");
        parenthesized!.Style.NumberFormat.Format.Should().Be("0.00%");
    }

    [Fact]
    public void النص_اللي_مش_نسبة_بيفضل_نص()
    {
        using var workbook = new XLWorkbook(Export());
        var sheet = workbook.Worksheet(1);

        var texts = sheet.CellsUsed().Where(c => c.DataType == XLDataType.Text)
            .Select(c => c.GetString()).ToList();
        texts.Should().Contain("كلام مش نسبة");
        texts.Should().Contain("—");
    }
}
