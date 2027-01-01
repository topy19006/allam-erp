using System.IO;
using System.Text.RegularExpressions;
using AllamErp.Infrastructure.Reporting;
using ClosedXML.Excel;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// التصدير لإكسل: الرقم لازم يوصل رقم مش نص.
///
/// السبب: المحاسب بيفتح الملف ويضغط SUM. لو الخلية نص، إكسل بيتجاهلها والمجموع بيطلع
/// غلط من غير أي رسالة — والغلط مش بيبان. والعمود اللي فيه أرقام ونصوص مع بعض أسوأ
/// من عمود نص كله، لأن الشكل بيبان سليم.
/// </summary>
public sealed class ExportNumberTests
{
    private static readonly ExportColumn Reference = new("المرجع", 1f);
    private static readonly ExportColumn Money = new("المبلغ", 1.2f, Numeric: true);

    private static string TempFile() => Path.Combine(Path.GetTempPath(), $"export-{Guid.NewGuid():N}.xlsx");

    /// <summary>أول صف بيانات: أول صف فيه قيمة معروفة في العمود الأول.</summary>
    private static int DataStart(IXLWorksheet sheet, string marker)
    {
        foreach (var cell in sheet.Column(1).CellsUsed())
            if (cell.GetString() == marker) return cell.Address.RowNumber;

        throw new InvalidOperationException($"الصف «{marker}» مش موجود في الملف");
    }

    [Fact]
    public void Negative_money_and_positive_money_are_both_numbers_and_their_sum_is_zero()
    {
        var section = new ExportSection("ميزان", new[] { Reference, Money },
            new[] { new[] { "صف", "(1,234.50)" }, new[] { "صف", "1,234.50" } },
            Array.Empty<string>());

        var path = ReportExporter.Excel("تست الأرقام", "تست", new[] { section }, ExportHeader.Default, TempFile());

        using var book = new XLWorkbook(path);
        var sheet = book.Worksheet(1);
        var first = DataStart(sheet, "صف");

        sheet.Cell(first, 2).DataType.Should().Be(XLDataType.Number, "السالب لازم يبقى رقم مش نص");
        sheet.Cell(first + 1, 2).DataType.Should().Be(XLDataType.Number, "الموجب لازم يبقى رقم");

        sheet.Cell(first, 2).GetDouble().Should().BeApproximately(-1234.50, 0.001);
        sheet.Cell(first + 1, 2).GetDouble().Should().BeApproximately(1234.50, 0.001);

        var sum = sheet.Cell(first, 2).GetDouble() + sheet.Cell(first + 1, 2).GetDouble();
        sum.Should().BeApproximately(0, 0.001, "مجموع السالب والموجب لازم يطلع صفر زي الشاشة");
    }

    [Fact]
    public void Arabic_separators_and_isolates_are_still_numbers()
    {
        // الشكل الحقيقي اللي الشاشة بتكتبه: عزل اتجاه (LRI…PDI) حوالين رقم بأرقام عربية-هندية.
        // المحلل لازم يشيل العزل بنفسه — مش يستنى حد ينضّف النص قبله.
        var section = new ExportSection("ميزان", new[] { Reference, Money },
            new[] { new[] { "صف", "\u2066\u0661\u066C\u0662\u0663\u0664\u066B\u0665\u0660\u2069" } },
            Array.Empty<string>());

        var path = ReportExporter.Excel("تست عربي", "تست", new[] { section }, ExportHeader.Default, TempFile());

        using var book = new XLWorkbook(path);
        var sheet = book.Worksheet(1);
        var row = DataStart(sheet, "صف");

        sheet.Cell(row, 2).DataType.Should().Be(XLDataType.Number);
        sheet.Cell(row, 2).GetDouble().Should().BeApproximately(1234.50, 0.001);
    }

    [Fact]
    public void Large_report_streams_numbers_not_text()
    {
        // فوق ٥٠٠٠ صف المسار بيتحول للتدفق — ده اللي كان بيكتب كل خلية نص.
        const int half = 2501;
        var rows = new List<IReadOnlyList<string>>(half * 2);
        for (var i = 0; i < half; i++) rows.Add(new[] { "صف", "(1,000.00)" });
        for (var i = 0; i < half; i++) rows.Add(new[] { "صف", "1,000.00" });

        var section = new ExportSection("تقرير كبير", new[] { Reference, Money }, rows, Array.Empty<string>());

        var path = ReportExporter.Excel("تقرير كبير", "تست", new[] { section }, ExportHeader.Default, TempFile());

        using var book = new XLWorkbook(path);
        var sheet = book.Worksheet(1);
        var first = DataStart(sheet, "صف");
        var last = sheet.LastRowUsed()!.RowNumber();

        var total = 0d;
        for (var row = first; row <= last; row++)
        {
            var cell = sheet.Cell(row, 2);
            if (cell.IsEmpty()) continue;
            cell.DataType.Should().Be(XLDataType.Number, $"الصف {row} في المسار المتدفق لازم يبقى رقم");
            total += cell.GetDouble();
        }

        total.Should().BeApproximately(0, 0.001);
    }

    [Fact]
    public void Codes_and_percent_text_stay_text()
    {
        var text = new ExportColumn("المرجع", 1f);
        var section = new ExportSection("فواتير", new[] { text, text },
            new[] { new[] { "SO-2087", "0012" }, new[] { "12.3%", "—" } },
            Array.Empty<string>());

        var path = ReportExporter.Excel("تست أكواد", "تست", new[] { section }, ExportHeader.Default, TempFile());

        using var book = new XLWorkbook(path);
        var sheet = book.Worksheet(1);
        var first = DataStart(sheet, "SO-2087");

        sheet.Cell(first, 1).GetString().Should().Be("SO-2087");
        sheet.Cell(first, 2).GetString().Should().Be("0012", "الصفر اللي في الأول معناه كود مش رقم");
        sheet.Cell(first + 1, 2).GetString().Should().Be("—");
    }

    /// <summary>
    /// العزل بيتشال للإكسل بس. الـPDF والـWord بيتقروا بالعين، فبياخدوا النص زي ما هو —
    /// من غير العزل بيرجع «%55.8-» و«05:25 28/12/2026» في المطبوع.
    /// </summary>
    [Fact]
    public void Screen_export_strips_isolation_for_excel_only()
    {
        var source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AllamErp.Wpf", "Services", "ScreenExporter.cs"));

        var excelStart = source.IndexOf("public static ScreenExportResult ExportExcel", StringComparison.Ordinal);
        var sharedStart = source.IndexOf("private static ScreenExportResult ExportShared", StringComparison.Ordinal);

        excelStart.Should().BeGreaterThan(0, "لازم نلاقي دالة تصدير الإكسل");
        sharedStart.Should().BeGreaterThan(excelStart, "والمسار المشترك بتاع PDF وWord بعدها");

        var calls = Regex.Matches(source, @"CleanRows\(rows\)");
        calls.Count.Should().Be(1, "التنظيف مكانه واحد بس: الإكسل");

        calls[0].Index.Should().BeGreaterThan(excelStart, "الإكسل بينزع العزل عشان الخلية تبقى رقم");
        calls[0].Index.Should().BeLessThan(sharedStart, "PDF وWord مابينزعوش — العزل مطلوب للعين");
    }

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AllamErp.sln"))) return directory.FullName;
            directory = directory.Parent;
        }

        throw new InvalidOperationException("مش لاقي جذر الريبو من " + AppContext.BaseDirectory);
    }
}
