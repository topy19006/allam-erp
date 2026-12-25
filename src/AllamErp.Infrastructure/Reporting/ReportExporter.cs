using System.Globalization;
using System.IO.Compression;
using System.Text;
using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace AllamErp.Infrastructure.Reporting;

/// <summary>هيدر الشركة اللي بيتطبع في كل صيغة: الاسم والعنوان والرقم الضريبي والتليفون والشعار.</summary>
public sealed record ExportHeader(string Name, string Address, string? TaxNumber, string? Phone, string? LogoPath = null)
{
    public static ExportHeader Default => new("مطبعة علام", "بلبيس - الشرقية", null, null);
}

/// <summary>عمود في تقرير: العنوان، عرضه النسبي، وهل بيتحاذى لليسار لأنه رقم.</summary>
public sealed record ExportColumn(string Title, float Width, bool Numeric = false);

/// <summary>قسم في تقرير: جدول بعنوانه وملخصه.</summary>
public sealed record ExportSection(string Title, IReadOnlyList<ExportColumn> Columns,
    IReadOnlyList<IReadOnlyList<string>> Rows, IReadOnlyList<string> Summary)
{
    public static ExportSection Empty(string title) =>
        new(title, new[] { new ExportColumn("الحالة", 1f) }, new[] { new[] { "لا توجد بيانات في الفترة" } },
            Array.Empty<string>());
}

/// <summary>
/// تصدير موحد: نفس التقرير بيتطلع PDF أو Excel أو Word من نفس الشاشة،
/// وكلهم بنفس هيدر الشركة وشعارها لو موجود.
/// </summary>
public static class ReportExporter
{
    private static readonly CultureInfo Arabic = new("ar-EG");

    /// <summary>مجلد التصدير الافتراضي: مستندات المستخدم تحت AllamERP\exports.</summary>
    public static string ExportFolder
    {
        get
        {
            var root = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (string.IsNullOrWhiteSpace(root)) root = Path.GetTempPath();
            var folder = Path.Combine(root, "AllamERP", "exports");
            Directory.CreateDirectory(folder);
            return folder;
        }
    }

    public static string PathFor(string title, string extension)
    {
        var safe = new string(title.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c).ToArray()).Trim();
        if (safe.Length > 60) safe = safe[..60];
        return Path.Combine(ExportFolder, $"{safe}-{DateTime.Now:yyyyMMdd-HHmm}.{extension}");
    }

    private static void Prepare()
    {
        // نفس مصدر الخط بتاع باقي المطبوعات: Arial لو موجود، وإلا أول خط عربي متاح.
        _ = PdfDocuments.ArabicFont;
    }

    private static string? LogoPath(ExportHeader company) =>
        !string.IsNullOrWhiteSpace(company.LogoPath) && File.Exists(company.LogoPath) ? company.LogoPath : null;

    // ---------------- PDF ----------------

    public static string Pdf(string title, string subtitle, IReadOnlyList<ExportSection> sections,
        ExportHeader company, string? filePath = null, bool landscape = false)
    {
        Prepare();
        filePath ??= PathFor(title, "pdf");

        // بند ١٨٧: الجداول العريضة (أكتر من ٦ أعمدة) تتطبع أفقي، والخط بيصغر لوحده كل ما الأعمدة تزيد
        // عشان الجدول يدخل في الصفحة من غير ما الأعمدة تتقص.
        var widest = sections.Count == 0 ? 0 : sections.Max(section => section.Columns.Count);
        // العميل ممكن يطلب عرضي، وإلا القرار بيتاخد من عدد الأعمدة.
        var wide = landscape || widest > 6;
        var bodySize = widest >= 11 ? 7.5f : widest >= 9 ? 8f : 9f;

        Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(wide ? PageSizes.A4.Landscape() : PageSizes.A4);
                page.Margin(wide ? 18 : 24);
                page.DefaultTextStyle(style => style.FontFamily(PdfDocuments.ArabicFont).FontSize(bodySize));

                page.Header().Element(header => Header(header, company, title, subtitle));

                page.Content().PaddingVertical(8).Column(column =>
                {
                    column.Spacing(12);
                    foreach (var section in sections) AddSection(column, section, bodySize);
                });

                page.Footer().Row(row =>
                {
                    row.RelativeItem().Text($"طُبع {DateTime.Now.ToString("dd/MM/yyyy HH:mm", Arabic)}")
                        .FontSize(7).FontColor(Colors.Grey.Darken1);
                    row.ConstantItem(60).AlignLeft().Text(text =>
                    {
                        text.DefaultTextStyle(style => style.FontSize(7));
                        text.CurrentPageNumber();
                        text.Span(" / ");
                        text.TotalPages();
                    });
                });
            });
        }).GeneratePdf(filePath);

        return filePath;
    }

    private static void Header(IContainer container, ExportHeader company, string title, string subtitle)
    {
        container.Column(column =>
        {
            column.Item().Row(row =>
            {
                var logo = LogoPath(company);
                if (logo is not null)
                {
                    row.ConstantItem(46).Height(46).Image(logo).FitArea();
                    row.ConstantItem(8);
                }
                else
                {
                    row.ConstantItem(42).Height(42).Background(Colors.Green.Darken3).AlignCenter().AlignMiddle()
                        .Text("علام").FontColor(Colors.White).FontSize(11).SemiBold()
                        .DirectionFromRightToLeft();
                    row.ConstantItem(8);
                }

                row.RelativeItem().Column(info =>
                {
                    info.Item().Text(company.Name).FontSize(15).SemiBold().FontColor(Colors.Green.Darken3)
                        .DirectionFromRightToLeft();
                    info.Item().Text(company.Address).FontSize(8).FontColor(Colors.Grey.Darken2)
                        .DirectionFromRightToLeft();
                    if (!string.IsNullOrWhiteSpace(company.TaxNumber))
                        info.Item().Text($"الرقم الضريبي: {company.TaxNumber}").FontSize(8)
                            .DirectionFromRightToLeft();
                    if (!string.IsNullOrWhiteSpace(company.Phone))
                        info.Item().Text($"ت: {company.Phone}").FontSize(8).DirectionFromRightToLeft();
                });

                row.ConstantItem(180).Column(left =>
                {
                    left.Item().AlignLeft().Text(title).FontSize(12).Bold().DirectionFromRightToLeft();
                    if (!string.IsNullOrWhiteSpace(subtitle))
                        left.Item().AlignLeft().Text(subtitle).FontSize(8).FontColor(Colors.Grey.Darken2)
                            .DirectionFromRightToLeft();
                });
            });

            column.Item().PaddingTop(6).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
        });
    }

    private static void AddSection(ColumnDescriptor column, ExportSection section, float bodySize = 9f)
    {
        var cellSize = Math.Max(6.5f, bodySize - 1f);
        column.Item().Text(section.Title).FontSize(10).Bold().FontColor(Colors.Green.Darken3)
            .DirectionFromRightToLeft();

        if (section.Rows.Count == 0)
        {
            column.Item().Text("لا توجد بيانات في الفترة").FontSize(cellSize).FontColor(Colors.Grey.Darken1)
                .DirectionFromRightToLeft();
            return;
        }

        column.Item().Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                foreach (var col in section.Columns) columns.RelativeColumn(col.Width);
            });

            table.Header(header =>
            {
                foreach (var col in section.Columns)
                {
                    header.Cell().Background(Colors.Grey.Lighten3).Padding(3)
                        .Text(col.Title).FontSize(cellSize).SemiBold().DirectionFromRightToLeft();
                }
            });

            var index = 0;
            foreach (var row in section.Rows)
            {
                var background = index++ % 2 == 0 ? Colors.White : Colors.Grey.Lighten4;
                for (var i = 0; i < section.Columns.Count; i++)
                {
                    var value = i < row.Count ? row[i] : string.Empty;
                    var cell = table.Cell().Background(background).Padding(3);
                    var text = cell.Text(value).FontSize(cellSize);
                    text = section.Columns[i].Numeric
                        ? text.DirectionFromLeftToRight()
                        : text.DirectionFromRightToLeft();
                }
            }
        });

        if (section.Summary.Count > 0)
        {
            column.Item().Row(row =>
            {
                foreach (var line in section.Summary)
                {
                    row.RelativeItem().Background(Colors.Grey.Lighten4).Padding(4)
                        .Text(line).FontSize(cellSize).SemiBold().DirectionFromRightToLeft();
                }
            });
        }
    }

    // ---------------- Excel ----------------

    public static string Excel(string title, string subtitle, IReadOnlyList<ExportSection> sections,
        ExportHeader company, string? filePath = null)
    {
        filePath ??= PathFor(title, "xlsx");

        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add(SafeSheetName(title));
        sheet.RightToLeft = true;
        var width = Math.Max(2, sections.Select(s => s.Columns.Count).DefaultIfEmpty(2).Max());

        var row = 1;
        var logo = LogoPath(company);
        if (logo is not null)
        {
            try
            {
                sheet.AddPicture(logo).MoveTo(sheet.Cell(row, width)).Scale(0.35);
            }
            catch
            {
                // a broken image never blocks the export
            }
        }

        sheet.Cell(row, 1).Value = company.Name;
        sheet.Range(row, 1, row, Math.Max(1, width - 1)).Merge();
        sheet.Cell(row, 1).Style.Font.SetBold().Font.SetFontSize(14)
            .Font.SetFontColor(XLColor.FromHtml("#1B5E20"));
        row++;

        sheet.Cell(row, 1).Value = $"{company.Address}  ·  {title}";
        sheet.Range(row, 1, row, Math.Max(1, width - 1)).Merge();
        sheet.Cell(row, 1).Style.Font.SetFontSize(9);
        row++;

        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            sheet.Cell(row, 1).Value = subtitle;
            sheet.Range(row, 1, row, Math.Max(1, width - 1)).Merge();
            sheet.Cell(row, 1).Style.Font.SetFontSize(9).Font.SetItalic();
            row++;
        }

        row++;

        foreach (var section in sections)
        {
            sheet.Cell(row, 1).Value = section.Title;
            sheet.Range(row, 1, row, Math.Max(1, width)).Merge();
            sheet.Cell(row, 1).Style.Font.SetBold().Font.SetFontSize(11);
            row++;

            for (var i = 0; i < section.Columns.Count; i++)
            {
                var cell = sheet.Cell(row, i + 1);
                cell.Value = section.Columns[i].Title;
                cell.Style.Font.SetBold();
                cell.Style.Fill.SetBackgroundColor(XLColor.FromHtml("#ECEFF1"));
                cell.Style.Border.SetBottomBorder(XLBorderStyleValues.Thin);
            }

            row++;

            foreach (var dataRow in section.Rows)
            {
                for (var i = 0; i < section.Columns.Count; i++)
                {
                    var value = i < dataRow.Count ? dataRow[i] : string.Empty;
                    var cell = sheet.Cell(row, i + 1);
                    if (section.Columns[i].Numeric && TryParseNumber(value, out var number))
                    {
                        cell.Value = number;
                        cell.Style.NumberFormat.SetFormat("#,##0.00");
                    }
                    else
                    {
                        cell.Value = value;
                    }
                }

                row++;
            }

            if (section.Summary.Count > 0)
            {
                sheet.Cell(row, 1).Value = string.Join("   ·   ", section.Summary);
                sheet.Range(row, 1, row, Math.Max(1, width)).Merge();
                sheet.Cell(row, 1).Style.Font.SetBold();
                row++;
            }

            row++;
        }

        sheet.Columns(1, width).AdjustToContents(8, 40);
        sheet.SheetView.FreezeRows(4);
        workbook.SaveAs(filePath);
        return filePath;
    }

    /// <summary>
    /// الأرقام بتيجي من كود بيستخدم ثقافة الجهاز، فممكن تكون «١٬٢٣٤٫٥٦» (عربية-هندية).
    /// التحليل المباشر بيرجع false عليها، فبتتحول لخلية نص في إكسل والمحاسب مش يقدر يجمعها.
    /// بنحوّل الأرقام والفواصل العربية للاتينية الأول، وبعدين بنحلل.
    /// </summary>
    private static bool TryParseNumber(string value, out decimal number)
    {
        if (decimal.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out number))
            return true;

        var normalized = NormalizeDigits(value);
        return decimal.TryParse(normalized, NumberStyles.Any, CultureInfo.InvariantCulture, out number);
    }

    private static string NormalizeDigits(string value)
    {
        if (string.IsNullOrEmpty(value)) return value;
        var builder = new System.Text.StringBuilder(value.Length);
        foreach (var c in value)
        {
            builder.Append(c switch
            {
                >= '٠' and <= '٩' => (char)('0' + (c - '٠')),
                >= '۰' and <= '۹' => (char)('0' + (c - '۰')),
                '٫' => '.',
                '٬' or '،' => ',',
                _ => c,
            });
        }
        return builder.ToString();
    }

    private static string SafeSheetName(string title)
    {
        var name = new string(title.Where(c => "[]:*?/\\".IndexOf(c) < 0).ToArray());
        return name.Length > 28 ? name[..28] : string.IsNullOrWhiteSpace(name) ? "تقرير" : name;
    }

    // ---------------- Word ----------------

    /// <summary>مستند Word حقيقي (docx) بالعربي RTL — بيتكتب WordprocessingML مباشرة بدون مكتبة إضافية.</summary>
    /// <summary>
    /// تصدير إكسل بالتدفق للبيانات الكبيرة (بند ٧٩): الصفوف بتتكتب على القرص واحدة واحدة
    /// بدل بناء الملف كله في الذاكرة — ٥٠ ألف صف بتعدي من غير ما البرنامج يقفل.
    /// </summary>
    public static string ExcelStreaming(string title, string subtitle, IReadOnlyList<string> headers,
        IEnumerable<IReadOnlyList<string>> rows, string? filePath = null)
    {
        filePath ??= PathFor(title, "xlsx");
        var sheet = string.IsNullOrWhiteSpace(subtitle) ? title : $"{title} — {subtitle}";
        return StreamingExcelWriter.Write(filePath, sheet, headers, rows);
    }

    /// <summary>نفس التصدير المتدفق لكن من أي كائنات — المشروع بيحوّل الصف وقت الكتابة.</summary>
    public static string ExcelStreaming<T>(string title, string subtitle, IReadOnlyList<string> headers,
        IEnumerable<T> items, Func<T, IReadOnlyList<string>> project, string? filePath = null)
    {
        filePath ??= PathFor(title, "xlsx");
        var sheet = string.IsNullOrWhiteSpace(subtitle) ? title : $"{title} — {subtitle}";
        return StreamingExcelWriter.WriteFrom(filePath, sheet, headers, items, project);
    }

    public static string Word(string title, string subtitle, IReadOnlyList<ExportSection> sections,
        ExportHeader company, string? filePath = null)
    {
        filePath ??= PathFor(title, "docx");

        var body = new StringBuilder();
        body.Append(Paragraph(company.Name, 30, bold: true, color: "1B5E20"));
        body.Append(Paragraph(company.Address, 18));
        if (!string.IsNullOrWhiteSpace(company.TaxNumber))
            body.Append(Paragraph($"الرقم الضريبي: {company.TaxNumber}", 16));
        body.Append(Paragraph(title, 26, bold: true));
        if (!string.IsNullOrWhiteSpace(subtitle)) body.Append(Paragraph(subtitle, 18));
        body.Append(Paragraph($"طُبع {DateTime.Now.ToString("dd/MM/yyyy HH:mm", Arabic)}", 16));

        foreach (var section in sections)
        {
            body.Append(Paragraph(section.Title, 22, bold: true, color: "1B5E20", spaceBefore: 240));
            if (section.Rows.Count == 0)
            {
                body.Append(Paragraph("لا توجد بيانات في الفترة", 18));
                continue;
            }

            body.Append(Table(section));
            if (section.Summary.Count > 0)
                body.Append(Paragraph(string.Join("   ·   ", section.Summary), 18, bold: true));
        }

        WriteDocx(filePath, title, body.ToString());
        return filePath;
    }

    private static string Paragraph(string text, int halfPoints, bool bold = false, string? color = null,
        int spaceBefore = 0)
    {
        var run = new StringBuilder();
        run.Append("<w:r><w:rPr><w:rtl/>");
        run.Append("<w:rFonts w:ascii=\"Arial\" w:hAnsi=\"Arial\" w:cs=\"Arial\"/>");
        if (bold) run.Append("<w:b/><w:bCs/>");
        if (color is not null) run.Append($"<w:color w:val=\"{color}\"/>");
        run.Append($"<w:sz w:val=\"{halfPoints}\"/><w:szCs w:val=\"{halfPoints}\"/></w:rPr>");
        run.Append($"<w:t xml:space=\"preserve\">{Escape(text)}</w:t></w:r>");

        return $"<w:p><w:pPr><w:bidi/><w:jc w:val=\"right\"/>" +
               $"<w:spacing w:before=\"{spaceBefore}\" w:after=\"60\"/></w:pPr>{run}</w:p>";
    }

    private static string Table(ExportSection section)
    {
        var builder = new StringBuilder();
        builder.Append("<w:tbl><w:tblPr><w:bidiVisual/><w:tblW w:w=\"5000\" w:type=\"pct\"/>");
        builder.Append("<w:tblBorders>");
        foreach (var side in new[] { "top", "left", "bottom", "right", "insideH", "insideV" })
            builder.Append($"<w:{side} w:val=\"single\" w:sz=\"4\" w:color=\"BFC8C4\"/>");
        builder.Append("</w:tblBorders></w:tblPr><w:tblGrid>");
        foreach (var _ in section.Columns) builder.Append("<w:gridCol w:w=\"1500\"/>");
        builder.Append("</w:tblGrid>");

        builder.Append("<w:tr>");
        foreach (var column in section.Columns)
            builder.Append(Cell(column.Title, bold: true, shade: "ECEFF1"));
        builder.Append("</w:tr>");

        foreach (var row in section.Rows)
        {
            builder.Append("<w:tr>");
            for (var i = 0; i < section.Columns.Count; i++)
                builder.Append(Cell(i < row.Count ? row[i] : string.Empty));
            builder.Append("</w:tr>");
        }

        builder.Append("</w:tbl>");
        return builder.ToString();
    }

    private static string Cell(string text, bool bold = false, string? shade = null)
    {
        var builder = new StringBuilder();
        builder.Append("<w:tc><w:tcPr>");
        if (shade is not null) builder.Append($"<w:shd w:val=\"clear\" w:fill=\"{shade}\"/>");
        builder.Append("</w:tcPr><w:p><w:pPr><w:bidi/><w:jc w:val=\"right\"/></w:pPr>");
        builder.Append("<w:r><w:rPr><w:rtl/><w:rFonts w:ascii=\"Arial\" w:hAnsi=\"Arial\" w:cs=\"Arial\"/>");
        if (bold) builder.Append("<w:b/><w:bCs/>");
        builder.Append("<w:sz w:val=\"16\"/><w:szCs w:val=\"16\"/></w:rPr>");
        builder.Append($"<w:t xml:space=\"preserve\">{Escape(text)}</w:t></w:r></w:p></w:tc>");
        return builder.ToString();
    }

    private static string Escape(string text) => text
        .Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    private static void WriteDocx(string filePath, string title, string bodyXml)
    {
        var document = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                       "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\">" +
                       "<w:body>" + bodyXml +
                       "<w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/>" +
                       "<w:pgMar w:top=\"1134\" w:right=\"1134\" w:bottom=\"1134\" w:left=\"1134\"/>" +
                       "<w:bidi/></w:sectPr></w:body></w:document>";

        var contentTypes = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                           "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                           "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                           "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                           "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>" +
                           "<Override PartName=\"/docProps/core.xml\" ContentType=\"application/vnd.openxmlformats-package.core-properties+xml\"/>" +
                           "</Types>";

        var rels = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                   "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                   "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/>" +
                   "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties\" Target=\"docProps/core.xml\"/>" +
                   "</Relationships>";

        var core = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                   "<cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" " +
                   "xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:dcterms=\"http://purl.org/dc/terms/\" " +
                   "xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">" +
                   $"<dc:title>{Escape(title)}</dc:title><dc:creator>AllamERP</dc:creator>" +
                   $"<dcterms:created xsi:type=\"dcterms:W3CDTF\">{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}</dcterms:created>" +
                   "</cp:coreProperties>";

        using var stream = File.Create(filePath);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
        AddEntry(archive, "[Content_Types].xml", contentTypes);
        AddEntry(archive, "_rels/.rels", rels);
        AddEntry(archive, "docProps/core.xml", core);
        AddEntry(archive, "word/document.xml", document);
    }

    private static void AddEntry(ZipArchive archive, string name, string content)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }
}
