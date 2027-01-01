using System.Globalization;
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
    /// <summary>
    /// الفاتورة الضريبية بالتصميم المعتمد: هوية بعلامة المكعب، أقسام مرقّمة، إجمالي كبير،
    /// سجل الحركات، وخانات توقيع وختم. صفحة A4 واحدة، أسود فقط.
    /// </summary>
    public static IDocument Invoice(InvoicePaperModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            AllamPaper.Setup(page);

            page.Content().Column(column =>
            {
                column.Item().Element(c => AllamPaperV2.Identity(c, model.Company));

                // العنوان بيتغير مع نوع الفاتورة: ضريبية · عادية · معفاة.
                column.Item().Element(c => AllamPaperV2.Title(c,
                    AllamErp.Domain.Entities.InvoiceKinds.TitleAr(model.Kind),
                    AllamErp.Domain.Entities.InvoiceKinds.TitleEn(model.Kind),
                    ("رقم الفاتورة", model.Number),
                    ("التاريخ", model.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)),
                    ("الاستحقاق", model.DueDate?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture))));

                column.Item().Element(c => AllamPaperV2.Section(c, "01", "بيانات العميل والأمر", model.Note));
                column.Item().Element(c => AllamPaperV2.CellRow(c,
                    ("العميل", model.CustomerName),
                    ("كود العميل", model.CustomerCode),
                    ("أمر الشغل", model.OrderNo),
                    ("الكمية", model.QtyTotal > 0 ? $"{model.QtyTotal:0.###} قطعة" : null)));

                // ===== ٠٢ البنود =====
                column.Item().Element(c => AllamPaperV2.Section(c, "02", "البنود",
                    $"{model.Lines.Count} بند · {model.Lines.Sum(l => l.Qty):0.###} قطعة"));

                column.Item().PaddingTop(2).Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(20);
                        columns.RelativeColumn(3);
                        columns.ConstantColumn(58);
                        columns.ConstantColumn(74);
                        columns.ConstantColumn(42);
                        columns.ConstantColumn(52);
                        columns.ConstantColumn(64);
                    });

                    table.Header(header =>
                    {
                        foreach (var (title, numeric) in new[]
                                 {
                                     ("#", true), ("الوصف", false), ("اللون", false), ("المقاسات", false),
                                     ("الكمية", true), ("السعر", true), ("الإجمالي", true)
                                 })
                        {
                            header.Cell().BorderBottom(0.8f).BorderColor(Colors.Black)
                                .PaddingBottom(3).PaddingTop(2)
                                .Element(c => AllamPaperV2.Caption(c, title));
                        }
                    });

                    var index = 1;
                    foreach (var line in model.Lines)
                    {
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                            .Element(c => AllamPaperV2.LtrText(c, index.ToString(CultureInfo.InvariantCulture), 8.5f));
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                            .Element(c => AllamPaperV2.Strong(c, line.Description, 8.5f, rightAligned: true));
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                            .Element(c => AllamPaperV2.Rtl(c, line.Color ?? "—", 8.5f));
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                            .Element(c => AllamPaperV2.LtrText(c, line.Sizes ?? "—", 8.5f));
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                            .Element(c => AllamPaperV2.LtrText(c, line.Qty.ToString("0.###", CultureInfo.InvariantCulture), 8.5f));
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                            .Element(c => AllamPaperV2.LtrText(c, Money(line.UnitPrice), 8.5f));
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                            .Element(c => AllamPaperV2.Strong(c, Money(line.Total), 8.5f, rightAligned: false));
                        index++;
                    }
                });

                // ===== الإجمالي الكبير + المبلغ كتابةً =====
                column.Item().PaddingTop(4).Row(row =>
                {
                    row.RelativeItem().Column(col =>
                    {
                        AllamPaperV2.GrandTotal(col.Item(), "إجمالي الفاتورة", model.Total);
                        col.Item().PaddingTop(3).Element(c => AllamPaperV2.Caption(c, $"المبلغ كتابةً: {model.AmountInWords}"));
                    });

                    row.ConstantItem(200).Column(col =>
                    {
                        // نفس سلّم الإيصال الحراري: كل رقم مطبوع يقدر العميل يطرحه ويطلع على اللي تحته.
                        // من غير خصم: قبل الضريبة + الضريبة = الإجمالي.
                        // مع خصم: قبل الضريبة + الضريبة = الإجمالي قبل الخصم، وناقص الخصم = الإجمالي.
                        var beforeDiscount = model.Subtotal + model.Vat + model.DiscountWithVat;
                        TotalsLine(col, "قبل الضريبة", Money(model.Subtotal));
                        TotalsLine(col, $"ضريبة {model.VatRate.ToString("0.##", CultureInfo.InvariantCulture)}٪", Money(model.Vat));
                        if (model.DiscountWithVat > 0m)
                        {
                            TotalsLine(col, "الإجمالي قبل الخصم", Money(beforeDiscount));
                            TotalsLine(col, "الخصم شامل الضريبة", Money(model.DiscountWithVat));
                        }
                        TotalsLine(col, "الإجمالي", Money(model.Total), bold: true);
                        TotalsLine(col, "المدفوع", Money(model.Paid));
                        if (model.Credited > 0m)
                        {
                            TotalsLine(col, "مرتجعات (إشعارات دائنة)", Money(model.Credited));
                        }
                        // المتبقي = الإجمالي − المدفوع − الإشعارات الدائنة، نفس قاعدة InvoiceDetail.Remaining.
                        TotalsLine(col, "المتبقي", Money(model.Total - model.Paid - model.Credited), bold: true);
                    });
                });

                // ===== ٠٣ السداد =====
                var bank = model.Company.Bank.FirstOrDefault();
                column.Item().Element(c => AllamPaperV2.Section(c, "03", "السداد"));
                column.Item().Element(c => AllamPaperV2.FactRows(c,
                    ("البنك", bank?.Bank),
                    ("رقم الحساب", string.IsNullOrWhiteSpace(bank?.Account) ? null : AllamPaper.Ltr(bank!.Account!)),
                    ("IBAN", string.IsNullOrWhiteSpace(bank?.Iban) ? null : AllamPaper.Ltr(bank!.Iban!))));

                if (model.Terms is { Length: > 0 })
                    column.Item().PaddingTop(2).Element(c => AllamPaperV2.Caption(c, $"شروط: {model.Terms}"));

                // ===== ٠٤ الحركات على الفاتورة =====
                column.Item().Element(c => AllamPaperV2.Section(c, "04", "الحركات على الفاتورة", "كل دفعة ومرجعها"));
                column.Item().Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(58);
                        columns.RelativeColumn(3);
                        columns.ConstantColumn(84);
                        columns.ConstantColumn(62);
                        columns.ConstantColumn(62);
                        columns.ConstantColumn(66);
                    });

                    table.Header(header =>
                    {
                        foreach (var title in new[] { "التاريخ", "البيان", "المرجع", "مدين", "دائن", "المتبقي" })
                            header.Cell().BorderBottom(0.8f).BorderColor(Colors.Black).PaddingBottom(3).PaddingTop(2)
                                .Element(c => AllamPaperV2.Caption(c, title));
                    });

                    table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                        .Element(c => AllamPaperV2.LtrText(c, model.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), 8f));
                    table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                        .Element(c => AllamPaperV2.Rtl(c, $"فاتورة {model.Number}", 8f));
                    table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                        .Element(c => AllamPaperV2.LtrText(c, model.OrderNo ?? "—", 8f));
                    table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                        .Element(c => AllamPaperV2.LtrText(c, Money(model.Total), 8f));
                    table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                        .Element(c => AllamPaperV2.LtrText(c, "—", 8f));
                    table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                        .Element(c => AllamPaperV2.LtrText(c, Money(model.Total), 8f));

                    foreach (var payment in model.Payments ?? Array.Empty<InvoicePaymentRow>())
                    {
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                            .Element(c => AllamPaperV2.LtrText(c, payment.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), 8f));
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                            .Element(c => AllamPaperV2.Rtl(c, payment.Statement, 8f));
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                            .Element(c => AllamPaperV2.LtrText(c, payment.Reference ?? "—", 8f));
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                            .Element(c => AllamPaperV2.LtrText(c, "—", 8f));
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                            .Element(c => AllamPaperV2.LtrText(c, Money(payment.Credit), 8f));
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2.4f).PaddingBottom(2.4f)
                            .Element(c => AllamPaperV2.Strong(c, Money(payment.Balance), 8f, rightAligned: false));
                    }

                });

                // ===== ٠٥ التسليم =====
                column.Item().Element(c => AllamPaperV2.Section(c, "05", "التسليم", "من أمر البيع"));
                column.Item().Element(c => AllamPaperV2.CellRow(c,
                    ("مكان التسليم", model.DeliveryPlace ?? model.CustomerAddress),
                    ("تاريخ التسليم", model.DeliveryDate?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)),
                    ("عدد الكراتين", model.Cartons?.ToString(CultureInfo.InvariantCulture)),
                    ("المندوب", model.DeliveryRep)));

                column.Item().Element(c => AllamPaperV2.Notes(c, "ملاحظات", null, 12f));

                column.Item().Element(c => AllamPaperV2.SignatureBoxes(c, model.Signatures));
            });

            AllamPaperV2.Footer(page,
                AllamErp.Domain.Entities.InvoiceKinds.TitleAr(model.Kind),
                AllamErp.Domain.Entities.InvoiceKinds.TitleEn(model.Kind),
                DateTime.Now.ToString("dd/MM/yyyy · HH:mm", CultureInfo.InvariantCulture), model.IssuedBy);
        });
    });

    private static void TotalsLine(ColumnDescriptor column, string label, string value, bool bold = false)
    {
        column.Item().PaddingTop(2).Row(row =>
        {
            row.RelativeItem().Element(c => AllamPaperV2.Caption(c, label));
            row.ConstantItem(90).AlignLeft().Element(c => AllamPaperV2.LtrText(c, value, bold ? 9.5f : 8.5f, bold));
        });
    }

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
}
