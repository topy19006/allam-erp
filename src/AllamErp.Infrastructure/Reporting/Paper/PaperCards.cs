using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace AllamErp.Infrastructure.Reporting.Paper;

/// <summary>أمر شغل — صفحة A4 واحدة: الرأس، شريط الأرقام، بيانات الأمر، خط سير التشغيل، التوقيعات.</summary>
public sealed record WorkOrderPaperModel(
    PaperCompany Company,
    string Number,
    DateOnly Date,
    DateOnly? DeliveryDate,
    string CustomerName,
    string? OrderReference,
    PaperStrip Strip,
    PaperTable OrderFacts,
    PaperTable Operations,
    PaperTable Materials,
    string? Notes,
    IReadOnlyList<PaperSignature> Signatures,
    string FooterNote);

/// <summary>
/// الرسمة على الكارت: الصورة الأصلية مع بياناتها ومقاسها الحقيقي بالمليمتر (اللي الفيلم بيطبع عليه ١:١).
/// </summary>
public sealed record CardDesignPaper(
    byte[]? Image,
    string Name,
    string Code,
    int Version,
    string? ApprovedAt,
    string Size,
    int Colors,
    string? Placement,
    bool LineArtOnly,
    float WidthMm = 0f,
    float HeightMm = 0f);

/// <summary>
/// كارت قسم (سلك سكرين أو خياطة): هوية القسم، شريط أرقام، جدول الألوان/المقاسات، الفحص، التوقيعات،
/// وبعده صفحات الفيلم (التصميم بالحجم الحقيقي) للكارت اللي بيطبع.
/// </summary>
public sealed record DepartmentCardPaperModel(
    PaperCompany Company,
    string DepartmentName,
    string DepartmentCode,
    string Number,
    DateOnly Date,
    PaperStrip Strip,
    CardDesignPaper? Design,
    IReadOnlyList<PaperTable> Blocks,
    PaperTable Checks,
    string? Note,
    IReadOnlyList<PaperSignature> Signatures,
    string FooterNote,
    IReadOnlyList<string>? BlockTitles = null,
    IReadOnlyList<string>? FilmColors = null,
    FilmSettings? Film = null,
    string? FilmMesh = null);

/// <summary>قسيمة قبض أو صرف — A4 مصغّر الشكل لكن على ورقة A4 كاملة زي باقي الورق.</summary>
public sealed record VoucherPaperModel(
    PaperCompany Company,
    string Title,
    string Number,
    DateOnly Date,
    string PartyName,
    decimal Amount,
    string AmountInWords,
    string PaymentMethod,
    string CashBox,
    string? Notes,
    IReadOnlyList<PaperSignature> Signatures,
    string FooterNote);

public static class PaperCards
{
    public static IDocument WorkOrder(WorkOrderPaperModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            AllamPaper.Setup(page);
            page.Content().Column(column =>
            {
                column.Item().Element(c => AllamPaperV2.Identity(c, model.Company));

                column.Item().Element(c => AllamPaperV2.Title(c, "أمر شغل", "WORK ORDER",
                    ("رقم الأمر", model.Number),
                    ("التاريخ", Day(model.Date)),
                    ("التسليم", model.DeliveryDate is { } due ? Day(due) : null)));

                column.Item().Element(c => AllamPaperV2.Section(c, "01", "بيانات الأمر", "من أمر البيع"));

                column.Item().Element(c => AllamPaperV2.CellRow(c,
                    ("العميل", model.CustomerName),
                    ("مرجع العميل", model.OrderReference),
                    ("تاريخ الأمر", Day(model.Date)),
                    ("التسليم", model.DeliveryDate is { } delivery ? Day(delivery) : null)));

                if (model.Strip.Items.Count > 0)
                    column.Item().PaddingTop(1.6f, Unit.Millimetre)
                        .Element(c => AllamPaperV2.CellRow(c, Cells(model.Strip)));

                if (model.OrderFacts.Rows.Count > 0)
                {
                    column.Item().Element(c => AllamPaperV2.Section(c, "02", "بيانات المنتج", "من أمر البيع"));
                    column.Item().Element(c => AllamPaperV2.Table(c, Fit(model.OrderFacts, 100f, 420f)));
                }

                if (model.Operations.Rows.Count > 0)
                {
                    column.Item().Element(c => AllamPaperV2.Section(c, "03", "خط سير التشغيل",
                        $"{model.Operations.Rows.Count} مرحلة"));
                    column.Item().Element(c => AllamPaperV2.Table(c,
                        Fit(model.Operations, 26f, 180f, 80f, 85f, 75f, 74f)));
                }

                if (model.Materials.Rows.Count > 0)
                {
                    column.Item().Element(c => AllamPaperV2.Section(c, "04", "الخامات", "تُصرف من المخزن بإذن صرف"));
                    column.Item().Element(c => AllamPaperV2.Table(c, Fit(model.Materials, 280f, 120f, 120f)));
                }

                var rows = model.OrderFacts.Rows.Count + model.Operations.Rows.Count + model.Materials.Rows.Count;
                column.Item().Element(c => NotesFill(c, "ملاحظات وشروط", model.Notes, rows, 118.6f));

                column.Item().Element(c => Signatures(c, model.Signatures));
            });

            AllamPaperV2.Footer(page, "أمر شغل", model.Number, Printed(), null);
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
        float ceilingMm, float rowMm = 5.2f, float minMm = 14f, float maxMm = 150f)
    {
        var height = Math.Clamp(ceilingMm - (rows * rowMm), minMm, maxMm);
        AllamPaperV2.Notes(container, title, text, height);
    }

    public static IDocument DepartmentCard(DepartmentCardPaperModel model) => Document.Create(container =>
    {
        // صفحة ١: الكارت نفسه بالتصميم المعتمد + صورة مصغّرة للرسمة.
        container.Page(page =>
        {
            AllamPaper.Setup(page);
            page.Content().Column(column =>
            {
                column.Item().Element(c => AllamPaperV2.Identity(c, model.Company));
                column.Item().Element(c => AllamPaperV2.Title(c, $"كارت {model.DepartmentName}",
                    "SCREEN PRINTING · DEPARTMENT CARD",
                    ("رقم الأمر", $"{model.DepartmentCode}-{model.Number}"),
                    ("التاريخ", model.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)),
                    ("النسخة", "أصل")));

                if (model.Strip.Items.Count > 0)
                    column.Item().Element(c => AllamPaperV2.CellRow(c,
                        model.Strip.Items.Select(item => (item.Label, (string?)item.Value)).ToArray()));

                // الرسمة المصغّرة: صورة صغيرة للتعريف بس — الأصل بالحجم الحقيقي في صفحة الفيلم.
                if (model.Design is { } preview)
                {
                    column.Item().Element(c => AllamPaperV2.Section(c, "00", "الرسمة", "الأصل بالحجم الحقيقي في صفحة الفيلم"));
                    column.Item().Row(row =>
                    {
                        row.ConstantItem(96).Height(30, Unit.Millimetre).Border(0.3f).BorderColor(Colors.Black)
                            .Padding(1.2f, Unit.Millimetre).Element(c =>
                            {
                                if (preview.Image is { Length: > 0 } bytes)
                                    c.Image(bytes).FitArea();
                                else
                                    AllamPaperV2.Caption(c, "مفيش صورة — خطوط فقط");
                            });

                        row.RelativeItem().PaddingRight(4, Unit.Millimetre).Column(col =>
                        {
                            col.Item().Element(c => AllamPaperV2.Rtl(c, preview.Name, 8f, bold: true));
                            col.Item().PaddingTop(0.8f, Unit.Millimetre).Element(c => AllamPaperV2.Caption(c,
                                $"{preview.Code} · نسخة {preview.Version}" +
                                (string.IsNullOrWhiteSpace(preview.ApprovedAt) ? string.Empty : $" · معتمدة {preview.ApprovedAt}")));
                            col.Item().PaddingTop(0.8f, Unit.Millimetre).Element(c => AllamPaperV2.Caption(c,
                                $"المقاس {preview.Size} · {preview.Colors} ألوان" +
                                (string.IsNullOrWhiteSpace(preview.Placement) ? string.Empty : $" · مكان السقوط: {preview.Placement}")));
                        });
                    });
                }

                var section = 1;
                for (var i = 0; i < model.Blocks.Count; i++)
                {
                    var block = model.Blocks[i];
                    if (block.Rows.Count == 0) continue;
                    var title = model.BlockTitles is { Count: > 0 } titles && i < titles.Count
                        ? titles[i]
                        : block.Columns.Count > 0 ? block.Columns[0].Title : string.Empty;
                    column.Item().Element(c => AllamPaperV2.Section(c,
                        section.ToString("00", CultureInfo.InvariantCulture), title));
                    column.Item().Element(c => AllamPaperV2.Table(c, block));
                    section++;
                }

                if (model.Checks.Rows.Count > 0)
                {
                    column.Item().Element(c => AllamPaperV2.Section(c,
                        section.ToString("00", CultureInfo.InvariantCulture), "الفحص"));
                    column.Item().Element(c => AllamPaperV2.Table(c, model.Checks));
                    section++;
                }

                if (!string.IsNullOrWhiteSpace(model.Note))
                    column.Item().Element(c => AllamPaperV2.Notes(c, "ملاحظات القسم", model.Note));

                column.Item().Element(c => AllamPaperV2.SignatureBoxes(c, model.Signatures));
            });

            AllamPaperV2.Footer(page, $"كارت {model.DepartmentName}", $"{model.DepartmentCode}-{model.Number}",
                DateTime.Now.ToString("dd/MM/yyyy · HH:mm", CultureInfo.InvariantCulture), null);
        });

        // صفحة ٢+: الفيلم — التصميم نفسه بالحجم الحقيقي، صفحة لكل لون.
        PaperFilm.AddFilmPages(container, model);
    });

    public static IDocument Voucher(VoucherPaperModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            AllamPaper.Setup(page);
            page.Content().Column(column =>
            {
                column.Item().Element(c => AllamPaperV2.Identity(c, model.Company));

                var isReceipt = model.Title.Contains("قبض", StringComparison.Ordinal);
                column.Item().Element(c => AllamPaperV2.Title(c, model.Title,
                    isReceipt ? "RECEIPT VOUCHER" : "PAYMENT VOUCHER",
                    ("رقم القسيمة", model.Number),
                    ("التاريخ", Day(model.Date))));

                column.Item().Element(c => AllamPaperV2.Section(c, "01", "بيانات القسيمة", model.PaymentMethod));
                column.Item().Element(c => AllamPaperV2.CellRow(c,
                    ("الطرف", model.PartyName),
                    ("طريقة الدفع", model.PaymentMethod),
                    ("الخزينة", model.CashBox)));

                column.Item().PaddingTop(5f, Unit.Millimetre).Row(row =>
                {
                    row.RelativeItem().Element(c => AllamPaperV2.GrandTotal(c, "المبلغ", model.Amount));

                    row.ConstantItem(96, Unit.Millimetre).Column(col =>
                    {
                        col.Item().Element(c => AllamPaperV2.Caption(c, "المبلغ كتابةً"));
                        col.Item().PaddingTop(0.8f, Unit.Millimetre)
                            .Element(c => AllamPaperV2.Rtl(c, model.AmountInWords, 6.6f));
                    });
                });

                column.Item().Element(c => AllamPaperV2.Section(c, "02", "ملاحظات"));
                column.Item().Element(c => NotesFill(c, "ملاحظات", model.Notes, 0, 132f, minMm: 40f));

                column.Item().Element(c => Signatures(c, model.Signatures));
            });

            AllamPaperV2.Footer(page, model.Title, model.Number, Printed(), null);
        });
    });
}
