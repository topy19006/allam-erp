using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace AllamErp.Infrastructure.Reporting;

public sealed record PartyStatementPrintRow(DateOnly Date, string Document, string Description, decimal Debit,
    decimal Credit, decimal Balance);

public sealed record PartyStatementPrintModel(CompanyHeader Company, string Title, string PartyName, string PartyCode,
    DateOnly From, DateOnly To, decimal OpeningBalance, IReadOnlyList<PartyStatementPrintRow> Rows,
    decimal TotalDebit, decimal TotalCredit, decimal ClosingBalance, string CurrencySymbol = "ج.م");

public sealed record ThermalReceiptPrintModel(CompanyHeader Company, string InvoiceNumber, DateOnly Date,
    string CustomerName, IReadOnlyList<InvoicePrintLine> Lines,
    // مجموع البنود قبل الضريبة وقبل خصم الفاتورة (كل بند = كمية × سعر − خصم البند)
    decimal Subtotal,
    // خصم الفاتورة شامل الضريبة = (قبل الضريبة + الضريبة) − الإجمالي بعد الخصم
    decimal Discount, decimal Total,
    decimal Paid, decimal Remaining, string? Terms, string CurrencySymbol = "ج.م",
    // ض.ق.م محسوبة على صافي البنود قبل خصم الفاتورة، بنسبة كل بند
    decimal VatAmount = 0m,
    // نسبة ض.ق.م المعروضة (من الفاتورة/الإعدادات). صفر = معفى أو نسبة متنوعة
    decimal VatRatePct = 0m,
    // الإضافات (نولون/خدمة). قاعدة النظام: Total = Subtotal + Addition + Vat.
    decimal AdditionAmount = 0m);

/// <summary>
/// قوالب طباعة المبيعات والعملاء: كشف حساب الطرف على A4، وإيصال حراري ٨٠ مم للعميل اللي بياخد بضاعة فورًا.
/// </summary>
public static class SalesDocuments
{
    /// <summary>خط المطبوعات الموحّد (Noto Naskh Arabic) — مفيش مستند بيطلع بخط تاني.</summary>
    private static string ArabicFont => PdfDocuments.ArabicFont;

    static SalesDocuments()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        QuestPDF.Settings.UseSystemFonts = true;
    }

    private static void Header(IContainer container, CompanyHeader company, string title, string reference)
    {
        container.ContentFromRightToLeft().Column(column =>
        {
            column.Item().Row(row =>
            {
                row.RelativeItem().Column(col =>
                {
                    col.Item().Text(company.Name).FontFamily(ArabicFont).FontSize(16).SemiBold()
                        .FontColor(Colors.Black);
                    if (!string.IsNullOrWhiteSpace(company.Address))
                        col.Item().Text(company.Address).FontFamily(ArabicFont).FontSize(9);
                    if (!string.IsNullOrWhiteSpace(company.TaxNumber))
                        col.Item().Text($"الرقم الضريبي: {PdfDocuments.Isolate(company.TaxNumber)}").FontFamily(ArabicFont).FontSize(9);
                    if (!string.IsNullOrWhiteSpace(company.Phone))
                        col.Item().Text($"ت: {PdfDocuments.Isolate(company.Phone)}").FontFamily(ArabicFont).FontSize(9);
                });
                row.ConstantItem(200).Column(col =>
                {
                    col.Item().AlignLeft().Text(title).FontFamily(ArabicFont).FontSize(13).Bold();
                    col.Item().AlignLeft().Text(reference).FontFamily(ArabicFont).FontSize(9)
                        .FontColor(Colors.Grey.Darken2);
                });
            });
            column.Item().PaddingTop(6).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
        });
    }

    /// <summary>
    /// مبلغ في كشف الحساب. السالب بيتعزل LTR عشان علامة الناقص تفضل على شمال الرقم —
    /// من غير العزل بتطلع «1,500.00-» في نص عربي.
    /// </summary>
    private static string Money(decimal value) =>
        value < 0m ? "\u2066" + value.ToString("N2", CultureInfo.InvariantCulture) + "\u2069"
                   : value.ToString("N2", CultureInfo.InvariantCulture);

    /// <summary>
    /// رصيد بالاتجاه الصريح: الموجب «عليه» (مدين للشركة) والسالب «له» (دائن له).
    /// قبل كده كان بيطبع «-1,980.00» — عميل بياخد ورقة برقم سالب مش هيفهمها، ومحاسب
    /// ممكن يقيّدها في الاتجاه الغلط. الرقم نفسه ما بيتغيّرش، اللي بيتغيّر إن معناه بقى مكتوب.
    /// </summary>
    private static string Balance(decimal value, string currency) =>
        value == 0m ? $"0.00 {currency}"
        : $"{Math.Abs(value).ToString("N2", CultureInfo.InvariantCulture)} {currency} {(value < 0m ? "له" : "عليه")}";

    public static IDocument PartyStatement(PartyStatementPrintModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            PageSetup.ApplyA4(page, 24);
            page.DefaultTextStyle(style => style.FontFamily(ArabicFont).FontSize(9).DirectionFromRightToLeft());

            page.Header().Element(header => Header(header, model.Company, model.Title, $"{model.PartyName} — {model.PartyCode}"));

            page.Content().ContentFromRightToLeft().PaddingTop(10).Column(column =>
            {
                column.Item().PaddingBottom(6).Text(text =>
                {
                    text.Span($"من {model.From:dd/MM/yyyy} إلى {model.To:dd/MM/yyyy}   ·   ").FontSize(9);
                    text.Span($"الرصيد الافتتاحي: {Balance(model.OpeningBalance, model.CurrencySymbol)}").FontSize(9);
                });

                column.Item().Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(62);
                        columns.ConstantColumn(92);
                        columns.RelativeColumn();
                        columns.ConstantColumn(66);
                        columns.ConstantColumn(66);
                        columns.ConstantColumn(72);
                    });

                    table.Header(header =>
                    {
                        foreach (var caption in new[] { "التاريخ", "المستند", "البيان", "مدين", "دائن", "الرصيد" })
                            header.Cell().Padding(4).BorderBottom(1).BorderColor(Colors.Black)
                                .Text(caption).FontFamily(ArabicFont).FontSize(9).Bold();
                    });

                    foreach (var row in model.Rows)
                    {
                        table.Cell().Padding(4).Text(row.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)).FontFamily(ArabicFont).FontSize(8);
                        table.Cell().Padding(4).Text(row.Document).FontFamily(ArabicFont).FontSize(8);
                        table.Cell().Padding(4).Text(row.Description).FontFamily(ArabicFont).FontSize(8);
                        table.Cell().Padding(4).AlignLeft().Text(Money(row.Debit)).FontFamily(ArabicFont).FontSize(8);
                        table.Cell().Padding(4).AlignLeft().Text(Money(row.Credit)).FontFamily(ArabicFont).FontSize(8);
                        table.Cell().Padding(4).AlignLeft().Text(Balance(row.Balance, model.CurrencySymbol)).FontFamily(ArabicFont).FontSize(8);
                    }
                });

                column.Item().PaddingTop(10).AlignLeft().Text(text =>
                {
                    text.Span($"إجمالي مدين: {Money(model.TotalDebit)}   ·   إجمالي دائن: {Money(model.TotalCredit)}   ·   ")
                        .FontSize(10);
                    text.Span($"الرصيد الختامي: {Balance(model.ClosingBalance, model.CurrencySymbol)}")
                        .FontSize(10).Bold();
                });
            });

            page.Footer().AlignCenter().Text(text =>
            {
                text.Span("صفحة ").FontFamily(ArabicFont).FontSize(8);
                text.CurrentPageNumber().FontSize(8);
                text.Span(" من ").FontFamily(ArabicFont).FontSize(8);
                text.TotalPages().FontSize(8);
            });
        });
    });

    /// <summary>
    /// إيصال حراري ٨٠ مم — تخطيط الورق الضيق: اسم الصنف سطر كامل لوحده، وتحته سطر الحساب
    /// «الكمية × السعر = الإجمالي»، والإجماليات تحت بعض بعنوان يمين ورقم شمال وسطر فاصل بينها.
    /// (التخطيط القديم كان بيحط الاسم في عمود بين عمودين ثابتين ٣٨+٤٢ مم على ورق ٨٠ مم،
    /// فالسطر كان بيتكسر على سطرين والأرقام تطلع في مكانها غلط.)
    /// </summary>
    public static IDocument ThermalReceipt(ThermalReceiptPrintModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            page.ContinuousSize(80, Unit.Millimetre);
            page.Margin(2.5f);
            page.DefaultTextStyle(style => style.FontFamily(ArabicFont).FontSize(7).DirectionFromRightToLeft());

            page.Content().ContentFromRightToLeft().Column(column =>
            {
                column.Item().AlignCenter().Text(model.Company.Name).FontFamily(ArabicFont).FontSize(10).Bold();
                if (!string.IsNullOrWhiteSpace(model.Company.TaxNumber))
                    column.Item().AlignCenter().Text($"الرقم الضريبي: {PdfDocuments.Isolate(model.Company.TaxNumber)}")
                        .FontFamily(ArabicFont).FontSize(6.5f);
                if (!string.IsNullOrWhiteSpace(model.Company.Phone))
                    column.Item().AlignCenter().Text($"ت: {PdfDocuments.Isolate(model.Company.Phone)}")
                        .FontFamily(ArabicFont).FontSize(6.5f);

                column.Item().PaddingVertical(3).LineHorizontal(1).LineColor(Colors.Grey.Medium);
                column.Item().Text($"فاتورة {PdfDocuments.Isolate(model.InvoiceNumber)} — {model.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}").FontSize(7);
                column.Item().Text(model.CustomerName).FontSize(7).Bold();
                column.Item().PaddingVertical(2).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);

                foreach (var line in model.Lines)
                {
                    column.Item().PaddingTop(1).Text(line.Description).FontFamily(ArabicFont).FontSize(7).Bold();
                    // الحساب معزول LTR عشان «120 × 185.00 = 25,530.00» مايتقلبش جوه سطر عربي
                    column.Item().AlignLeft().Text(PdfDocuments.Isolate(
                            $"{line.Qty.ToString("N0", CultureInfo.InvariantCulture)} × {Money(line.UnitPrice)} = {Money(line.Net + line.Vat)}"))
                        .FontFamily(ArabicFont).FontSize(6.5f);
                }

                column.Item().PaddingVertical(2).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
                // سلّم الحساب: مجموع البنود + الضريبة = الإجمالي قبل الخصم، وناقص الخصم
                // (شامل ضريبته) = الإجمالي بعد الخصم. كل رقم هنا جاي من الفاتورة نفسها
                // أو فرق بين رقمين مطبوعين، فالعميل يقدر يطرح بالآلة ويطلع على اللي تحته.
                // نفس حساب الفاتورة A4 بالحرف — من نفس المساعد، عشان الورقتين ما يختلفوش
                // على رقم واحد لنفس الفاتورة.
                var beforeDiscount = AllamErp.Infrastructure.Reporting.Paper.PaperMoney
                    .Breakdown(model.Subtotal, model.VatAmount, model.AdditionAmount, model.Total,
                        model.Discount, model.VatRatePct).PreTotal;
                if (model.VatAmount > 0m)
                {
                    TotalLine("المجموع قبل الضريبة", Money(model.Subtotal), 7);
                    if (model.AdditionAmount > 0m)
                    {
                        TotalLine("إضافات", Money(model.AdditionAmount), 7);
                    }
                    // عزل LTR للنسبة: من غيره «15٪» بترسم «٪15» (علامة النسبة محايدة اتجاهيًا).
                    TotalLine(model.VatRatePct > 0m
                            ? "ض.ق.م " + PdfDocuments.Isolate(model.VatRatePct.ToString("0.##", CultureInfo.InvariantCulture) + "٪")
                            : "ض.ق.م",
                        Money(model.VatAmount), 7);
                }
                TotalLine(model.Discount > 0m ? "الإجمالي قبل الخصم" : "الإجمالي",
                    Money(beforeDiscount), 9, bold: true);
                if (model.Discount > 0m)
                {
                    TotalLine("الخصم شامل الضريبة", Money(model.Discount), 7);
                    TotalLine("الإجمالي بعد الخصم", Money(model.Total), 9, bold: true);
                }
                TotalLine("المدفوع", Money(model.Paid), 7);
                TotalLine("المتبقي", Money(model.Remaining), 7);

                if (!string.IsNullOrWhiteSpace(model.Terms))
                {
                    column.Item().PaddingTop(4).Text(model.Terms).FontFamily(ArabicFont).FontSize(6.5f);
                }

                column.Item().PaddingTop(5).AlignCenter().Text("شكرًا لتعاملكم معنا").FontFamily(ArabicFont).FontSize(7);

                // العملة بتتضاف هنا لكل سطر فيه مبلغ — قبل كده كانت على سطرين بس،
                // فالإيصال الواحد كان فيه أرقام بعملة وأرقام من غيرها.
                void TotalLine(string label, string value, float size, bool bold = false)
                {
                    value = value + " " + model.CurrencySymbol;
                    column.Item().PaddingTop(1).LineHorizontal(0.5f).LineColor(Colors.Grey.Lighten2);
                    column.Item().Row(row =>
                    {
                        row.RelativeItem().Text(label).FontFamily(ArabicFont).FontSize(size);
                        // ٨٤ مش ٦٦: «10,033,750.05 ج.م» (١٢ خانة + العملة) عند 9pt بخط عريض
                        // ≈ ٨٠pt — على ٦٦ كانت العملة بتنزل سطر لوحدها تحت الإجمالي، فالورقة
                        // تطبع رقم كبير وتحته «ج.م» في سطر تاني.
                        row.ConstantItem(84).AlignLeft().Text(value).FontFamily(ArabicFont).FontSize(size);
                    });
                }
            });
        });
    });
}
