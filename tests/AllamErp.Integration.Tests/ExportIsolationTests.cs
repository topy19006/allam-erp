using AllamErp.Infrastructure.Reporting;
using AllamErp.Infrastructure.Services;
using ClosedXML.Excel;
using FluentAssertions;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// العزل للشاشة بس. الملف اللي بيطلع للمستخدم (CSV/إكسل) لازم يطلع نص نضيف:
/// حروف العزل (U+202A/U+202C) جوه خلية بتخلي إكسل يشوف الرقم نص، وبتكسر البحث
/// والمقارنة جوه الملف، وبتفضل مخفية في الملف لما حد يفتحه في برنامج تاني.
///
/// ده حصل فعلًا: القيمة اللي بتتنسّق للعرض كانت بترجع بعزل، والتصدير بياخدها زي ما هي.
/// </summary>
public sealed class ExportIsolationTests
{
    private static readonly char[] Isolation = { '\u202A', '\u202B', '\u202C', '\u202D', '\u202E', '\u200E', '\u200F', '\u2066', '\u2067', '\u2068', '\u2069' };

    [Fact]
    public async Task Csv_cells_carry_no_isolation_characters()
    {
        var path = Path.Combine(Path.GetTempPath(), $"iso-{Guid.NewGuid():N}.csv");
        try
        {
            await CsvCodec.WriteAsync(path,
                new[] { "البيان", "المبلغ" },
                new[] { new[] { "\u202Aفاتورة ١٢\u202C", "\u202A(8,352.50)\u202C" } });

            var text = await File.ReadAllTextAsync(path);
            text.IndexOfAny(Isolation).Should().Be(-1, "ملف الـCSV بيتكتب من غير حروف عزل");
            text.Should().Contain("(8,352.50)");
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void Excel_cells_carry_no_isolation_characters_and_numbers_stay_numbers()
    {
        var path = Path.Combine(Path.GetTempPath(), $"iso-{Guid.NewGuid():N}.xlsx");
        try
        {
            // كل النص اللي بيتكتب في الملف: عنوان عمود فيه رقم، خلية تاريخ، خلية نص معزولة،
            // سطر ملخص، وهيدر الشركة بتليفونه ورقمه الضريبي.
            var section = new ExportSection(
                "مبالغ",
                new[] { new ExportColumn("التاريخ 2026", 1f), new ExportColumn("المبلغ", 1f, Numeric: true) },
                new IReadOnlyList<string>[]
                {
                    new[] { "\u202A10/01/2026\u202C", "\u202A(8,352.50)\u202C" },
                    new[] { "\u202A20/01/2026\u202C", "12,500.00" }
                },
                new[] { "\u202A2\u202C فاتورة", "\u202A3,420.00\u202C" });

            var header = new ExportHeader("علام تكستايل", "بلبيس - الشرقية", "123-456-789", "01000000000");
            ReportExporter.Excel("تست العزل", "فرع بلبيس", new[] { section }, header, path);

            using var workbook = new XLWorkbook(path);
            var cells = workbook.Worksheets.SelectMany(sheet => sheet.CellsUsed()).ToList();

            foreach (var cell in cells)
            {
                cell.GetString().IndexOfAny(Isolation).Should().Be(-1,
                    $"خلية {cell.Address} في الملف لازم تكون من غير حروف عزل");
            }

            // الهيدر بيطلع بتليفون ورقم ضريبي من غير عزل — ده اللي كان بيتكتب «ت: ‪010…‬»
            cells.Select(c => c.GetString()).Should().Contain(t => t.Contains("01000000000") && t.Contains("123-456-789"));

            var numbers = cells.Where(c => c.DataType == XLDataType.Number).Select(c => c.GetDouble()).ToList();
            numbers.Should().Contain(-8352.50, "المبلغ بين قوسين بيتحول رقم سالب مش نص");
            numbers.Should().Contain(12500d);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
