using QuestPDF.Fluent;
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

/// <summary>كارت قسم (سلك سكرين أو خياطة): هوية القسم، شريط أرقام، جدول الألوان/المقاسات، الفحص، التوقيعات.</summary>
public sealed record DepartmentCardPaperModel(
    PaperCompany Company,
    string DepartmentName,
    string DepartmentCode,
    string Number,
    DateOnly Date,
    PaperStrip Strip,
    IReadOnlyList<PaperTable> Blocks,
    PaperTable Checks,
    string? Note,
    IReadOnlyList<PaperSignature> Signatures,
    string FooterNote);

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
        container.Page(page =>
        {
            AllamPaper.Setup(page);
            page.Content().Column(column =>
            {
                column.Item().Row(row =>
                {
                    row.RelativeItem().Column(col =>
                    {
                        col.Item().Element(c => AllamPaper.Strong(c, model.Company.Name, 13f, rightAligned: true));
                        col.Item().Element(c => AllamPaper.Rtl(c, $"كارت {model.DepartmentName}", 10.5f, bold: true));
                    });
                    row.ConstantItem(170).Column(col =>
                    {
                        col.Item().Element(c => AllamPaper.Rtl(c, $"{model.DepartmentCode}-{model.Number}", 11f, bold: true));
                        col.Item().Element(c => AllamPaper.Rtl(c, AllamPaper.Ltr(model.Date.ToString("yyyy-MM-dd")), 8.5f));
                    });
                });
                AllamPaper.Rule(column.Item());

                column.Item().Element(c => AllamPaper.NumberStrip(c, model.Strip));

                foreach (var block in model.Blocks)
                {
                    if (block.Rows.Count == 0) continue;
                    column.Item().Element(c => AllamPaper.Section(c, block.Columns.Count > 0 ? block.Columns[0].Title : string.Empty));
                    column.Item().Element(c => AllamPaper.Table(c, block));
                }

                if (model.Checks.Rows.Count > 0)
                {
                    column.Item().Element(c => AllamPaper.Section(c, "الفحص"));
                    column.Item().Element(c => AllamPaper.Table(c, model.Checks));
                }

                if (!string.IsNullOrWhiteSpace(model.Note))
                    column.Item().Element(c => AllamPaper.Rtl(c, model.Note!, 8f));

                column.Item().Element(c => AllamPaper.Signatures(c, model.Signatures));
            });
            AllamPaper.Footer(page, model.FooterNote, DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
        });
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
