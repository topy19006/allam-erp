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
    string CustomerName, IReadOnlyList<InvoicePrintLine> Lines, decimal Subtotal, decimal Discount, decimal Total,
    decimal Paid, decimal Remaining, string? Terms, string CurrencySymbol = "ج.م");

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
                    text.Span($"الرصيد الافتتاحي: {Money(model.OpeningBalance)} {model.CurrencySymbol}").FontSize(9);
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
                        table.Cell().Padding(4).AlignLeft().Text(Money(row.Balance)).FontFamily(ArabicFont).FontSize(8);
                    }
                });

                column.Item().PaddingTop(10).AlignLeft().Text(text =>
                {
                    text.Span($"إجمالي مدين: {Money(model.TotalDebit)}   ·   إجمالي دائن: {Money(model.TotalCredit)}   ·   ")
                        .FontSize(10);
                    text.Span($"الرصيد الختامي: {Money(model.ClosingBalance)} {model.CurrencySymbol}")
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

    /// <summary>إيصال حراري ٨٠ مم على طابعة الإيصالات.</summary>
    public static IDocument ThermalReceipt(ThermalReceiptPrintModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            page.ContinuousSize(80, Unit.Millimetre);
            page.Margin(4);
            page.DefaultTextStyle(style => style.FontFamily(ArabicFont).FontSize(8).DirectionFromRightToLeft());

            page.Content().ContentFromRightToLeft().Column(column =>
            {
                column.Item().AlignCenter().Text(model.Company.Name).FontFamily(ArabicFont).FontSize(11).Bold();
                if (!string.IsNullOrWhiteSpace(model.Company.TaxNumber))
                    column.Item().AlignCenter().Text($"الرقم الضريبي: {PdfDocuments.Isolate(model.Company.TaxNumber)}")
                        .FontFamily(ArabicFont).FontSize(7);
                if (!string.IsNullOrWhiteSpace(model.Company.Phone))
                    column.Item().AlignCenter().Text($"ت: {PdfDocuments.Isolate(model.Company.Phone)}").FontFamily(ArabicFont).FontSize(7);

                column.Item().PaddingVertical(4).LineHorizontal(1).LineColor(Colors.Grey.Medium);
                column.Item().Text($"فاتورة {model.InvoiceNumber} — {model.Date:dd/MM/yyyy}").FontSize(8);
                column.Item().Text(model.CustomerName).FontSize(8).Bold();
                column.Item().PaddingVertical(3).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);

                foreach (var line in model.Lines)
                {
                    column.Item().Row(row =>
                    {
                        row.RelativeItem().Text(line.Description).FontFamily(ArabicFont).FontSize(7);
                        row.ConstantItem(38).AlignLeft().Text($"{(line.Qty).ToString("N0", CultureInfo.InvariantCulture)} × {Money(line.UnitPrice)}")
                            .FontFamily(ArabicFont).FontSize(7);
                        row.ConstantItem(42).AlignLeft().Text(Money(line.Net + line.Vat)).FontFamily(ArabicFont).FontSize(7);
                    });
                }

                column.Item().PaddingVertical(3).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
                column.Item().Row(row =>
                {
                    row.RelativeItem().Text("الإجمالي").FontFamily(ArabicFont).FontSize(9).Bold();
                    row.ConstantItem(60).AlignLeft().Text($"{Money(model.Total)} {model.CurrencySymbol}")
                        .FontFamily(ArabicFont).FontSize(9).Bold();
                });
                if (model.Discount > 0m)
                {
                    column.Item().Row(row =>
                    {
                        row.RelativeItem().Text("الخصم").FontFamily(ArabicFont).FontSize(8);
                        row.ConstantItem(60).AlignLeft().Text(Money(model.Discount)).FontFamily(ArabicFont).FontSize(8);
                    });
                }
                column.Item().Row(row =>
                {
                    row.RelativeItem().Text("المدفوع").FontFamily(ArabicFont).FontSize(8);
                    row.ConstantItem(60).AlignLeft().Text(Money(model.Paid)).FontFamily(ArabicFont).FontSize(8);
                });
                column.Item().Row(row =>
                {
                    row.RelativeItem().Text("المتبقي").FontFamily(ArabicFont).FontSize(8);
                    row.ConstantItem(60).AlignLeft().Text(Money(model.Remaining)).FontFamily(ArabicFont).FontSize(8);
                });

                if (!string.IsNullOrWhiteSpace(model.Terms))
                {
                    column.Item().PaddingTop(4).Text(model.Terms).FontFamily(ArabicFont).FontSize(7);
                }

                column.Item().PaddingTop(6).AlignCenter().Text("شكرًا لتعاملكم معنا").FontFamily(ArabicFont).FontSize(8);
            });
        });
    });
}
