using AllamErp.Shared;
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
    /// <summary>الترويسة اللي بتتطبع لما مفيش إعدادات شركة مقروءة (اختبارات أو أدوات بره البرنامج).</summary>
    private static readonly ExportHeader Fallback = new("علام تكستايل", "بلبيس - الشرقية", null, null);

    /// <summary>
    /// مصدر بيانات الشركة للترويسة. البرنامج بيركّبه من إعدادات الشركة نفسها اللي الفواتير
    /// بتقرا منها، والاختبارات بتستبدله. لما يرجّع null بنستخدم <see cref="Fallback"/>.
    /// </summary>
    public static Func<ExportHeader?>? Resolver { get; set; }

    public static ExportHeader Default => Resolver?.Invoke() ?? Fallback;

    /// <summary>
    /// بيبني الترويسة من إعدادات الشركة: الاسم والعنوان والرقم الضريبي والتليفون.
    /// الخانة اللي إعدادها فاضي بتفضل فاضية — مفيش رقم ضريبي أو تليفون مزيف على مستند رسمي.
    /// لو الإعدادات كلها فاضية بيرجّع null عشان اللي بينادي يستخدم الافتراضي.
    /// </summary>
    public static ExportHeader? FromSettings(Func<string, string?> read)
    {
        var name = Clean(read(SettingKeys.CompanyName));
        var address = Clean(read(SettingKeys.CompanyAddress));
        var tax = Clean(read(SettingKeys.CompanyTaxNo));
        var phone = Clean(read(SettingKeys.CompanyPhone));

        if (name is null && address is null && tax is null && phone is null) return null;

        return new ExportHeader(name ?? string.Empty, address ?? string.Empty, tax, phone);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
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
    /// <summary>اسم المستخدم اللي بيتكتب في الفوتر — البرنامج بيحطه بعد تسجيل الدخول.</summary>
    public static string CurrentUser { get; set; } = Environment.UserName;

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
        ExportHeader company, string? filePath = null, bool landscape = false,
        int? maxRows = PrintCeiling.DefaultMaxRows)
    {
        Prepare();
        filePath ??= PathFor(title, "pdf");

        // سقف الطباعة: تقرير بآلاف الصفوف بيطلع مئات صفحات — بنطبع ملخص كل قسم وأول صفوفه،
        // والصفوف الباقية سطرها بيقول «الباقي كذا صف — استخدم التصدير إلى Excel».
        // maxRows: null معناها PDF كامل بكل الصفوف (تقارير صغيرة أو طلب صريح).
        var plan = PrintCeiling.Plan(sections, maxRows ?? int.MaxValue, company);
        var printed = plan.PrintableSections;

        // بند ١٨٧: الجداول العريضة (أكتر من ٦ أعمدة) تتطبع أفقي، والخط بيصغر لوحده كل ما الأعمدة تزيد
        // عشان الجدول يدخل في الصفحة من غير ما الأعمدة تتقص.
        var widest = printed.Count == 0 ? 0 : printed.Max(section => section.Columns.Count);
        // العميل ممكن يطلب عرضي، وإلا القرار بيتاخد من عدد الأعمدة.
        var wide = landscape || PrintLayout.IsLandscape(widest);
        var bodySize = PrintLayout.BodyFontSize(widest);

        Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(wide ? PageSizes.A4.Landscape() : PageSizes.A4);
                page.Margin(wide ? PrintLayout.LandscapeMargin : PrintLayout.PortraitMargin);
                page.DefaultTextStyle(style => style.FontFamily(PdfDocuments.ArabicFont).FontSize(bodySize));

                page.Header().Element(header => Header(header, company, title, subtitle));

                page.Content().PaddingVertical(PrintLayout.ContentPadding).Column(column =>
                {
                    column.Spacing(PrintLayout.SectionSpacing);
                    if (plan.Notice is not null) column.Item().Element(box => Notice(box, plan.Notice));

                    for (var i = 0; i < printed.Count; i++)
                    {
                        var printedSection = plan.Sections[i];
                        var note = printedSection.IsTrimmed
                            ? PrintCeiling.SectionNoticeText(printedSection.KeptRows, printedSection.TotalRows)
                            : null;
                        AddSection(column, printedSection.Section, title, bodySize, note);
                    }
                });

                page.Footer().Row(row =>
                {
                    // التاريخ بيتكتب كـspan LTR لوحده جوه سطر RTL — لو اتكتب في نفس النص بيتلخبط ترتيبه.
                    // مستند عربي: سطر «طُبع …» يمين، وترقيم الصفحات شمال.
                    row.ConstantItem(60).AlignLeft().Text(text =>
                    {
                        text.DefaultTextStyle(style => style.FontSize(7));
                        text.CurrentPageNumber();
                        text.Span(" / ");
                        text.TotalPages();
                    });
                    row.RelativeItem().AlignRight().Text(text =>
                    {
                        text.DefaultTextStyle(style => style.FontSize(7).FontColor(Colors.Grey.Darken1));
                        // التاريخ جوّه عزل LTR (U+2066…U+2069) عشان ترتيبه ميتلخبطش جوه سطر عربي.
                        var stamp = $"طُبع \u2066{DateTime.Now.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)}\u2069 — {CurrentUser}";
                        text.Span(stamp).DirectionFromRightToLeft();
                    });
                });
            });
        }).GeneratePdf(filePath);

        return filePath;
    }

    /// <summary>
    /// ترويسة واحدة لكل الصيغ: بلوك الشركة فوق على اليمين، وتحته عنوان التقرير —
    /// مستند عربي بيبدأ من اليمين، ونفس الترتيب في PDF وExcel وWord.
    /// </summary>
    private static void Header(IContainer container, ExportHeader company, string title, string subtitle)
    {
        container.Column(column =>
        {
            column.Item().AlignRight().Text(company.Name).FontSize(PrintLayout.HeaderNameSize).Bold().FontColor(Colors.Black)
                .DirectionFromRightToLeft();
            column.Item().AlignRight().Text(company.Address).FontSize(PrintLayout.HeaderMetaSize).FontColor(Colors.Grey.Darken2)
                .DirectionFromRightToLeft();
            if (!string.IsNullOrWhiteSpace(company.TaxNumber))
                column.Item().AlignRight().Text($"الرقم الضريبي: {Ltr(company.TaxNumber)}").FontSize(PrintLayout.HeaderMetaSize)
                    .FontColor(Colors.Grey.Darken2).DirectionFromRightToLeft();
            if (!string.IsNullOrWhiteSpace(company.Phone))
                column.Item().AlignRight().Text($"ت: {Ltr(company.Phone)}").FontSize(PrintLayout.HeaderMetaSize)
                    .FontColor(Colors.Grey.Darken2).DirectionFromRightToLeft();

            column.Item().AlignRight().PaddingTop(5).Text(title).FontSize(PrintLayout.HeaderTitleSize).Bold().FontColor(Colors.Black)
                .DirectionFromRightToLeft();
            if (!string.IsNullOrWhiteSpace(subtitle))
                column.Item().AlignRight().Text(subtitle).FontSize(PrintLayout.HeaderMetaSize).FontColor(Colors.Grey.Darken2)
                    .DirectionFromRightToLeft();

            column.Item().PaddingTop(6).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
        });
    }

    /// <summary>
    /// عزل سلسلة لاتينية/رقمية (رقم ضريبي، تليفون، تاريخ) عشان ما تتقلبش في نص عربي:
    /// بدون العزل «512-345-678» بتطلع «678-345-512» على الفاتورة.
    /// </summary>
    private static string Ltr(string value) => "\u202A" + value + "\u202C";

    /// <summary>
    /// نص خارج لملف: من غير حروف عزل. العزل شغل الشاشة، وحروفه بتتحوّل نص في إكسل
    /// وبتكسر البحث والمقارنة جوه الملف.
    /// </summary>
    private static string Clean(string? value) => AllamErp.Shared.ArabicInput.StripDirection(value);

    private static void AddSection(ColumnDescriptor column, ExportSection section, string title, float bodySize = 9f,
        string? note = null)
    {
        var cellSize = PrintLayout.CellFontSize(bodySize);
        if (!string.Equals(section.Title?.Trim(), title.Trim(), StringComparison.Ordinal))
            column.Item().Text(section.Title).FontSize(11).Bold().FontColor(Colors.Black)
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
                // نفس ترتيب الخلايا (معكوس): أول عمود متعرّف بياخد أول خلية، فالخلايا اللي بتتضاف
                // بالعكس لازم تلاقي تعريفات بعرضها هي بالظبط، وإلا عرض كل عمود يروح لعمود تاني.
                foreach (var col in section.Columns.Reverse()) columns.RelativeColumn(col.Width);
            });

            table.Header(header =>
            {
                foreach (var col in section.Columns.Reverse())
                {
                    // رأس الجدول: نص عريض أسود + خط سفلي ١pt، من غير أي تعبئة.
                    header.Cell().BorderBottom(PrintLayout.HeaderCellBorder).BorderColor(Colors.Black).PaddingVertical(PrintLayout.HeaderCellPaddingVertical).PaddingHorizontal(4)
                        .Text(col.Title).FontSize(cellSize).Bold().FontColor(Colors.Black)
                        .DirectionFromRightToLeft();
                }
            });

            var index = 0;
            foreach (var row in section.Rows)
            {
                index++;
                for (var i = section.Columns.Count - 1; i >= 0; i--)
                {
                    var value = PdfSafe(i < row.Count ? row[i] : string.Empty);
                    // فصل الصفوف بخط رفيع رمادي فاتح بدل تظليل متبادل.
                    var cell = table.Cell().BorderBottom(PrintLayout.CellBorder).BorderColor(Colors.Grey.Lighten2)
                        .PaddingVertical(PrintLayout.CellPaddingVertical).PaddingHorizontal(4);
                    var text = cell.Text(value).FontSize(cellSize);
                    text = section.Columns[i].Numeric
                        ? text.DirectionFromLeftToRight()
                        : text.DirectionFromRightToLeft();
                }
            }

            // صف الإجماليات جوه نفس الجدول: كده مستحيل يتفصل لوحده على صفحة تانية.
            if (section.Summary.Count == section.Columns.Count && section.Summary.Count > 0)
            {
                for (var i = section.Columns.Count - 1; i >= 0; i--)
                {
                    var cell = table.Cell().BorderTop(1).BorderColor(Colors.Black)
                        .PaddingTop(4).PaddingBottom(3).PaddingHorizontal(4);
                    var text = cell.Text(PdfSafe(section.Summary[i]))
                        .FontSize(cellSize).Bold().FontColor(Colors.Black);
                    text = section.Columns[i].Numeric
                        ? text.DirectionFromLeftToRight()
                        : text.DirectionFromRightToLeft();
                }
            }
        });

        // ملخص مش متطابق مع عدد الأعمدة (تقارير قديمة): بيتطبع كسطر واحد زي الأول.
        if (section.Summary.Count > 0 && section.Summary.Count != section.Columns.Count)
        {
            column.Item().BorderTop(1).BorderColor(Colors.Black).PaddingTop(5).Row(row =>
            {
                foreach (var line in section.Summary.Where(x => !string.IsNullOrWhiteSpace(x)))
                {
                    row.RelativeItem()
                        .Text(line).FontSize(cellSize).Bold().FontColor(Colors.Black)
                        .DirectionFromRightToLeft();
                }
            });
        }

        // القسم اللي اتقصّ: سطر تحته بيقول كام صف اتطبع وكام فاضل والفلوس فين (Excel).
        if (!string.IsNullOrWhiteSpace(note))
        {
            column.Item().PaddingTop(2).Text(text =>
            {
                text.DefaultTextStyle(style => style.FontSize(Math.Max(7f, cellSize)).FontColor(Colors.Black));
                text.Span(note).DirectionFromRightToLeft();
            });
        }
    }

    /// <summary>
    /// صندوق التنبيه اللي فوق التقرير المختصر: أسود على أبيض بحدود بس (توفير حبر)،
    /// ونفس نص السطر اللي بيتطبع تحت كل جدول.
    /// </summary>
    private static void Notice(IContainer container, string text)
    {
        container.Border(PrintLayout.NoticeBorder).BorderColor(Colors.Black).Padding(PrintLayout.NoticePadding).Text(line =>
        {
            line.DefaultTextStyle(style => style.FontSize(PrintLayout.NoticeFontSize).Bold().FontColor(Colors.Black));
            line.Span(text).DirectionFromRightToLeft();
        });
    }

    /// <summary>
    /// رموز مش موجودة في خط الورق (Noto Naskh) بتوقّف توليد الـPDF كله — «لوحة المالك» كانت
    /// بترمي DocumentDrawingException على ▼. بنستبدلها ببدائل ASCII موجودة في أي خط.
    /// </summary>
    private static readonly (char From, string To)[] PdfGlyphFallbacks =
    {
        ('▲', "+"), ('▼', "-"), ('●', "*"), ('■', "*"), ('▪', "*"), ('→', "<-"), ('←', "->"),
        ('✓', "√"), ('✔', "√"), ('✗', "x"), ('★', "*"), ('◆', "*")
    };

    private static string PdfSafe(string? value)
    {
        if (string.IsNullOrEmpty(value)) return value ?? string.Empty;
        foreach (var (from, to) in PdfGlyphFallbacks)
            if (value.IndexOf(from) >= 0) value = value.Replace(from.ToString(), to);
        return value;
    }

    // ---------------- Excel ----------------

    /// <summary>أكتر من كده الصفوف بتتكتب بالتدفق بدل ClosedXML.</summary>
    private const int StreamingThreshold = 5000;

    public static string Excel(string title, string subtitle, IReadOnlyList<ExportSection> sections,
        ExportHeader company, string? filePath = null)
    {
        // Excel هو مخرج الصفوف الكاملة: مفيش سقف هنا خالص، عشان التقارير الكبيرة تتفتح كلها وتتفلتر.
        filePath ??= PathFor(title, "xlsx");

        // التقارير الكبيرة بتتكتب بالتدفق: ClosedXML بيكلّف ١٣ ثانية على ١٥٥ ألف صف،
        // والتدفق بيكتب نفس الصفوف على القرص سطر بسطر. التقارير الصغيرة بتفضل على ClosedXML
        // عشان التنسيق الكامل (عرض الأعمدة، الأرقام، الهيدر).
        var totalRows = sections.Sum(s => s.Rows.Count);
        if (totalRows > StreamingThreshold)
        {
            StreamingExcelWriter.WriteSections(filePath, title, company.Name,
                $"{title} — {subtitle}",
                sections.Select(s => (s.Title, (IReadOnlyList<string>)s.Columns.Select(c => c.Title).ToList(),
                    s.Rows)).ToList());
            return filePath;
        }

        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add(SafeSheetName(title));
        sheet.RightToLeft = true;
        var width = Math.Max(2, sections.Select(s => s.Columns.Count).DefaultIfEmpty(2).Max());

        var row = 1;
        var firstHeaderRow = 0;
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

        sheet.Cell(row, 1).Value = Clean(company.Name);
        sheet.Range(row, 1, row, Math.Max(1, width - 1)).Merge();
        sheet.Cell(row, 1).Style.Font.SetBold().Font.SetFontSize(16)
            .Font.SetFontColor(XLColor.Black);
        sheet.Cell(row, 1).Style.Alignment.SetVertical(XLAlignmentVerticalValues.Center);
        row++;

        var dataLine = company.Address;
        // الإكسل ملف بيانات مش مستند مطبوع: مفيش عزل هنا خالص. Ltr موجودة للـPDF بس.
        if (!string.IsNullOrWhiteSpace(company.Phone)) dataLine += $"  ·  ت: {company.Phone}";
        if (!string.IsNullOrWhiteSpace(company.TaxNumber)) dataLine += $"  ·  الرقم الضريبي: {company.TaxNumber}";
        sheet.Cell(row, 1).Value = Clean(dataLine);
        sheet.Range(row, 1, row, Math.Max(1, width - 1)).Merge();
        sheet.Cell(row, 1).Style.Font.SetFontSize(10).Font.SetFontColor(XLColor.FromHtml("#444444"));
        row++;

        // عنوان التقرير في سطر واضح تحت الترويسة، وبعده خط فاصل زي الـPDF.
        sheet.Cell(row, 1).Value = Clean(title);
        sheet.Range(row, 1, row, Math.Max(1, width - 1)).Merge();
        sheet.Cell(row, 1).Style.Font.SetBold().Font.SetFontSize(15);
        sheet.Cell(row, 1).Style.Alignment.SetVertical(XLAlignmentVerticalValues.Top);
        row++;

        sheet.Range(row - 1, 1, row - 1, Math.Max(1, width)).Style.Border
            .SetBottomBorder(XLBorderStyleValues.Medium);
        row++;

        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            sheet.Cell(row, 1).Value = Clean(subtitle);
            sheet.Range(row, 1, row, Math.Max(1, width - 1)).Merge();
            sheet.Cell(row, 1).Style.Font.SetFontSize(9).Font.SetItalic();
            row++;
        }

        row++;

        foreach (var section in sections)
        {
            if (!string.Equals(section.Title?.Trim(), title.Trim(), StringComparison.Ordinal))
            {
                sheet.Cell(row, 1).Value = Clean(section.Title);
                sheet.Range(row, 1, row, Math.Max(1, width)).Merge();
                sheet.Cell(row, 1).Style.Font.SetBold().Font.SetFontSize(11);
                row++;
            }

            var headerRow = row;
            if (firstHeaderRow == 0) firstHeaderRow = headerRow;
            for (var i = 0; i < section.Columns.Count; i++)
            {
                var cell = sheet.Cell(row, i + 1);
                cell.Value = Clean(section.Columns[i].Title);
                cell.Style.Font.SetBold().Font.SetFontColor(XLColor.Black).Font.SetFontSize(10);
                cell.Style.Alignment.SetHorizontal(section.Columns[i].Numeric
                    ? XLAlignmentHorizontalValues.Center : XLAlignmentHorizontalValues.Right);
                cell.Style.Alignment.SetVertical(XLAlignmentVerticalValues.Center);
                cell.Style.Border.SetBottomBorder(XLBorderStyleValues.Medium);
            }

            row++;

            foreach (var dataRow in section.Rows)
            {
                for (var i = 0; i < section.Columns.Count; i++)
                {
                    // العزل للشاشة بس: لو القيمة وصلت ملف وفيها U+202A/U+202C، إكسل بيعتبرها
                    // نص مش رقم، والبحث والمقارنة فيها بيفشلوا.
                    var value = Clean(i < dataRow.Count ? dataRow[i] : string.Empty);
                    var cell = sheet.Cell(row, i + 1);
                    if (section.Columns[i].Numeric && TryParsePercent(value, out var percentValue, out var percentFormat))
                    {
                        cell.Value = percentValue;
                        cell.Style.NumberFormat.SetFormat(percentFormat);
                        cell.Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);
                    }
                    else if (section.Columns[i].Numeric && TryParseNumber(value, out var number))
                    {
                        cell.Value = number;
                        cell.Style.NumberFormat.SetFormat("#,##0.00");
                        cell.Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);
                    }
                    else
                    {
                        cell.Value = value;
                        cell.Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);
                        // خلية «—» في عمود رقمي بتاخد نفس تنسيق العمود عشان العمود يبقى متساوي.
                        if (section.Columns[i].Numeric) cell.Style.NumberFormat.SetFormat("#,##0.00");
                    }

                    cell.Style.Border.SetBottomBorder(XLBorderStyleValues.Hair);
                    cell.Style.Border.SetBottomBorderColor(XLColor.FromHtml("#C8C8C8"));
                }

                row++;
            }

            if (section.Summary.Count == section.Columns.Count && section.Summary.Count > 0)
            {
                // نفس تقسيم الأعمدة: رقم الإجمالي تحت عموده بالحرف.
                for (var i = 0; i < section.Columns.Count; i++)
                {
                    var cell = sheet.Cell(row, i + 1);
                    var total = Clean(section.Summary[i]);
                    if (section.Columns[i].Numeric && TryParsePercent(total, out var percentTotal, out var percentTotalFormat))
                    {
                        cell.Value = percentTotal;
                        cell.Style.NumberFormat.SetFormat(percentTotalFormat);
                    }
                    else if (section.Columns[i].Numeric && TryParseNumber(total, out var totalNumber))
                    {
                        cell.Value = totalNumber;
                        cell.Style.NumberFormat.SetFormat("#,##0.00");
                    }
                    else if (!string.IsNullOrWhiteSpace(total))
                    {
                        cell.Value = total;
                    }

                    cell.Style.Font.SetBold().Font.SetFontSize(10);
                    cell.Style.Alignment.SetHorizontal(section.Columns[i].Numeric
                        ? XLAlignmentHorizontalValues.Right : XLAlignmentHorizontalValues.Right);
                    cell.Style.Border.SetTopBorder(XLBorderStyleValues.Medium);
                }

                row++;
            }
            else if (section.Summary.Count > 0)
            {
                sheet.Cell(row, 1).Value = Clean(string.Join("   ·   ", section.Summary.Where(x => !string.IsNullOrWhiteSpace(x))));
                sheet.Range(row, 1, row, Math.Max(1, width)).Merge();
                sheet.Cell(row, 1).Style.Font.SetBold().Font.SetFontSize(10);
                sheet.Range(row, 1, row, Math.Max(1, width)).Style
                    .Border.SetTopBorder(XLBorderStyleValues.Medium);
                row++;
            }

            row++;
        }

        for (var i = 0; i < width; i++)
        {
            var col = sheet.Column(i + 1);
            var declared = sections.SelectMany(x => x.Columns).Skip(i).FirstOrDefault();
            col.Width = declared is null ? 14 : Math.Max(9, Math.Min(34, declared.Width * 1.1));
        }

        var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 5;
        if (firstHeaderRow == 0) firstHeaderRow = lastRow;
        sheet.SheetView.FreezeRows(firstHeaderRow);
        // ارتفاعات الصفوف: ترويسة أعلى من البيانات، عشان الشيت يبان مصمّم مش dump.
        for (var r = 1; r <= lastRow; r++)
        {
            sheet.Row(r).Height = r switch
            {
                1 => 30,
                2 => 20,
                3 => 26,
                4 or 6 => 10,
                _ when r == firstHeaderRow => 24,
                _ when r < firstHeaderRow => 18,
                _ => 22
            };
        }
        sheet.PageSetup.PrintAreas.Add($"A1:{sheet.Cell(lastRow, width).Address}");
        sheet.PageSetup.PageOrientation = width >= 6 ? XLPageOrientation.Landscape : XLPageOrientation.Portrait;
        sheet.PageSetup.PaperSize = XLPaperSize.A4Paper;
        sheet.PageSetup.FitToPages(1, 0);
        sheet.PageSetup.SetRowsToRepeatAtTop(1, firstHeaderRow);
        sheet.PageSetup.Margins.SetTop(1.2).SetBottom(1.2).SetLeft(0.6).SetRight(0.6);
        sheet.PageSetup.Footer.Right.AddText(
            $"طُبع {DateTime.Now.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)} — {CurrentUser}");
        sheet.PageSetup.Footer.Left.AddText("&P / &N");
        // عرض الأعمدة: من غير تحديد العرض كل عمود بيفضل على الافتراضي (9) فالأسماء والأرقام
        // بتركب فوق بعض والأرقام الطويلة بتطلع ####. بنقيس على أول ١٢٠ صف (سرعة) بحد أدنى ١٢ وحد أقصى ٤٢.
        FitColumns(sheet);

        workbook.SaveAs(filePath);
        return filePath;
    }

    /// <summary>
    /// الأرقام بتيجي من كود بيستخدم ثقافة الجهاز، فممكن تكون «١٬٢٣٤٫٥٦» (عربية-هندية).
    /// التحليل المباشر بيرجع false عليها، فبتتحول لخلية نص في إكسل والمحاسب مش يقدر يجمعها.
    /// التطبيع والتحليل في مكان واحد: AllamErp.Shared.ArabicNumbers.
    /// </summary>

    /// <summary>
    /// نسبة مكتوبة كنص — «-55.8%» أو «(8.00%)» — بتتكتب في Excel رقم حقيقي بتنسيق نسبة،
    /// عشان تتجمع وتتفرز. القيمة بتتقسم على ١٠٠، وعدد الخانات العشرية بيتحفظ زي ما كان ظاهر.
    /// أي نص فيه حاجة غير رقم ونسبة (كلام، شرطة، رموز) بيرجع false ويفضل نص زي ما هو.
    /// </summary>
    private static bool TryParsePercent(string? value, out decimal number, out string format)
    {
        number = 0m;
        format = "0.0%";
        if (string.IsNullOrWhiteSpace(value)) return false;

        var text = ArabicInput.Normalize(value)
            .Replace("\u2066", string.Empty).Replace("\u2069", string.Empty)
            .Trim();
        // الأقواس بيلفّوا القيمة كلها — «(8.00%)» يعني سالب ٨٪
        var negative = false;
        if (text.StartsWith('(') && text.EndsWith(')'))
        {
            negative = true;
            text = text[1..^1].Trim();
        }

        if (!(text.EndsWith("%", StringComparison.Ordinal) || text.EndsWith("\u066A", StringComparison.Ordinal)))
            return false;
        text = text[..^1].Trim();
        if (text.Length == 0) return false;

        // عدد الخانات العشرية اللي كانت ظاهرة، عشان التنسيق يحافظ على نفس الشكل
        var dot = text.IndexOf('.');
        var decimals = dot < 0 ? 0 : text[(dot + 1)..].Count(char.IsDigit);

        if (!TryParseNumber(text, out var parsed)) return false;

        number = (negative ? -Math.Abs(parsed) : parsed) / 100m;
        format = decimals switch { 0 => "0%", 1 => "0.0%", 2 => "0.00%", 3 => "0.000%", _ => "0.00%" };
        return true;
    }

    /// <summary>رقم من نص خلية — التحليل في مكان واحد: AllamErp.Shared.ArabicNumbers.</summary>
    private static bool TryParseNumber(string value, out decimal number) =>
        ArabicNumbers.TryParseDecimal(value, out number);

    private static string SafeSheetName(string title)
    {
        var name = new string(title.Where(c => "[]:*?/\\".IndexOf(c) < 0).ToArray());
        return name.Length > 28 ? name[..28] : string.IsNullOrWhiteSpace(name) ? "تقرير" : name;
    }

    /// <summary>عرض الأعمدة على قد المحتوى: أول ١٢٠ صف كافية، وباقي الصفوف نفس الشكل تقريبًا.</summary>
    private static void FitColumns(IXLWorksheet sheet)
    {
        var lastColumn = sheet.LastColumnUsed()?.ColumnNumber() ?? 1;
        var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 0;
        var sample = Math.Min(lastRow, 120);
        for (var column = 1; column <= lastColumn; column++)
        {
            var widest = 12.0;
            for (var row = 1; row <= sample; row++)
            {
                var text = sheet.Cell(row, column).GetFormattedString();
                if (string.IsNullOrEmpty(text)) continue;
                // العربي أعرض من اللاتيني في نفس عدد الحروف — معامل ١.٢ بيغطي الاتنين.
                widest = Math.Max(widest, Math.Min(42, text.Length * 1.2 + 2));
            }

            sheet.Column(column).Width = widest;
        }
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
        var footer = PrintLine(14);

        // الملف بيتكتب على القرص وهو بيتولّد. قبل كده كان الـXML كله بيتجمّع في الذاكرة
        // (body + document = نسختين من نفس المحتوى)، وتقرير ٥٠ ألف صف كان بيوصل ١٫٢ جيجا
        // ويقتل عملية البرنامج. الصفوف بقت بتتكتب صف ورا صف على الـentry بتاع الـzip.
        WriteDocx(filePath, title, footer, emit =>
        {
            emit(Paragraph(company.Name, 34, bold: true, color: "000000"));
            emit(Paragraph(company.Address, 18));
            if (!string.IsNullOrWhiteSpace(company.TaxNumber))
                emit(LabelLine("الرقم الضريبي: ", company.TaxNumber, 16));
            emit(Paragraph(title, 26, bold: true));
            if (!string.IsNullOrWhiteSpace(subtitle)) emit(Paragraph(subtitle, 18));

            foreach (var section in sections)
            {
                if (!string.Equals(section.Title?.Trim(), title.Trim(), StringComparison.Ordinal))
                    emit(Paragraph(section.Title, 24, bold: true, color: "000000", spaceBefore: 320));
                if (section.Rows.Count == 0)
                {
                    emit(Paragraph("لا توجد بيانات في الفترة", 18));
                    continue;
                }

                Table(section, emit);
            }
        });

        return filePath;
    }

    /// <summary>اسم خط المطبوعات — Word كمان بيطلع بنفس خط الـPDF (Noto Naskh Arabic).</summary>
    private static string FontName => ArabicFonts.Family;

    private static string Paragraph(string text, int halfPoints, bool bold = false, string? color = null,
        int spaceBefore = 0)
    {
        var run = new StringBuilder();
        run.Append("<w:r><w:rPr>");
        run.Append($"<w:rFonts w:ascii=\"{FontName}\" w:hAnsi=\"{FontName}\" w:cs=\"{FontName}\"/>");
        if (bold) run.Append("<w:b/><w:bCs/>");
        if (color is not null) run.Append($"<w:color w:val=\"{color}\"/>");
        run.Append($"<w:sz w:val=\"{halfPoints}\"/><w:szCs w:val=\"{halfPoints}\"/>");
        run.Append("<w:rtl/></w:rPr>");
        run.Append($"<w:t xml:space=\"preserve\">{Escape(text)}</w:t></w:r>");

        return $"<w:p><w:pPr><w:bidi/>" +
               $"<w:spacing w:before=\"{spaceBefore}\" w:after=\"60\"/>" +
               $"<w:jc w:val=\"both\"/></w:pPr>{run}</w:p>";
    }

    /// <summary>سطر «نص عربي + قيمة لاتينية»: القيمة بتتكتب كـrun LTR لوحدها عشان ترتيبها ميتلخبطش.</summary>
    private static string LabelLine(string label, string value, int halfPoints)
    {
        var builder = new StringBuilder();
        builder.Append("<w:p><w:pPr><w:bidi/><w:jc w:val=\"both\"/></w:pPr>");
        builder.Append($"<w:r><w:rPr><w:rFonts w:ascii=\"{FontName}\" w:hAnsi=\"{FontName}\" w:cs=\"{FontName}\"/>" +
                       $"<w:sz w:val=\"{halfPoints}\"/><w:szCs w:val=\"{halfPoints}\"/><w:rtl/></w:rPr>" +
                       $"<w:t xml:space=\"preserve\">{Escape(label)}</w:t></w:r>");
        builder.Append($"<w:r><w:rPr><w:rFonts w:ascii=\"{FontName}\" w:hAnsi=\"{FontName}\"/>" +
                       $"<w:sz w:val=\"{halfPoints}\"/><w:szCs w:val=\"{halfPoints}\"/><w:rtl w:val=\"0\"/></w:rPr>" +
                       $"<w:t xml:space=\"preserve\">\u202A{Escape(value)}\u202C</w:t></w:r>");
        builder.Append("</w:p>");
        return builder.ToString();
    }

    /// <summary>
    /// سطر «طُبع التاريخ — المستخدم»: التاريخ بيتكتب كـrun LTR لوحده،
    /// لأن خلطه في نص عربي بيخلّي ترتيبه يتلخبط في Word.
    /// </summary>
    private static string PrintLine(int halfPoints)
    {
        var builder = new StringBuilder();
        builder.Append("<w:p><w:pPr><w:bidi/><w:jc w:val=\"center\"/></w:pPr>");

        string Run(string text, bool rtl)
        {
            var run = new StringBuilder();
            run.Append("<w:r><w:rPr>");
            run.Append($"<w:rFonts w:ascii=\"{FontName}\" w:hAnsi=\"{FontName}\" w:cs=\"{FontName}\"/>");
            run.Append("<w:color w:val=\"595959\"/>");
            run.Append($"<w:sz w:val=\"{halfPoints}\"/><w:szCs w:val=\"{halfPoints}\"/>");
            if (rtl) run.Append("<w:rtl/>");
            run.Append("</w:rPr>");
            run.Append($"<w:t xml:space=\"preserve\">{Escape(text)}</w:t></w:r>");
            return run.ToString();
        }

        builder.Append(Run("طُبع ", true));
        builder.Append(Run(DateTime.Now.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture), false));
        builder.Append(Run($" — {CurrentUser}", true));
        builder.Append("</w:p>");
        return builder.ToString();
    }

    /// <summary>نفس الجدول لكن بيكتبه على المخرج مباشرة — الصفوف الكبيرة مش بتتجمع في الذاكرة.</summary>
    private static void Table(ExportSection section, Action<string> emit)
    {
        var builder = new StringBuilder();
        builder.Append("<w:tbl><w:tblPr><w:bidiVisual/><w:tblW w:w=\"5000\" w:type=\"pct\"/>");
        builder.Append("<w:tblBorders>");
        foreach (var side in new[] { "top", "left", "bottom", "right", "insideV" })
            builder.Append($"<w:{side} w:val=\"none\" w:sz=\"0\" w:space=\"0\" w:color=\"auto\"/>");
        builder.Append("<w:insideH w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"C8C8C8\"/>");
        builder.Append("</w:tblBorders></w:tblPr><w:tblGrid>");
        // عرض كل عمود بنسبة عرضه المعلن: بيمنع خلية العميل إنها تلتف على سطرين وتكبّر الصف.
        var widths = ColumnTwips(section);
        foreach (var w in widths) builder.Append($"<w:gridCol w:w=\"{w}\"/>");
        builder.Append("</w:tblGrid>");

        // رأس الجدول بيتكرر في كل صفحة، وكل صف منعاه يتكسر على صفحتين.
        builder.Append("<w:tr><w:trPr><w:tblHeader/><w:cantSplit/></w:trPr>");
        for (var c = 0; c < section.Columns.Count; c++)
            builder.Append(Cell(section.Columns[c].Title, bold: true, color: "000000", bottomBorder: true,
                width: widths[c]));
        builder.Append("</w:tr>");

        emit(builder.ToString());
        builder.Clear();

        foreach (var row in section.Rows)
        {
            builder.Append("<w:tr><w:trPr><w:cantSplit/></w:trPr>");
            for (var i = 0; i < section.Columns.Count; i++)
                builder.Append(Cell(i < row.Count ? row[i] : string.Empty, bottomBorder: true,
                    width: widths[i]));
            builder.Append("</w:tr>");
            emit(builder.ToString());
            builder.Clear();
        }

        if (section.Summary.Count == section.Columns.Count && section.Summary.Count > 0)
        {
            // صف الإجماليات بنفس خلايا الأعمدة: كل رقم تحت عموده.
            builder.Append("<w:tr><w:trPr><w:cantSplit/></w:trPr>");
            for (var i = 0; i < section.Columns.Count; i++)
                builder.Append(Cell(section.Summary[i] ?? string.Empty, bold: true, topBorder: true,
                    width: widths[i]));
            builder.Append("</w:tr>");
        }
        else if (section.Summary.Count > 0)
        {
            var summary = string.Join("   ·   ", section.Summary.Where(x => !string.IsNullOrWhiteSpace(x)));
            builder.Append("<w:tr><w:trPr><w:cantSplit/></w:trPr>");
            builder.Append(Cell(summary, bold: true, span: section.Columns.Count, topBorder: true,
                width: widths.Sum()));
            builder.Append("</w:tr>");
        }

        builder.Append("</w:tbl>");
        emit(builder.ToString());
    }

    /// <summary>عرض الأعمدة بالتويبس بنسبة العرض المعلن، على عرض النص في A4 بهامش 1134.</summary>
    private static int[] ColumnTwips(ExportSection section)
    {
        const int pageTwips = 9638;
        var total = section.Columns.Sum(c => Math.Max(0.1f, c.Width));
        var widths = section.Columns
            .Select(c => Math.Max(1250, (int)Math.Round(pageTwips * Math.Max(0.1f, c.Width) / total)))
            .ToArray();
        return widths;
    }

    private static string Cell(string text, bool bold = false, string? shade = null, string? color = null,
        int span = 1, bool topBorder = false, bool bottomBorder = false, int width = 0)
    {
        var builder = new StringBuilder();
        builder.Append("<w:tc><w:tcPr>");
        if (width > 0) builder.Append($"<w:tcW w:w=\"{width}\" w:type=\"dxa\"/>");
        builder.Append("<w:noWrap/>");
        if (span > 1) builder.Append($"<w:gridSpan w:val=\"{span}\"/>");
        if (topBorder || bottomBorder)
        {
            builder.Append("<w:tcBorders>");
            if (topBorder) builder.Append("<w:top w:val=\"single\" w:sz=\"12\" w:color=\"000000\"/>");
            if (bottomBorder) builder.Append("<w:bottom w:val=\"single\" w:sz=\"4\" w:color=\"C8C8C8\"/>");
            builder.Append("</w:tcBorders>");
        }
        if (shade is not null) builder.Append($"<w:shd w:val=\"clear\" w:fill=\"{shade}\"/>");
        builder.Append("<w:vAlign w:val=\"center\"/></w:tcPr><w:p><w:pPr><w:bidi/><w:jc w:val=\"right\"/></w:pPr>");
        builder.Append($"<w:r><w:rPr><w:rFonts w:ascii=\"{FontName}\" w:hAnsi=\"{FontName}\" w:cs=\"{FontName}\"/>");
        if (bold) builder.Append("<w:b/><w:bCs/>");
        if (color is not null) builder.Append($"<w:color w:val=\"{color}\"/>");
        builder.Append("<w:sz w:val=\"16\"/><w:szCs w:val=\"16\"/><w:rtl/></w:rPr>");
        builder.Append($"<w:t xml:space=\"preserve\">{Escape(text)}</w:t></w:r></w:p></w:tc>");
        return builder.ToString();
    }

    private static string Escape(string text) => text
        .Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    private static void WriteDocx(string filePath, string title, string footerXml,
        Action<Action<string>> writeBody)
    {
        const string documentHead = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                       "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" " +
                       "xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
                       "<w:body>";
        const string documentTail =
                       "<w:sectPr><w:footerReference w:type=\"default\" r:id=\"rId1\"/>" +
                       "<w:pgSz w:w=\"11906\" w:h=\"16838\"/>" +
                       "<w:pgMar w:top=\"1134\" w:right=\"1134\" w:bottom=\"1134\" w:left=\"1134\"/>" +
                       "<w:bidi/></w:sectPr></w:body></w:document>";

        var contentTypes = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                           "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                           "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                           "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                           "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>" +
                           "<Override PartName=\"/docProps/core.xml\" ContentType=\"application/vnd.openxmlformats-package.core-properties+xml\"/>" +
                           "<Override PartName=\"/word/footer1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.footer+xml\"/>" +
                           "</Types>";

        var rels = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                   "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                   "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/>" +
                   "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties\" Target=\"docProps/core.xml\"/>" +
                   "</Relationships>";

        var docRels = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                      "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                      "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/footer\" Target=\"footer1.xml\"/>" +
                      "</Relationships>";

        var footerPart = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                         "<w:ftr xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\">" +
                         footerXml + "</w:ftr>";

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
        AddEntry(archive, "word/_rels/document.xml.rels", docRels);
        AddEntry(archive, "word/footer1.xml", footerPart);

        // المستند نفسه بيتكتب متدفق: رأس الـXML، وبعدين كل صف بييجي من اللي بيبني المستند،
        // وبعدين الخاتمة — فالذاكرة بتفضل ثابتة مهما كبر التقرير.
        var entry = archive.CreateEntry("word/document.xml", CompressionLevel.Optimal);
        using var entryStream = entry.Open();
        using var writer = new StreamWriter(entryStream, new UTF8Encoding(false), 64 * 1024);
        writer.Write(documentHead);
        writeBody(chunk => writer.Write(chunk));
        writer.Write(documentTail);
    }

    private static void AddEntry(ZipArchive archive, string name, string content)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }
}
