using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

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

        using (var writer = OpenXmlWriter.Create(worksheetPart))
        {
            writer.WriteStartElement(new Worksheet());
            writer.WriteStartElement(new SheetData());

            // الهيدر
            writer.WriteStartElement(new Row());
            foreach (var header in headers)
                WriteCell(writer, header, bold: true);
            writer.WriteEndElement();

            foreach (var row in rows)
            {
                writer.WriteStartElement(new Row());
                foreach (var value in row) WriteCell(writer, value, bold: false);
                writer.WriteEndElement();
            }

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

        using (var writer = OpenXmlWriter.Create(worksheetPart))
        {
            writer.WriteStartElement(new Worksheet());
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
                    foreach (var value in row) WriteCell(writer, value, bold: false);
                    writer.WriteEndElement();
                }

                writer.WriteStartElement(new Row());
                writer.WriteEndElement();
            }

            writer.WriteEndElement();
            writer.WriteEndElement();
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

    private static void WriteCell(OpenXmlWriter writer, string? value, bool bold)
    {
        writer.WriteStartElement(new Cell { DataType = CellValues.InlineString });
        writer.WriteStartElement(new InlineString());
        if (bold)
        {
            writer.WriteStartElement(new Run());
            writer.WriteElement(new RunProperties(new Bold()));
            writer.WriteElement(new Text(value ?? string.Empty) { Space = SpaceProcessingModeValues.Preserve });
            writer.WriteEndElement();
        }
        else
        {
            writer.WriteElement(new Text(value ?? string.Empty) { Space = SpaceProcessingModeValues.Preserve });
        }

        writer.WriteEndElement(); // InlineString
        writer.WriteEndElement(); // Cell
    }

    private static string SafeSheetName(string name)
    {
        var safe = new string(name.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_').ToArray()).Trim();
        if (string.IsNullOrWhiteSpace(safe)) safe = "Report";
        return safe.Length > 31 ? safe[..31] : safe;
    }
}
