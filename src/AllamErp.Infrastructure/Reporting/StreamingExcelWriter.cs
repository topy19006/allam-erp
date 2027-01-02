using AllamErp.Shared;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using System.Globalization;

namespace AllamErp.Infrastructure.Reporting;

/// <summary>
/// كتابة إكسل بالتدفق (بند ٧٩): الصفوف بتتكتب على القرص سطر بسطر بدل ما الملف كله يتخزن في الذاكرة.
/// مع ٥٠ ألف صف الطريقة القديمة كانت ممكن تقفل البرنامج، والطريقة دي بتخلّي الذاكرة ثابتة.
/// </summary>
public static class StreamingExcelWriter
{
    public static string Write(string path, string sheetName, IReadOnlyList<string> headers,
        IEnumerable<IReadOnlyList<string>> rows, int freezeHeaderRow = 1)
    {
        ArgumentNullException.ThrowIfNull(rows);

        using var document = SpreadsheetDocument.Create(path, SpreadsheetDocumentType.Workbook);

        var workbookPart = document.AddWorkbookPart();
        workbookPart.Workbook = new Workbook();

        var worksheetPart = workbookPart.AddNewPart<WorksheetPart>();
        var sheetData = new SheetData();

        // عرض الأعمدة: قبل كده كل الأعمدة كانت على العرض الافتراضي (١٣ حرف)، فأسماء العملاء
        // وأرقام الفواتير كانت بتتقص والأرقام الطويلة بتطلع ####. بناخد أول ٢٠٠ صف بس في
        // الذاكرة عشان نحسب العرض (نفس معادلة FitColumns في ReportExporter)، والباقي بيفضل متدفق.
        const int sampleRows = 200;
        var buffer = new List<IReadOnlyList<string>>(sampleRows);
        using var source = rows.GetEnumerator();
        while (buffer.Count < sampleRows && source.MoveNext()) buffer.Add(source.Current);
        var widths = ColumnWidths(headers, buffer);

        using (var writer = OpenXmlWriter.Create(worksheetPart))
        {
            writer.WriteStartElement(new Worksheet());
            WriteColumns(writer, widths);
            writer.WriteStartElement(new SheetData());

            // الهيدر
            writer.WriteStartElement(new Row());
            foreach (var header in headers)
                WriteCell(writer, header, bold: true);
            writer.WriteEndElement();

            void WriteRow(IReadOnlyList<string> row)
            {
                writer.WriteStartElement(new Row());
                foreach (var value in row) WriteCell(writer, value, bold: false, allowNumber: true);
                writer.WriteEndElement();
            }

            foreach (var row in buffer) WriteRow(row);
            while (source.MoveNext()) WriteRow(source.Current);

            writer.WriteEndElement(); // SheetData
            writer.WriteEndElement(); // Worksheet
        }

        var sheets = workbookPart.Workbook.AppendChild(new Sheets());
        sheets.Append(new Sheet
        {
            Id = workbookPart.GetIdOfPart(worksheetPart),
            SheetId = 1,
            Name = SafeSheetName(sheetName)
        });

        workbookPart.Workbook.Save();
        return path;
    }

    /// <summary>
    /// تصدير تقرير كامل بالتدفق: عنوان كل قسم، سطره، صفوفه، وسطر فاضي بين الأقسام.
    /// التقارير اللي بتعدي آلاف الصفوف بتتكتب كده بدل ClosedXML (اللي بيكلّف ١٣ ثانية على ١٥٥ ألف صف).
    /// </summary>
    public static string WriteSections(string path, string sheetName, string companyName, string subtitle,
        IReadOnlyList<(string Title, IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<string>> Rows)> sections)
    {
        using var document = SpreadsheetDocument.Create(path, SpreadsheetDocumentType.Workbook);
        var workbookPart = document.AddWorkbookPart();
        workbookPart.Workbook = new Workbook();
        var worksheetPart = workbookPart.AddNewPart<WorksheetPart>();

        // عرض الطباعة: A4، والجداول العريضة landscape، والهيدر بيتكرر على كل صفحة.
        var columns = Math.Max(2, sections.Select(x => x.Columns.Count).DefaultIfEmpty(2).Max());
        var footer = new HeaderFooter
        {
            OddFooter = new OddFooter(
                "&L&P / &N&R" + "طُبع " + DateTime.Now.ToString("dd/MM/yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture))
        };

        using (var writer = OpenXmlWriter.Create(worksheetPart))
        {
            writer.WriteStartElement(new Worksheet());
            // fitToPage لازم يتكتب قبل SheetData في ترتيب المخطط.
            writer.WriteElement(new SheetProperties { PageSetupProperties = new PageSetupProperties { FitToPage = true } });
            // عرض الأعمدة قبل الصفوف: من غيرها كل الأعمدة بترجع للعرض الافتراضي ١٣ حرف،
            // وأسماء العملاء وأرقام الفواتير بتتقص والأرقام الطويلة بتطلع ####.
            WriteColumns(writer, SectionWidths(sections, columns));
            writer.WriteStartElement(new SheetData());

            writer.WriteStartElement(new Row());
            WriteCell(writer, companyName, bold: true);
            writer.WriteEndElement();
            writer.WriteStartElement(new Row());
            WriteCell(writer, subtitle, bold: false);
            writer.WriteEndElement();

            foreach (var section in sections)
            {
                writer.WriteStartElement(new Row());
                WriteCell(writer, section.Title, bold: true);
                writer.WriteEndElement();

                writer.WriteStartElement(new Row());
                foreach (var column in section.Columns) WriteCell(writer, column, bold: true);
                writer.WriteEndElement();

                foreach (var row in section.Rows)
                {
                    writer.WriteStartElement(new Row());
                    foreach (var value in row) WriteCell(writer, value, bold: false, allowNumber: true);
                    writer.WriteEndElement();
                }

                writer.WriteStartElement(new Row());
                writer.WriteEndElement();
            }

            writer.WriteEndElement(); // SheetData
            writer.WriteElement(new PageMargins { Top = 1.2, Bottom = 1.2, Left = 0.6, Right = 0.6, Header = 0.3, Footer = 0.3 });
            writer.WriteElement(new DocumentFormat.OpenXml.Spreadsheet.PageSetup
            {
                PaperSize = 9, // A4
                Orientation = columns >= 6 ? OrientationValues.Landscape : OrientationValues.Portrait,
                FitToWidth = 1,
                FitToHeight = 0
            });
            writer.WriteElement(footer);
            writer.WriteEndElement(); // Worksheet
        }

        var sheets = workbookPart.Workbook.AppendChild(new Sheets());
        sheets.Append(new Sheet { Id = workbookPart.GetIdOfPart(worksheetPart), SheetId = 1, Name = SafeSheetName(sheetName) });
        workbookPart.Workbook.Save();
        return path;
    }

    /// <summary>كتابة صفوف من أي مصدر (IEnumerable) — ده اللي بيمنع تحميل كل البيانات في الذاكرة.</summary>
    public static string WriteFrom<T>(string path, string sheetName, IReadOnlyList<string> headers,
        IEnumerable<T> items, Func<T, IReadOnlyList<string>> project)
    {
        ArgumentNullException.ThrowIfNull(project);
        return Write(path, sheetName, headers, items.Select(project));
    }

    /// <summary>عرض كل عمود من العنوان وأول صفوف: ١٢ حرف كحد أدنى، ٤٢ كأقصى (زي FitColumns).</summary>
    private static List<double> ColumnWidths(IReadOnlyList<string> headers,
        IReadOnlyList<IReadOnlyList<string>> sample)
    {
        var widths = new List<double>(headers.Count);
        for (var column = 0; column < headers.Count; column++)
        {
            var widest = 12.0;
            var header = headers[column] ?? string.Empty;
            if (header.Length > 0) widest = Math.Max(widest, Math.Min(42, header.Length * 1.2 + 2));
            foreach (var row in sample)
            {
                if (column >= row.Count) continue;
                var text = row[column];
                if (string.IsNullOrEmpty(text)) continue;
                widest = Math.Max(widest, Math.Min(42, text.Length * 1.2 + 2));
            }

            widths.Add(Math.Round(widest, 2));
        }

        return widths;
    }

    /// <summary>عرض أعمدة التقرير من عناوين الأقسام وأول ١٢٠ صف في كل قسم (١٢–٤٢ حرف).</summary>
    private static List<double> SectionWidths(
        IReadOnlyList<(string Title, IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<string>> Rows)> sections,
        int columns)
    {
        var widths = Enumerable.Repeat(12.0, Math.Max(1, columns)).ToList();
        foreach (var section in sections)
        {
            for (var c = 0; c < section.Columns.Count && c < widths.Count; c++)
            {
                var header = section.Columns[c] ?? string.Empty;
                if (header.Length > 0) widths[c] = Math.Max(widths[c], Math.Min(42, header.Length * 1.2 + 2));
            }

            foreach (var row in section.Rows.Take(120))
                for (var c = 0; c < row.Count && c < widths.Count; c++)
                {
                    var text = row[c];
                    if (string.IsNullOrEmpty(text)) continue;
                    widths[c] = Math.Max(widths[c], Math.Min(42, text.Length * 1.2 + 2));
                }
        }

        return widths.Select(width => Math.Round(width, 2)).ToList();
    }

    private static void WriteColumns(OpenXmlWriter writer, IReadOnlyList<double> widths)
    {
        if (widths.Count == 0) return;
        writer.WriteStartElement(new Columns());
        for (var i = 0; i < widths.Count; i++)
            writer.WriteElement(new Column
            {
                Min = (uint)(i + 1), Max = (uint)(i + 1), Width = widths[i], CustomWidth = true
            });
        writer.WriteEndElement();
    }

    /// <summary>
    /// خلية واحدة. اللي بيتحلل رقم بيتكتب رقم في إكسل مش نص — من غير كده SUM والفلترة
    /// والتنسيق كله بيتجاهل العمود، والمجموع بيطلع غلط من غير أي رسالة خطأ.
    /// </summary>
    private static void WriteCell(OpenXmlWriter writer, string? value, bool bold, bool allowNumber = false)
    {
        if (allowNumber && !bold && TryNumber(value, out var number))
        {
            writer.WriteStartElement(new Cell { DataType = CellValues.Number });
            writer.WriteElement(new CellValue(number.ToString(CultureInfo.InvariantCulture)));
            writer.WriteEndElement();
            return;
        }

        writer.WriteStartElement(new Cell { DataType = CellValues.InlineString });
        writer.WriteStartElement(new InlineString());
        if (bold)
        {
            writer.WriteStartElement(new Run());
            writer.WriteElement(new RunProperties(new Bold()));
            writer.WriteElement(new Text(AllamErp.Shared.ArabicInput.StripDirection(value)) { Space = SpaceProcessingModeValues.Preserve });
            writer.WriteEndElement();
        }
        else
        {
            writer.WriteElement(new Text(AllamErp.Shared.ArabicInput.StripDirection(value)) { Space = SpaceProcessingModeValues.Preserve });
        }

        writer.WriteEndElement(); // InlineString
        writer.WriteEndElement(); // Cell
    }

    /// <summary>
    /// نص → رقم بنفس قواعد الشاشة: أرقام عربية-هندية، فاصلة ألفية، والفاصلة العشرية العربية،
    /// والسالب بين قوسين. اللي مش رقم صريح بيفضل نص: «SO-2087»، «0012» (الصفر اللي في الأول
    /// معناه كود مش رقم)، والنسب «12.3%» بتفضل زي ما هي.
    /// </summary>
    private static bool TryNumber(string? value, out decimal number)
    {
        number = 0m;
        if (string.IsNullOrWhiteSpace(value)) return false;

        var text = ArabicInput.Normalize(value)
            .Replace("\u202A", string.Empty).Replace("\u202B", string.Empty)
            .Replace("\u202C", string.Empty).Replace("\u202D", string.Empty)
            .Replace("\u202E", string.Empty)
            .Replace("\u2066", string.Empty).Replace("\u2067", string.Empty)
            .Replace("\u2068", string.Empty).Replace("\u2069", string.Empty)
            .Trim();
        if (text.Length == 0) return false;

        // نسبة أو كلام: بتفضل نص
        if (text.Contains('%') || text.Contains('\u066A') || text.Any(char.IsLetter)) return false;

        text = text.Replace(" ", string.Empty);

        var negative = false;
        if (text.Length > 2 && text.StartsWith('(') && text.EndsWith(')'))
        {
            negative = true;
            text = text[1..^1].Trim();
        }

        // «0012» كود مش رقم: التحويل بيدوّب الصفر اللي في الأول
        var digits = text.TrimStart('-', '+').Replace(",", string.Empty);
        if (digits.Length > 1 && digits[0] == '0' && char.IsDigit(digits[1])) return false;

        if (!decimal.TryParse(text, NumberStyles.Number | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out number)) return false;

        if (negative) number = -Math.Abs(number);
        return true;
    }

    private static string SafeSheetName(string name)
    {
        var safe = new string(name.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_').ToArray()).Trim();
        if (string.IsNullOrWhiteSpace(safe)) safe = "Report";
        return safe.Length > 31 ? safe[..31] : safe;
    }
}
