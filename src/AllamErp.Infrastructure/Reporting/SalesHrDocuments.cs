using System.Globalization;
using AllamErp.Application.Services;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace AllamErp.Infrastructure.Reporting;

/// <summary>سطر عرض سعر إنجليزي.</summary>
public sealed record QuoteEnLine(int LineNo, string Description, decimal Qty, decimal UnitPrice, decimal Discount,
    decimal Net, decimal Vat, decimal Total);

/// <summary>بيانات عرض السعر الإنجليزي (LTR) — للعملاء الأجانب.</summary>
public sealed record QuoteEnPrintModel(CompanyHeader Company, string QuoteNumber, DateOnly QuoteDate,
    DateOnly? ValidUntil, string CustomerName, string? CustomerPhone, IReadOnlyList<QuoteEnLine> Lines,
    decimal Subtotal, decimal DiscountAmount, decimal VatAmount, decimal Total, string? Terms,
    string CurrencySymbol = "EGP");

/// <summary>قسيمة راتب مفصّلة للطباعة.</summary>
public sealed record PayslipDetailPrintModel(CompanyHeader Company, PayslipDetail Payslip);

/// <summary>وصل تحصيل ميداني صغير.</summary>
public sealed record FieldReceiptPrintModel(CompanyHeader Company, string ReceiptNumber, DateOnly Date,
    string RepName, string CustomerName, decimal Amount, string Method, string? Reference);

/// <summary>
/// مستندات القسمين ٧ و٨: عرض سعر إنجليزي LTR (بند ١٣٤)، قسيمة راتب مفصّلة (بند ١٤٦)،
/// ووصل التحصيل الميداني (بند ١٣٩).
/// </summary>
public static class SalesHrDocuments
{
    /// <summary>خط المطبوعات الموحّد (Noto Naskh Arabic). الاسم القديم LatinFont لأنه كان بيلبس عرض السعر الإنجليزي،
    /// بس الورق كله بقى بيطلع بنفس الخط — Noto Naskh فيه الحروف اللاتينية برضه.</summary>
    private static string LatinFont => PdfDocuments.ArabicFont;

    /// <summary>نص عربي من اليمين للشمال بنفس خط المستندات.</summary>
    private static void RtlText(this IContainer container, string text, float size = 10, bool bold = false)
    {
        var span = container.Text(text).FontFamily(PdfDocuments.ArabicFont).FontSize(size)
            .DirectionFromRightToLeft();
        if (bold) span.SemiBold();
    }

    /// <summary>عرض سعر إنجليزي بترتيب LTR وأسماء أصناف إنجليزية.</summary>
    public static IDocument QuoteEn(QuoteEnPrintModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            PageSetup.ApplyA4(page, 28);
            page.DefaultTextStyle(style => style.FontFamily(LatinFont).FontSize(10).DirectionFromLeftToRight());

            page.Header().Column(column =>
            {
                column.Item().Row(row =>
                {
                    row.RelativeItem().Column(col =>
                    {
                        col.Item().Text(model.Company.Name).FontSize(16).SemiBold();
                        if (!string.IsNullOrWhiteSpace(model.Company.Address))
                            col.Item().Text(model.Company.Address).FontSize(9).FontColor(Colors.Grey.Darken2);
                        if (!string.IsNullOrWhiteSpace(model.Company.TaxNumber))
                            col.Item().Text($"Tax No: {model.Company.TaxNumber}").FontSize(9)
                                .FontColor(Colors.Grey.Darken2);
                        if (!string.IsNullOrWhiteSpace(model.Company.Phone))
                            col.Item().Text($"Tel: {model.Company.Phone}").FontSize(9)
                                .FontColor(Colors.Grey.Darken2);
                    });

                    row.ConstantItem(220).Column(col =>
                    {
                        col.Item().AlignRight().Text("QUOTATION").FontSize(16).Bold();
                        col.Item().AlignRight().Text($"No: {model.QuoteNumber}").FontSize(9);
                        col.Item().AlignRight().Text($"Date: {model.QuoteDate:dd/MM/yyyy}").FontSize(9);
                        if (model.ValidUntil is not null)
                            col.Item().AlignRight().Text($"Valid until: {model.ValidUntil:dd/MM/yyyy}").FontSize(9);
                    });
                });

                column.Item().PaddingTop(10).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
                column.Item().PaddingTop(8).Text(text =>
                {
                    text.Span("To: ").SemiBold();
                    text.Span(model.CustomerName);
                    if (!string.IsNullOrWhiteSpace(model.CustomerPhone)) text.Span($"  ·  {model.CustomerPhone}");
                });
            });

            page.Content().PaddingTop(12).Column(column =>
            {
                column.Item().Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(34);
                        columns.RelativeColumn(4);
                        columns.ConstantColumn(58);
                        columns.ConstantColumn(76);
                        columns.ConstantColumn(66);
                        columns.ConstantColumn(76);
                        columns.ConstantColumn(70);
                    });

                    table.Header(header =>
                    {
                        foreach (var title in new[] { "#", "Description", "Qty", "Unit price", "Discount", "Net", "Total" })
                            header.Cell().Padding(5).BorderBottom(1).BorderColor(Colors.Black)
                                .Text(title).FontSize(9).SemiBold();
                    });

                    foreach (var line in model.Lines)
                    {
                        table.Cell().Padding(5).Text(line.LineNo.ToString(CultureInfo.InvariantCulture)).FontSize(9);
                        table.Cell().Padding(5).Text(line.Description).FontSize(9);
                        table.Cell().Padding(5).Text(line.Qty.ToString("0.###", CultureInfo.InvariantCulture)).FontSize(9);
                        table.Cell().Padding(5).Text(line.UnitPrice.ToString("N2", CultureInfo.InvariantCulture)).FontSize(9);
                        table.Cell().Padding(5).Text(line.Discount.ToString("N2", CultureInfo.InvariantCulture)).FontSize(9);
                        table.Cell().Padding(5).Text(line.Net.ToString("N2", CultureInfo.InvariantCulture)).FontSize(9);
                        table.Cell().Padding(5).Text(line.Total.ToString("N2", CultureInfo.InvariantCulture)).FontSize(9);
                    }
                });

                column.Item().PaddingTop(10).AlignRight().Column(totals =>
                {
                    totals.Item().Text($"Subtotal: {(model.Subtotal).ToString("N2", CultureInfo.InvariantCulture)} {model.CurrencySymbol}").FontSize(10);
                    if (model.DiscountAmount > 0m)
                        totals.Item().Text($"Discount: -{(model.DiscountAmount).ToString("N2", CultureInfo.InvariantCulture)} {model.CurrencySymbol}").FontSize(10);
                    totals.Item().Text($"VAT: {(model.VatAmount).ToString("N2", CultureInfo.InvariantCulture)} {model.CurrencySymbol}").FontSize(10);
                    totals.Item().Text($"Total: {(model.Total).ToString("N2", CultureInfo.InvariantCulture)} {model.CurrencySymbol}").FontSize(12).Bold();
                });

                if (!string.IsNullOrWhiteSpace(model.Terms))
                    column.Item().PaddingTop(12).Text($"Terms: {model.Terms}").FontSize(9)
                        .FontColor(Colors.Grey.Darken2);

                column.Item().PaddingTop(24).Row(row =>
                {
                    row.RelativeItem().Text("Prepared by: ....................").FontSize(9);
                    row.RelativeItem().Text("Customer approval: ....................").FontSize(9);
                });
            });

            page.Footer().AlignCenter().Text(text =>
            {
                text.Span("This quotation is generated by ALLAM ERP").FontSize(8).FontColor(Colors.Grey.Medium);
            });
        });
    });

    /// <summary>قسيمة راتب مفصّلة: كل بند ومعه رصيد الإجازات والسلف المتبقي.</summary>
    public static IDocument PayslipDetailed(PayslipDetailPrintModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            page.Size(PageSizes.A5.Landscape());
            page.Margin(20);
            page.DefaultTextStyle(style => style.FontFamily(PdfDocuments.ArabicFont).FontSize(10));

            var payslip = model.Payslip;

            page.Content().ContentFromRightToLeft().Column(column =>
            {
                column.Item().Row(row =>
                {
                    row.RelativeItem().Column(col =>
                    {
                        col.Item().RtlText(model.Company.Name, bold: true);
                        col.Item().RtlText(model.Company.Address, 8);
                    });
                    row.ConstantItem(200).AlignLeft().Column(col =>
                    {
                        col.Item().RtlText("قسيمة راتب مفصّلة", bold: true);
                        col.Item().RtlText($"شهر {payslip.Month}", 9);
                    });
                });

                column.Item().PaddingTop(8).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
                column.Item().PaddingTop(6).RtlText(
                    $"الموظف: {payslip.EmployeeName} ({payslip.EmployeeCode}) · {payslip.Department} · {payslip.JobTitle}");

                column.Item().PaddingTop(8).Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.RelativeColumn(3);
                        columns.ConstantColumn(90);
                        columns.RelativeColumn(3);
                        columns.ConstantColumn(90);
                    });

                    void Pair(string leftLabel, decimal leftValue, string rightLabel, decimal rightValue)
                    {
                        table.Cell().Padding(3).RtlText(leftLabel, 9);
                        table.Cell().Padding(3).RtlText(leftValue.ToString("N2", CultureInfo.InvariantCulture), 9);
                        table.Cell().Padding(3).RtlText(rightLabel, 9);
                        table.Cell().Padding(3).RtlText(rightValue.ToString("N2", CultureInfo.InvariantCulture), 9);
                    }

                    Pair("الأساسي", payslip.Base, "بالقطعة", payslip.Piecework);
                    Pair("إضافي", payslip.Overtime, "بدلات", payslip.Allowance);
                    Pair("مكافآت", payslip.Bonus, "إجمالي قبل الخصم", payslip.Gross);
                    Pair("خصم غياب", payslip.Absence, "جزاءات", payslip.Penalty);
                    Pair("خصم سلف", payslip.Loan, "ضريبة كسب العمل", payslip.IncomeTax);
                    Pair("تأمينات (حصة العامل)", payslip.EmployeeInsurance, "تأمينات (حصة الشركة)", payslip.EmployerInsurance);
                    Pair("رصيد الإجازات المتاح", payslip.LeaveAvailable, "سلف متبقية", payslip.LoanRemaining);
                });

                column.Item().PaddingTop(10).RtlText($"الصافي المستحق: {(payslip.Net).ToString("N2", CultureInfo.InvariantCulture)}", bold: true);
                if (payslip.Disbursed > 0m)
                    column.Item().RtlText($"المصروف: {(payslip.Disbursed).ToString("N2", CultureInfo.InvariantCulture)}", 9);

                column.Item().PaddingTop(18).Row(row =>
                {
                    row.RelativeItem().RtlText("توقيع الموظف: ....................", 9);
                    row.RelativeItem().RtlText("توقيع الحسابات: ....................", 9);
                });
            });
        });
    });

    /// <summary>وصل قبض صغير للتحصيل الميداني — يتطبع في الشارع.</summary>
    public static IDocument FieldReceipt(FieldReceiptPrintModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            page.Size(PageSizes.A6.Landscape());
            page.Margin(14);
            page.DefaultTextStyle(style => style.FontFamily(PdfDocuments.ArabicFont).FontSize(10));

            page.Content().ContentFromRightToLeft().Column(column =>
            {
                column.Item().RtlText(model.Company.Name, bold: true);
                column.Item().RtlText("وصل تحصيل ميداني", bold: true);
                column.Item().PaddingTop(6).RtlText($"رقم: {model.ReceiptNumber} · {model.Date:dd/MM/yyyy}");
                column.Item().RtlText($"العميل: {model.CustomerName}");
                column.Item().RtlText($"المندوب: {model.RepName}");
                column.Item().RtlText($"المبلغ: {(model.Amount).ToString("N2", CultureInfo.InvariantCulture)} ({model.Method})", bold: true);
                if (!string.IsNullOrWhiteSpace(model.Reference))
                    column.Item().RtlText($"المرجع: {model.Reference}");
                column.Item().PaddingTop(16).RtlText("توقيع المستلم: ....................", 9);
            });
        });
    });
}
