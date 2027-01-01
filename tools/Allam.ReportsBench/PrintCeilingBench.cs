using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using AllamErp.Infrastructure.Reporting;

namespace AllamErp.ReportsBench;

/// <summary>
/// قياس سقف الطباعة على تقرير ٣٠ ألف صف: PDF بكل الصفوف (قبل) ضد PDF بسقف الطباعة (بعد)،
/// وبعده Excel بكل الصفوف. بيقيس الصفحات والحجم والوقت — من غير قاعدة بيانات.
/// الاستخدام: dotnet run --project tools/Allam.ReportsBench -- print30k /tmp/print30k.json
/// </summary>
public static class PrintCeilingBench
{
    public static int Run(string[] args)
    {
        var rows = args.Length > 1 && int.TryParse(args[1], out var parsed) ? parsed : 30_000;
        var outPath = args.Length > 2 ? args[2] : "/tmp/print30k.json";
        var directory = Path.Combine(Path.GetTempPath(), "print-ceiling-bench");
        Directory.CreateDirectory(directory);

        var section = BuildSection(rows);
        var sections = new[] { section };
        var header = new ExportHeader("علام تكستايل", "بلبيس - الشرقية", "123-456-789", "01000000000");

        var fullPath = Path.Combine(directory, "full.pdf");
        var cappedPath = Path.Combine(directory, "capped.pdf");
        var xlsxPath = Path.Combine(directory, "all.xlsx");

        // قبل: PDF بكل الصفوف — نفس اللي كان بيطلع ٩١٩ صفحة.
        var fullWatch = Stopwatch.StartNew();
        ReportExporter.Pdf("حركة المخزن", "٠١/١٢/٢٠٢٥ — ٣٠/١٢/٢٠٢٦", sections, header, fullPath, maxRows: null);
        fullWatch.Stop();
        var fullPages = Pages(fullPath);

        // بعد: سقف الطباعة الافتراضي — ملخص + أول صفوف + سطر «الباقي … استخدم Excel».
        var cappedWatch = Stopwatch.StartNew();
        ReportExporter.Pdf("حركة المخزن", "٠١/١٢/٢٠٢٥ — ٣٠/١٢/٢٠٢٦", sections, header, cappedPath);
        cappedWatch.Stop();
        var cappedPages = Pages(cappedPath);

        // Excel: كل الصفوف زي ما هو.
        var excelWatch = Stopwatch.StartNew();
        ReportExporter.Excel("حركة المخزن", "٠١/١٢/٢٠٢٥ — ٣٠/١٢/٢٠٢٦", sections, header, xlsxPath);
        excelWatch.Stop();
        var excelBytes = new FileInfo(xlsxPath).Length;
        int excelRows;
        using (var workbook = new ClosedXML.Excel.XLWorkbook(xlsxPath))
            excelRows = workbook.Worksheets.First().LastRowUsed()!.RowNumber();

        var result = new
        {
            rows,
            full = new { pages = fullPages, bytes = new FileInfo(fullPath).Length, ms = fullWatch.ElapsedMilliseconds },
            capped = new { pages = cappedPages, bytes = new FileInfo(cappedPath).Length, ms = cappedWatch.ElapsedMilliseconds },
            excel = new { rows = excelRows, bytes = excelBytes, ms = excelWatch.ElapsedMilliseconds }
        };

        File.WriteAllText(outPath, JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));

        Console.WriteLine($"rows={rows.ToString("N0", CultureInfo.InvariantCulture)}");
        Console.WriteLine($"PDF قبل  (كل الصفوف)  : {fullPages} صفحة · {(result.full.bytes / 1024).ToString("N0", CultureInfo.InvariantCulture)} KB · {result.full.ms.ToString("N0", CultureInfo.InvariantCulture)} ms");
        Console.WriteLine($"PDF بعد  (سقف الطباعة): {cappedPages} صفحة · {(result.capped.bytes / 1024).ToString("N0", CultureInfo.InvariantCulture)} KB · {result.capped.ms.ToString("N0", CultureInfo.InvariantCulture)} ms");
        Console.WriteLine($"Excel    (كل الصفوف)  : {excelRows.ToString("N0", CultureInfo.InvariantCulture)} صف · {(result.excel.bytes / 1024).ToString("N0", CultureInfo.InvariantCulture)} KB · {result.excel.ms.ToString("N0", CultureInfo.InvariantCulture)} ms");
        Console.WriteLine($"wrote {outPath}");
        return 0;
    }

    private static int Pages(string path)
    {
        using var document = UglyToad.PdfPig.PdfDocument.Open(path);
        return document.NumberOfPages;
    }

    private static ExportSection BuildSection(int rows)
    {
        var columns = new[]
        {
            new ExportColumn("التاريخ", 1.2f),
            new ExportColumn("المستند", 1.4f),
            new ExportColumn("الصنف", 2.6f),
            new ExportColumn("المخزن", 1.4f),
            new ExportColumn("الكمية", 1f, true),
            new ExportColumn("السعر", 1f, true),
            new ExportColumn("الإجمالي", 1.2f, true)
        };

        var items = new[] { "تيشيرت قطن أبيض", "قميص بولو أسود", "هودي رمادي", "بنطلون جينز", "جاكيت شتوي", "شاشة سلك ٤٣" };
        var stores = new[] { "المخزن الرئيسي", "مخزن السلك سكرين", "مخزن الخياطة" };
        var data = new List<IReadOnlyList<string>>(rows);
        var total = 0m;
        for (var i = 1; i <= rows; i++)
        {
            var qty = i % 40 + 1;
            var price = (i % 130 + 5) * 1.25m;
            total += qty * price;
            data.Add(new[]
            {
                new DateOnly(2026, 12, 1).AddDays(i % 360).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                $"INV-{i:000000}",
                items[i % items.Length],
                stores[i % stores.Length],
                qty.ToString("N2", CultureInfo.InvariantCulture),
                price.ToString("N2", CultureInfo.InvariantCulture),
                (qty * price).ToString("N2", CultureInfo.InvariantCulture)
            });
        }

        return new ExportSection("حركة المخزن", columns, data,
            new[] { "الإجمالي", "", "", "", "", "", total.ToString("N2", CultureInfo.InvariantCulture) });
    }
}
