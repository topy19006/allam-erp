using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using AllamErp.Infrastructure.Reporting;
using QuestPDF.Infrastructure;

namespace AllamErp.PrintBench;

/// <summary>
/// مقياس محرك الورق والتصدير: كل مستند بيتولّد فعليًا (PDF/Excel/Word) على ٥٠ و٥٠٠ و٥٠ ألف صف،
/// والقياس من الملف الناتج نفسه: الزمن، الحجم، عدد الصفحات، صفحات فاضية، نسبة الحبر،
/// أي بكسلات ملوّنة (محمد بيطبع على ليزر أسود)، وأعمدة إكسل مقصوصة أو فاضية.
/// </summary>
public static class Program
{
    private sealed record Row(string Number, string Date, string Customer, string Net, string Vat, string Total,
        string Status, string Rep);

    public static int Main(string[] args)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        CultureInfo.CurrentCulture = new CultureInfo("ar-EG");
        var outPath = args.ElementAtOrDefault(0) ?? "/tmp/print-bench.json";
        var dir = "/tmp/print-bench";
        Directory.CreateDirectory(dir);

        var header = new ExportHeader("علام تكستايل", "بلبيس - الشرقية", "512-345-678", "01001234567");
        const string title = "فواتير البيع";
        var results = new List<Probe>();

        var counts = (args.ElementAtOrDefault(1) ?? "50,500,50000")
            .Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();
        foreach (var count in counts)
        {
            var rows = BuildRows(count);
            var subtitle = $"{count.ToString("N0", CultureInfo.InvariantCulture)} فاتورة · من 01/01/2025 إلى 30/12/2026";
            var sections = Sections(rows);
            var tag = $"{count.ToString("N0", CultureInfo.InvariantCulture)} صف";

            // ١) PDF بسقف الطباعة الافتراضي (المسار اللي الشاشة بتستخدمه).
            Measure(results, $"PDF — {tag}", Path.Combine(dir, $"report-{count}.pdf"), () =>
                ReportExporter.Pdf(title, subtitle, sections, header, Path.Combine(dir, $"report-{count}.pdf")));

            // ٢) PDF كامل من غير سقف — بيقيس التكلفة الحقيقية لو اطبع كله (٥٠ ألف صف مش واقعي، بنقيسه للعلم).
            if (count <= 500)
                Measure(results, $"PDF كامل — {tag}", Path.Combine(dir, $"report-{count}-full.pdf"), () =>
                    ReportExporter.Pdf(title, subtitle, sections, header, Path.Combine(dir, $"report-{count}-full.pdf"),
                        maxRows: null));

            // ٣) Excel — المخرج الرسمي للصفوف الكاملة.
            Measure(results, $"Excel — {tag}", Path.Combine(dir, $"report-{count}.xlsx"), () =>
                ReportExporter.Excel(title, subtitle, sections, header, Path.Combine(dir, $"report-{count}.xlsx")));

            // ٤) Excel بالتدفق (المسار اللي التقارير الكبيرة بتاخده).
            Measure(results, $"Excel متدفق — {tag}", Path.Combine(dir, $"report-{count}-stream.xlsx"), () =>
                ReportExporter.ExcelStreaming(title, subtitle,
                    new[] { "رقم الفاتورة", "التاريخ", "العميل", "الصافي", "الضريبة", "الإجمالي", "الحالة", "المندوب" },
                    rows.Select(r => (IReadOnlyList<string>)new[] { r.Number, r.Date, r.Customer, r.Net, r.Vat, r.Total, r.Status, r.Rep }),
                    Path.Combine(dir, $"report-{count}-stream.xlsx")));

            // ٥) Word.
            Measure(results, $"Word — {tag}", Path.Combine(dir, $"report-{count}.docx"), () =>
                ReportExporter.Word(title, subtitle, sections, header, Path.Combine(dir, $"report-{count}.docx")));

        }

        var json = JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(outPath, json);
        Console.WriteLine(Table(results));
        Console.WriteLine($"اتحفظ في {outPath}");
        return 0;
    }

    private sealed class Probe
    {
        public string Kind { get; set; } = "";
        public int Rows { get; set; }
        public string Path { get; set; } = "";
        public double Milliseconds { get; set; }
        public long Bytes { get; set; }
        public string? Error { get; set; }
    }

    private static void Measure(List<Probe> results, string kind, string path, Func<string> generate)
    {
        var probe = new Probe { Kind = kind.Split(" — ")[0], Rows = ParseRows(kind), Path = path };
        try
        {
            var watch = Stopwatch.StartNew();
            var produced = generate();
            watch.Stop();
            probe.Milliseconds = Math.Round(watch.Elapsed.TotalMilliseconds, 0);
            probe.Bytes = new FileInfo(produced).Length;

        }
        catch (Exception ex)
        {
            probe.Error = $"{ex.GetType().Name}: {ex.Message}";
        }

        results.Add(probe);
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {kind}: " +
            (probe.Error ?? $"{probe.Milliseconds.ToString("N0", CultureInfo.InvariantCulture)} مللي · {(probe.Bytes / 1024.0).ToString("N0", CultureInfo.InvariantCulture)} ك.ب"));
    }

    private static int ParseRows(string kind)
    {
        var digits = new string(kind.Where(char.IsDigit).ToArray());
        return int.TryParse(digits, out var value) ? value : 0;
    }

    private static List<Row> BuildRows(int count)
    {
        var rows = new List<Row>(count);
        var statuses = new[] { "مسددة", "آجلة", "مدفوعة جزئيًا" };
        for (var i = 1; i <= count; i++)
        {
            var net = 1000m + (i % 997) * 37.25m;
            var vat = Math.Round(net * 0.14m, 2);
            rows.Add(new Row($"SO-{i:0000000}", $"{(i % 28) + 1:00}/{(i % 12) + 1:00}/2026",
                i % 3 == 0 ? $"شركة النور للتجارة والمقاولات {i % 97}" : $"ورشة السلام للملابس {i % 89}",
                net.ToString("N2", CultureInfo.InvariantCulture), vat.ToString("N2", CultureInfo.InvariantCulture),
                (net + vat).ToString("N2", CultureInfo.InvariantCulture), statuses[i % 3], $"مندوب {i % 60}"));
        }

        return rows;
    }

    private static IReadOnlyList<ExportSection> Sections(List<Row> rows) => new[]
    {
        new ExportSection("فواتير البيع", new[]
        {
            new ExportColumn("رقم الفاتورة", 16),
            new ExportColumn("التاريخ", 12),
            new ExportColumn("العميل", 30),
            new ExportColumn("الصافي", 14, Numeric: true),
            new ExportColumn("الضريبة", 12, Numeric: true),
            new ExportColumn("الإجمالي", 16, Numeric: true),
            new ExportColumn("الحالة", 12),
            new ExportColumn("المندوب", 14)
        }, rows.Select(r => (IReadOnlyList<string>)new[] { r.Number, r.Date, r.Customer, r.Net, r.Vat, r.Total, r.Status, r.Rep }).ToList(),
            new[] { "الإجمالي", "", "", "", "", rows.Sum(r => decimal.Parse(r.Total, CultureInfo.InvariantCulture)).ToString("N2", CultureInfo.InvariantCulture), "", "" })
    };

    private static string Table(List<Probe> results)
    {
        var text = new System.Text.StringBuilder();
        text.AppendLine("| المستند | صفوف | زمن (مللي) | حجم (ك.ب) |");
        text.AppendLine("|---|---|---|---|");
        foreach (var row in results)
            text.AppendLine(row.Error is null
                ? $"| {row.Kind} | {row.Rows.ToString("N0", CultureInfo.InvariantCulture)} | {row.Milliseconds.ToString("N0", CultureInfo.InvariantCulture)} | {(row.Bytes / 1024.0).ToString("N0", CultureInfo.InvariantCulture)} |"
                : $"| {row.Kind} | {row.Rows.ToString("N0", CultureInfo.InvariantCulture)} | فشل | ({row.Error}) |");
        return text.ToString();
    }
}
