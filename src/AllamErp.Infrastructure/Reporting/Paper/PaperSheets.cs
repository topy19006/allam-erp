using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace AllamErp.Infrastructure.Reporting.Paper;

/// <summary>ورقة تكلفة: تكلفة القطعة والهامش ونقطة التعادل وسيناريوهات الحساسية.</summary>
public sealed record CostSheetPaperModel(
    PaperCompany Company,
    string Number,
    DateOnly Date,
    string CustomerName,
    string Garment,
    PaperStrip Strip,
    PaperTable CostLines,
    PaperTable Scenarios,
    string? Note,
    IReadOnlyList<PaperSignature> Signatures,
    string FooterNote,
    decimal UnitCost = 0m);

/// <summary>إذن صرف مخزن: الأصناف المصروفة والرصيد بعد الصرف.</summary>
public sealed record WarehouseIssuePaperModel(
    PaperCompany Company,
    string Number,
    DateOnly Date,
    string Department,
    string? OrderNumber,
    string RequestedBy,
    string StoreKeeper,
    PaperStrip Strip,
    PaperTable Lines,
    string? Note,
    IReadOnlyList<PaperSignature> Signatures,
    string FooterNote,
    decimal Total = 0m);

/// <summary>إذن تسليم: المحتويات والكراتين والمستندات المرافقة والاستلام.</summary>
public sealed record DeliveryPaperModel(
    PaperCompany Company,
    string Number,
    DateOnly Date,
    string CustomerName,
    string? CustomerAddress,
    string? CustomerPhone,
    string? OrderNumber,
    string? Carrier,
    PaperStrip Strip,
    PaperTable Lines,
    IReadOnlyList<string> AttachedDocuments,
    string ReceiveText,
    string? Terms,
    IReadOnlyList<PaperSignature> Signatures,
    string FooterNote);

public static class PaperSheets
{
    /// <summary>
    /// عدد الأصناف بالعربي الصح: «مفيش أصناف» / «صنف واحد» / «صنفين» / «3 أصناف» / «11 صنفًا»،
    /// ومعاها إن الورقة فيها سطور فاضية للكتابة اليدوية. الأرقام لاتينية زي باقي الورق.
    /// </summary>
    public static string ItemCountCaption(int count)
    {
        var items = count switch
        {
            0 => "مفيش أصناف",
            1 => "صنف واحد",
            2 => "صنفين",
            <= 10 => $"{count} أصناف",
            _ => $"{count} صنفًا"
        };

        return $"{items} — وسطور فاضية للكتابة اليدوية";
    }

    public static IDocument CostSheet(CostSheetPaperModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            AllamPaper.Setup(page);
            page.Content().Column(column =>
            {
                column.Item().Element(c => AllamPaperV2.Identity(c, model.Company));

                column.Item().Element(c => AllamPaperV2.Title(c, "ورقة تكلفة", "COST SHEET",
                    ("رقم الورقة", model.Number),
                    ("التاريخ", Day(model.Date)),
                    ("العميل", model.CustomerName)));

                column.Item().Element(c => AllamPaperV2.Section(c, "01", "بيانات الورقة", model.Garment));

                column.Item().Row(row =>
                {
                    row.RelativeItem().Element(c => AllamPaperV2.GrandTotal(c, "تكلفة القطعة", model.UnitCost));

                    row.ConstantItem(88, Unit.Millimetre).Column(col =>
                    {
                        foreach (var (label, value) in Cells(model.Strip).Where(cell => cell.Label != "تكلفة القطعة"))
                        {
                            col.Item().PaddingTop(1.1f, Unit.Millimetre)
                                .BorderBottom(0.25f).BorderColor(Colors.Black)
                                .PaddingBottom(1.1f, Unit.Millimetre).Row(line =>
                                {
                                    line.RelativeItem().Element(c => AllamPaperV2.Caption(c, label));
                                    line.ConstantItem(48, Unit.Millimetre).AlignLeft()
                                        .Element(c => AllamPaperV2.LtrText(c, value ?? "—", 7f, bold: true));
                                });
                        }
                    });
                });

                column.Item().Element(c => AllamPaperV2.Section(c, "02", "بنود التكلفة", "الأساس والكمية والفعلي"));
                column.Item().Element(c => AllamPaperV2.Table(c,
                    Fit(model.CostLines, 160f, 80f, 55f, 70f, 70f, 85f)));

                if (model.Scenarios.Rows.Count > 0)
                {
                    column.Item().Element(c => AllamPaperV2.Section(c, "03", "سيناريوهات السعر",
                        "لو الخام أو الكمية أو السعر اتغير"));
                    column.Item().Element(c => AllamPaperV2.Table(c,
                        Fit(model.Scenarios, 200f, 110f, 100f, 110f)));
                }

                if (!string.IsNullOrWhiteSpace(model.Note))
                    column.Item().PaddingTop(2.4f, Unit.Millimetre)
                        .Element(c => AllamPaperV2.Caption(c, model.Note!));

                var rows = model.CostLines.Rows.Count + model.Scenarios.Rows.Count;
                column.Item().Element(c => NotesFill(c, "ملاحظات", null, rows, 133f));

                column.Item().Element(c => Signatures(c, model.Signatures));
            });

            AllamPaperV2.Footer(page, "ورقة تكلفة", model.Number, Printed(), null);
        });
    });

    public static IDocument WarehouseIssue(WarehouseIssuePaperModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            AllamPaper.Setup(page);
            page.Content().Column(column =>
            {
                column.Item().Element(c => AllamPaperV2.Identity(c, model.Company));

                column.Item().Element(c => AllamPaperV2.Title(c, "إذن صرف مخزن", "STORE ISSUE VOUCHER",
                    ("رقم الإذن", model.Number),
                    ("التاريخ", Day(model.Date)),
                    ("أمر الشغل", model.OrderNumber)));

                column.Item().Element(c => AllamPaperV2.Section(c, "01", "بيانات الصرف", "بموجب أمر الشغل المذكور"));
                column.Item().Element(c => AllamPaperV2.CellRow(c,
                    ("المخزن", model.Department),
                    ("طالب الصرف", model.RequestedBy),
                    ("أمين المخزن", model.StoreKeeper),
                    ("أمر الشغل", model.OrderNumber)));

                column.Item().PaddingTop(4f, Unit.Millimetre).Row(row =>
                {
                    row.RelativeItem().Element(c => AllamPaperV2.GrandTotal(c, "قيمة الصرف", model.Total));

                    row.ConstantItem(110, Unit.Millimetre).Column(col =>
                    {
                        foreach (var (label, value) in Cells(model.Strip).Where(cell => cell.Label is not ("القيمة" or "أمر الشغل")))
                        {
                            col.Item().PaddingTop(1.1f, Unit.Millimetre)
                                .BorderBottom(0.25f).BorderColor(Colors.Black)
                                .PaddingBottom(1.1f, Unit.Millimetre).Row(line =>
                                {
                                    line.RelativeItem().Element(c => AllamPaperV2.Caption(c, label));
                                    line.ConstantItem(45, Unit.Millimetre).AlignLeft()
                                        .Element(c => AllamPaperV2.LtrText(c, value ?? "—", 7f, bold: true));
                                });
                        }
                    });
                });

                column.Item().Element(c => AllamPaperV2.Section(c, "02", "الأصناف",
                    ItemCountCaption(model.Lines.Rows.Count)));
                column.Item().Element(c => AllamPaperV2.Table(c,
                    Fit(model.Lines, 180f, 60f, 60f, 70f, 75f, 75f)));

                column.Item().Element(c => NotesFill(c, "ملاحظات", model.Note, model.Lines.Rows.Count, 135.8f));

                column.Item().Element(c => Signatures(c, model.Signatures));
            });

            AllamPaperV2.Footer(page, "إذن صرف مخزن", model.Number, Printed(), null);
        });
    });

    public static IDocument Delivery(DeliveryPaperModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            AllamPaper.Setup(page);
            page.Content().Column(column =>
            {
                column.Item().Element(c => AllamPaperV2.Identity(c, model.Company));

                column.Item().Element(c => AllamPaperV2.Title(c, "إذن تسليم", "DELIVERY NOTE",
                    ("رقم الإذن", model.Number),
                    ("التاريخ", Day(model.Date)),
                    ("أمر الشغل", model.OrderNumber)));

                column.Item().Element(c => AllamPaperV2.Section(c, "01", "بيانات العميل", "من بطاقة العميل"));
                column.Item().Element(c => AllamPaperV2.CellRow(c,
                    ("العميل", model.CustomerName),
                    ("التليفون", model.CustomerPhone),
                    ("الناقل", model.Carrier),
                    ("أمر الشغل", model.OrderNumber)));

                column.Item().PaddingTop(1.6f, Unit.Millimetre).Element(c => AllamPaperV2.FactRows(c,
                    ("عنوان التسليم", model.CustomerAddress)));

                var stripCells = Cells(model.Strip)
                    .Where(cell => cell.Label is not ("أمر الشغل" or "التاريخ"))
                    .ToList();
                stripCells.Add(("تاريخ التسليم", Day(model.Date)));
                column.Item().PaddingTop(1.6f, Unit.Millimetre)
                    .Element(c => AllamPaperV2.CellRow(c, stripCells.ToArray()));

                column.Item().Element(c => AllamPaperV2.Section(c, "02", "المحتويات", "القطع والكراتين"));
                column.Item().Element(c => AllamPaperV2.Table(c, Fit(model.Lines, 240f, 90f, 90f, 100f)));

                if (model.AttachedDocuments.Count > 0)
                {
                    column.Item().Element(c => AllamPaperV2.Section(c, "03", "المستندات المرافقة",
                        $"{model.AttachedDocuments.Count} مستند"));
                    column.Item().Element(c => AllamPaperV2.Rtl(c,
                        string.Join("  ·  ", model.AttachedDocuments), 6.6f));
                }

                column.Item().Element(c => AllamPaperV2.Section(c, "04", "الاستلام"));
                column.Item().Element(c => AllamPaperV2.Rtl(c, model.ReceiveText, 6.6f));
                if (!string.IsNullOrWhiteSpace(model.Terms))
                    column.Item().PaddingTop(1.2f, Unit.Millimetre)
                        .Element(c => AllamPaperV2.Caption(c, $"شروط: {model.Terms}"));

                column.Item().Element(c => NotesFill(c, "ملاحظات المستلم", null,
                    model.Lines.Rows.Count + model.AttachedDocuments.Count, 120f));

                column.Item().Element(c => Signatures(c, model.Signatures));
            });

            AllamPaperV2.Footer(page, "إذن تسليم", model.Number, Printed(), null);
        });
    });


    private static string Day(DateOnly date) => date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    private static string Printed() => DateTime.Now.ToString("dd/MM/yyyy · HH:mm", CultureInfo.InvariantCulture);

    /// <summary>خانات شريط الأرقام كخانات بيانات كبيرة في صندوق التصميم.</summary>
    private static (string Label, string? Value)[] Cells(PaperStrip strip) =>
        strip.Items.Select(item => (item.Label, (string?)item.Value)).ToArray();

    /// <summary>
    /// أعمدة التصميم: العنوان من البيانات، والعرض ثابت من التصميم بالنقاط — ممنوع auto-fit
    /// عشان الصفحة ما تتحركش لما المحتوى يتغير.
    /// </summary>
    private static PaperTable Fit(PaperTable table, params float[] widths)
    {
        var columns = new List<PaperColumn>();
        for (var i = 0; i < table.Columns.Count && i < widths.Length; i++)
            columns.Add(table.Columns[i] with { Width = widths[i] });
        return new PaperTable(columns, table.Rows);
    }


    /// <summary>
    /// خانات التوقيع والختم: 3 خانات متساوية بارتفاع 21مم وإطار 0.3pt، التسمية فوق وخط التوقيع
    /// على 7.4مم من أسفل الخانة وسطر التاريخ تحته — نفس مقاسات التصميم المعتمد.
    /// مكتوبة بجدول بدل Extend جوه الخانة: Extend في هذا الإصدار من QuestPDF بيرمي الخانات
    /// لصفحة تانية، والجدول بيرسم نفس الشكل في صفحة واحدة.
    /// </summary>
    private static void Signatures(IContainer container, IReadOnlyList<PaperSignature> signatures)
    {
        if (signatures.Count == 0) return;

        container.PaddingTop(4f, Unit.Millimetre).Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                foreach (var _ in signatures) columns.RelativeColumn();
            });

            foreach (var signature in signatures)
            {
                table.Cell().PaddingRight(4f, Unit.Millimetre).Height(21f, Unit.Millimetre)
                    .Border(0.3f).BorderColor(Colors.Black)
                    .Padding(2.4f, Unit.Millimetre).Column(box =>
                    {
                        box.Item().Text(text =>
                        {
                            text.DefaultTextStyle(style => style.FontFamily(ArabicFonts.Family)
                                .FontSize(4.9f).FontColor(Colors.Black).Bold());
                            text.Span(signature.Title);
                        });

                        if (signature.WithStamp)
                            box.Item().AlignCenter().PaddingTop(0.6f, Unit.Millimetre)
                                .Element(c => AllamPaperV2.Caption(c, "الختم"));

                        box.Item().PaddingTop(signature.WithStamp ? 4.6f : 6.2f, Unit.Millimetre)
                            .LineHorizontal(0.3f).LineColor(Colors.Black);
                        box.Item().PaddingTop(0.6f, Unit.Millimetre)
                            .Element(c => AllamPaperV2.Caption(c, "التوقيع والتاريخ"));
                    });
            }
        });
    }

    /// <summary>
    /// خانة ملاحظات بخط اليد بتاخد الفراغ اللي فاضل فوق التوقيعات — مفيش فراغ ميت في آخر الصفحة.
    /// الارتفاع محسوب من عدد السطور الفعلية.
    /// </summary>
    private static void NotesFill(IContainer container, string title, string? text, int rows,
        // نفس سقف أمر التشغيل (٤٥مم): صندوق بيملأ الفراغ بيزق التوقيعات لصفحة تانية.
        float ceilingMm, float rowMm = 5.2f, float minMm = 14f, float maxMm = 45f)
    {
        var height = Math.Clamp(ceilingMm - (rows * rowMm), minMm, maxMm);
        AllamPaperV2.Notes(container, title, text, height);
    }
}
