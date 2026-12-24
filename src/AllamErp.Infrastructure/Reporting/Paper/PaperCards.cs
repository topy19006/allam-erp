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
                column.Item().Element(c => AllamPaper.Header(c, model.Company, "أمر شغل", model.Number, model.Date));
                column.Item().Element(c => AllamPaper.NumberStrip(c, model.Strip));

                column.Item().Row(row =>
                {
                    row.RelativeItem().Column(col =>
                    {
                        col.Item().Element(c => AllamPaper.Rtl(c, $"العميل: {model.CustomerName}", 9.5f, bold: true));
                        if (!string.IsNullOrWhiteSpace(model.OrderReference))
                            col.Item().Element(c => AllamPaper.Rtl(c, $"مرجع العميل: {AllamPaper.Ltr(model.OrderReference!)}", 8.5f));
                    });
                    row.ConstantItem(180).Column(col =>
                    {
                        if (model.DeliveryDate is { } due)
                            col.Item().Element(c => AllamPaper.Rtl(c, $"التسليم: {AllamPaper.Ltr(due.ToString("yyyy-MM-dd"))}", 8.5f, bold: true));
                    });
                });

                column.Item().Element(c => AllamPaper.Section(c, "بيانات الأمر"));
                column.Item().Element(c => AllamPaper.Table(c, model.OrderFacts));

                if (model.Operations.Rows.Count > 0)
                {
                    column.Item().Element(c => AllamPaper.Section(c, "خط سير التشغيل"));
                    column.Item().Element(c => AllamPaper.Table(c, model.Operations));
                }

                if (model.Materials.Rows.Count > 0)
                {
                    column.Item().Element(c => AllamPaper.Section(c, "الخامات"));
                    column.Item().Element(c => AllamPaper.Table(c, model.Materials));
                }

                if (!string.IsNullOrWhiteSpace(model.Notes))
                {
                    column.Item().Element(c => AllamPaper.Section(c, "ملاحظات"));
                    column.Item().Element(c => AllamPaper.Rtl(c, model.Notes!, 8.5f));
                }

                column.Item().Element(c => AllamPaper.Signatures(c, model.Signatures));
            });
            AllamPaper.Footer(page, model.FooterNote, DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
        });
    });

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

                column.Item().Extend();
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
                column.Item().Element(c => AllamPaper.Header(c, model.Company, model.Title, model.Number, model.Date));

                column.Item().PaddingTop(10).Row(row =>
                {
                    row.RelativeItem().Column(col =>
                    {
                        col.Item().Element(c => AllamPaper.Rtl(c, $"الطرف: {model.PartyName}", 10f, bold: true));
                        col.Item().Element(c => AllamPaper.Rtl(c, $"طريقة الدفع: {model.PaymentMethod}", 8.5f));
                        col.Item().Element(c => AllamPaper.Rtl(c, $"الخزينة: {model.CashBox}", 8.5f));
                    });
                    row.ConstantItem(200).Column(col =>
                    {
                        col.Item().Element(c => AllamPaper.Rtl(c, $"المبلغ: {model.Amount.ToString("N2")}", 13f, bold: true));
                        col.Item().Element(c => AllamPaper.Rtl(c, model.AmountInWords, 8f));
                    });
                });

                if (!string.IsNullOrWhiteSpace(model.Notes))
                {
                    column.Item().Element(c => AllamPaper.Section(c, "ملاحظات"));
                    column.Item().Element(c => AllamPaper.Rtl(c, model.Notes!, 8.5f));
                }

                column.Item().Element(c => AllamPaper.Signatures(c, model.Signatures));
            });
            AllamPaper.Footer(page, model.FooterNote, DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
        });
    });
}
