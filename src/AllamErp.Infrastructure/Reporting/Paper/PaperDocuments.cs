using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace AllamErp.Infrastructure.Reporting.Paper;

/// <summary>
/// مستندات الورق المطبوع. كلها A4، أسود فقط، وكل نص ورقم جاي من البيانات أو محسوب —
/// مفيش حاجة مثبتة في التصميم.
/// </summary>
public static class PaperDocuments
{
    /// <summary>الفاتورة الضريبية — صفحة واحدة، والمبلغ كتابةً وخانات التوقيع من الإعدادات.</summary>
    public static IDocument Invoice(InvoicePaperModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            AllamPaper.Setup(page);

            page.Content().Column(column =>
            {
                column.Item().Element(c =>
                    AllamPaper.Header(c, model.Company, "فاتورة ضريبية", model.Number, model.Date));

                column.Item().PaddingTop(8).Row(row =>
                {
                    row.RelativeItem().Column(col =>
                    {
                        col.Item().Element(c => AllamPaper.Rtl(c, $"العميل: {model.CustomerName}", 9.5f, bold: true));
                        if (!string.IsNullOrWhiteSpace(model.CustomerTaxId))
                            col.Item().Element(c => AllamPaper.Rtl(c, $"رقم ضريبي: {AllamPaper.Ltr(model.CustomerTaxId!)}", 8.5f));
                        if (!string.IsNullOrWhiteSpace(model.CustomerPhone))
                            col.Item().Element(c => AllamPaper.Rtl(c, $"تليفون: {AllamPaper.Ltr(model.CustomerPhone!)}", 8.5f));
                        if (!string.IsNullOrWhiteSpace(model.CustomerAddress))
                            col.Item().Element(c => AllamPaper.Rtl(c, model.CustomerAddress!, 8.5f));
                    });

                    row.ConstantItem(170).Column(col =>
                    {
                        if (!string.IsNullOrWhiteSpace(model.OrderNo))
                            col.Item().Element(c => AllamPaper.Rtl(c, $"أمر شغل: {AllamPaper.Ltr(model.OrderNo!)}", 8.5f));
                        if (model.DueDate is { } due)
                            col.Item().Element(c => AllamPaper.Rtl(c, $"الاستحقاق: {AllamPaper.Ltr(due.ToString("yyyy-MM-dd"))}", 8.5f));
                        col.Item().Element(c => AllamPaper.Rtl(c, $"المتبقي: {Money(model.Total - model.Paid)}", 9f, bold: true));
                    });
                });

                column.Item().PaddingTop(10).Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(26);
                        columns.RelativeColumn(3);
                        columns.ConstantColumn(52);
                        columns.ConstantColumn(66);
                        columns.ConstantColumn(72);
                    });

                    table.Header(header =>
                    {
                        foreach (var title in new[] { "#", "البيان", "الكمية", "سعر الوحدة", "الإجمالي" })
                        {
                            header.Cell()
                                .BorderBottom(0.6f).BorderColor(Colors.Black)
                                .PaddingBottom(3).PaddingTop(3)
                                .Element(c => AllamPaper.Rtl(c, title, 8.5f, bold: true));
                        }
                    });

                    var index = 1;
                    foreach (var line in model.Lines)
                    {
                        table.Cell().PaddingTop(3).Element(c => AllamPaper.Rtl(c, index.ToString(), 9f));
                        table.Cell().PaddingTop(3).Element(c => AllamPaper.Rtl(c, line.Description, 9f));
                        table.Cell().PaddingTop(3).Element(c => AllamPaper.Rtl(c, line.Qty.ToString("0.###"), 9f));
                        table.Cell().PaddingTop(3).Element(c => AllamPaper.Rtl(c, Money(line.UnitPrice), 9f));
                        table.Cell().PaddingTop(3).Element(c => AllamPaper.Rtl(c, Money(line.Total), 9f));
                        index++;
                    }
                });

                column.Item().PaddingTop(10).Row(row =>
                {
                    row.RelativeItem().Column(col =>
                    {
                        col.Item().Element(c => AllamPaper.Rtl(c, $"المبلغ كتابةً: {model.AmountInWords}", 8.5f));
                        if (!string.IsNullOrWhiteSpace(model.Terms))
                            col.Item().PaddingTop(4).Element(c => AllamPaper.Rtl(c, model.Terms!, 8f));
                    });

                    row.ConstantItem(210).Column(col =>
                    {
                        col.Item().Element(c => AllamPaper.Rtl(c, $"الإجمالي قبل الضريبة: {Money(model.Subtotal)}", 8.5f));
                        col.Item().Element(c => AllamPaper.Rtl(c, $"ضريبة {model.VatRate:0.##}%: {Money(model.Vat)}", 8.5f));
                        col.Item().PaddingTop(2).Element(c => AllamPaper.Rtl(c, $"الإجمالي: {Money(model.Total)}", 10f, bold: true));
                        col.Item().Element(c => AllamPaper.Rtl(c, $"المدفوع: {Money(model.Paid)}", 8.5f));
                        col.Item().Element(c => AllamPaper.Rtl(c, $"المتبقي: {Money(model.Total - model.Paid)}", 8.5f));
                    });
                });

                column.Item().Element(c => AllamPaper.Signatures(c, model.Signatures));
            });

            AllamPaper.Footer(page, model.FooterNote, DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
        });
    });

    private static string Money(decimal value) => value.ToString("N2");
}
