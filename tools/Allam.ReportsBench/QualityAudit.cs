using System.Globalization;
using System.Text.RegularExpressions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Reporting;
using ClosedXML.Excel;

namespace AllamErp.ReportsBench;

/// <summary>
/// مراجعة جودة الورق والتصدير لكل تقرير في الفهرس: بيطلّع PDF وExcel من نفس الداتا،
/// وبيفحص الهيدر والفوتر والإجماليات وتنسيق الأرقام والأعمدة الفاضية وسطر سقف الطباعة.
/// </summary>
public static class QualityAudit
{
    public sealed record Defect(string Key, string Kind, string Detail);

    private static readonly Regex NumberCell = new(@"^-?[\d,]+(\.\d+)?(٪|%)?$", RegexOptions.Compiled);

    public static (List<Defect> Defects, List<string> Rows) Run(IReadOnlyList<(string Key, string Title, string Group, string Format, string Description, string ScreenKey)> catalog,
        Func<string, Task<IReadOnlyList<ExportSection>>> build, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var defects = new List<Defect>();
        var summaryRows = new List<string>();
        var header = new ExportHeader("علام تكستايل", "بلبيس - الشرقية", "123-456-789", "01000000000");

        foreach (var entry in catalog)
        {
            IReadOnlyList<ExportSection> sections;
            try
            {
                sections = build(entry.Key).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                defects.Add(new Defect(entry.Key, "بناء", ex.GetType().Name + ": " + ex.Message));
                continue;
            }

            var rows = sections.Sum(s => s.Rows.Count);
            var pdfPath = Path.Combine(outDir, entry.Key + ".pdf");
            var xlsxPath = Path.Combine(outDir, entry.Key + ".xlsx");

            try { ReportExporter.Pdf(entry.Title, "ديسمبر ٢٠٢٦", sections, header, pdfPath); }
            catch (Exception ex) { defects.Add(new Defect(entry.Key, "PDF", ex.GetType().Name + ": " + ex.Message)); }
            try { ReportExporter.Excel(entry.Title, "ديسمبر ٢٠٢٦", sections, header, xlsxPath); }
            catch (Exception ex) { defects.Add(new Defect(entry.Key, "Excel", ex.GetType().Name + ": " + ex.Message)); }

            var plan = PrintCeiling.Plan(sections);
            if (plan.IsCapped != rows > PrintCeiling.DefaultMaxRows)
                defects.Add(new Defect(entry.Key, "سقف الطباعة", $"صفوف {rows} وسقف {plan.IsCapped}"));

            foreach (var section in sections)
            {
                for (var c = 0; c < section.Columns.Count; c++)
                {
                    var column = section.Columns[c];
                    var cells = section.Rows.Select(r => c < r.Count ? r[c] ?? string.Empty : string.Empty).ToList();

                    if (cells.Count > 0 && cells.All(string.IsNullOrWhiteSpace))
                        defects.Add(new Defect(entry.Key, "عمود فاضي", $"«{column.Title}» في «{section.Title}»"));

                    if (column.Numeric)
                    {
                        // «—» و«مفيش صرف» بدائل مقصودة مش أرقام بايظة
                        var bad = cells.Count(v => !string.IsNullOrWhiteSpace(v) && v.Trim() != "—"
                            && v.Trim() != "مفيش صرف" && !NumberCell.IsMatch(v.Trim()));
                        if (bad > 0)
                            defects.Add(new Defect(entry.Key, "تنسيق رقم", $"«{column.Title}»: {bad} خلية مش رقم منسّق ({string.Join(" | ", cells.Where(v => !string.IsNullOrWhiteSpace(v) && !NumberCell.IsMatch(v.Trim())).Take(2))})"));

                        // الإجماليات: لو صف الملخص فيه رقم في نفس العمود لازم يساوي مجموع الصفوف
                        if (section.Summary.Count == section.Columns.Count && section.Summary.Count > 0
                            && TryNumber(section.Summary[c], out var total))
                        {
                            var sum = cells.Select(v => TryNumber(v, out var n) ? n : 0m).Sum();
                            if (Math.Abs(sum - total) > Math.Max(1m, Math.Abs(sum) * 0.01m))
                                defects.Add(new Defect(entry.Key, "إجمالي غلط", $"«{section.Title}»/«{column.Title}»: مجموع الصفوف {sum.ToString("N2", CultureInfo.InvariantCulture)} والإجمالي المطبوع {total.ToString("N2", CultureInfo.InvariantCulture)}"));
                        }
                    }
                }
            }

            // Excel: عرض الأعمدة والتنسيق وصف الإجماليات
            if (File.Exists(xlsxPath))
            {
                try
                {
                    using var workbook = new XLWorkbook(xlsxPath);
                    var sheet = workbook.Worksheets.First();
                    var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 0;
                    var lastCol = sheet.LastColumnUsed()?.ColumnNumber() ?? 0;
                    for (var c = 1; c <= lastCol; c++)
                    {
                        var width = sheet.Column(c).Width;
                        if (width <= 9)
                            defects.Add(new Defect(entry.Key, "عرض عمود ضيق", $"عمود {c}: {width:0.0}"));
                    }

                    // أسماء الأعمدة: كل عنوان في التقرير لازم يكون موجود في الشيت
                    var texts = new HashSet<string>(sheet.CellsUsed().Select(cell => cell.GetFormattedString().Trim()));
                    foreach (var section in sections)
                        foreach (var column in section.Columns)
                            if (!texts.Contains(column.Title.Trim()))
                                defects.Add(new Defect(entry.Key, "عنوان عمود ناقص", $"«{column.Title}» في «{section.Title}»"));

                    // صف الإجماليات: أول خلية في الملخص لازم تكون في الشيت
                    foreach (var section in sections)
                    {
                        var label = section.Summary.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
                        if (label is not null && !texts.Any(t => t.Contains(label.Trim())))
                            defects.Add(new Defect(entry.Key, "صف إجماليات ناقص", $"«{section.Title}»: {label}"));
                    }

                    // تنسيق الأرقام: أول خلية في كل عمود رقمي لازم يكون عليها فورمات
                    var headerRow = 0;
                    for (var r = 1; r <= Math.Min(lastRow, 12) && headerRow == 0; r++)
                    {
                        var first = sections.SelectMany(x => x.Columns).Select(x => x.Title.Trim()).FirstOrDefault();
                        if (first is not null && sheet.Cell(r, 1).GetFormattedString().Trim() == first) headerRow = r;
                    }

                    if (headerRow > 0)
                    {
                        var numericIndexes = sections.SelectMany(x => x.Columns)
                            .Select((column, index) => (column, index)).Where(x => x.column.Numeric)
                            .Select(x => x.index + 1).Distinct();
                        foreach (var c in numericIndexes.Where(c => c <= lastCol))
                        {
                            var formatted = false;
                            for (var r = headerRow + 1; r <= Math.Min(lastRow, headerRow + 20) && !formatted; r++)
                                formatted = !string.IsNullOrWhiteSpace(sheet.Cell(r, c).Style.NumberFormat.Format);
                            if (!formatted)
                                defects.Add(new Defect(entry.Key, "رقم بلا تنسيق", $"عمود {c}"));
                        }
                    }

                    if (sheet.SheetView.SplitRow == 0)
                        defects.Add(new Defect(entry.Key, "مفيش تجميد للهيدر", "FreezeRows"));
                }
                catch (Exception ex)
                {
                    defects.Add(new Defect(entry.Key, "Excel قراءة", ex.GetType().Name + ": " + ex.Message));
                }
            }

            var pages = File.Exists(pdfPath) ? Pages(pdfPath) : 0;
            summaryRows.Add($"{entry.Key,-19} | {rows,6} صف | {sections.Count,2} قسم | {pages,4} صفحة | {(File.Exists(xlsxPath) ? new FileInfo(xlsxPath).Length / 1024 : 0),5} KB");
        }

        return (defects, summaryRows);
    }

    private static bool TryNumber(string? text, out decimal value)
    {
        value = 0m;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var cleaned = text.Replace(",", "").Replace("%", "").Trim();
        return decimal.TryParse(cleaned, NumberStyles.Any, CultureInfo.InvariantCulture, out value);
    }

    private static int Pages(string path)
    {
        try
        {
            using var document = UglyToad.PdfPig.PdfDocument.Open(path);
            return document.NumberOfPages;
        }
        catch { return -1; }
    }
}
