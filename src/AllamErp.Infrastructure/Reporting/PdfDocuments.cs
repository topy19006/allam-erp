using System.Globalization;
using AllamErp.Domain.Common;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace AllamErp.Infrastructure.Reporting;

/// <summary>Header data shared by every printed document.</summary>
public sealed record CompanyHeader(string Name, string Address, string? TaxNumber, string? Phone)
{
    public static CompanyHeader Default => new("مطبعة علام", "بلبيس - الشرقية", null, null);
}

public sealed record InvoicePrintLine(int LineNo, string Description, decimal Qty, decimal UnitPrice,
    decimal Discount, decimal Net, decimal Vat);

public sealed record InvoicePrintModel(CompanyHeader Company, string InvoiceNumber, DateOnly InvoiceDate,
    string CustomerName, string? CustomerPhone, IReadOnlyList<InvoicePrintLine> Lines, decimal Subtotal,
    decimal DiscountAmount, decimal AdditionAmount, decimal VatAmount, decimal Total, decimal PaidAmount,
    string CurrencySymbol = "ج.م");

public sealed record ReceiptPrintModel(CompanyHeader Company, string VoucherNumber, DateOnly Date,
    string CustomerName, decimal Amount, decimal Allocated, decimal CreditBalance, string? Notes);

public sealed record JobTravelerPrintModel(CompanyHeader Company, string JobNumber, string? DesignName,
    string CustomerName, int QtyRequired, int ColorsCount, int ScreensCount, string? InkType,
    string? PrintLocation, DateOnly CreatedOn, string? Notes);

public sealed record WorkerSlipPrintModel(CompanyHeader Company, string EmployeeName, DateOnly WorkDate,
    string OrderNumber, string Stage, int QtyGood, int QtyDefect, decimal PieceRate, decimal Wage);

public sealed record PayrollSheetLine(string EmployeeName, decimal Base, decimal Piecework, decimal Allowance,
    decimal Deductions, decimal Net);

public sealed record PayrollSheetPrintModel(CompanyHeader Company, string Month, IReadOnlyList<PayrollSheetLine> Lines,
    decimal TotalNet);

public sealed record PayslipPrintModel(CompanyHeader Company, string Month, string EmployeeName, decimal Base,
    decimal Piecework, decimal Overtime, decimal Allowance, decimal LoanDeduction, decimal AbsenceDeduction,
    decimal Net);

public sealed record ExpenseVoucherPrintModel(CompanyHeader Company, string VoucherNumber, DateOnly Date,
    string Title, string Category, decimal Amount, decimal VatAmount, string? Notes);

public sealed record FinancialReportRow(string Code, string Name, decimal Amount);

public sealed record FinancialReportPrintModel(CompanyHeader Company, string Title, DateOnly FromDate,
    DateOnly ToDate, IReadOnlyList<FinancialReportRow> Rows, decimal Total, string CurrencySymbol = "ج.م");

/// <summary>
/// The eight print templates of the MVP (A12): invoice, collection receipt, job traveler,
/// worker production slip, payroll sheet, payslip, expense voucher and the A4 financial report.
/// Arabic RTL with a font that shapes Arabic correctly.
/// </summary>
public static class PdfDocuments
{
    /// <summary>عائلة الخط العربي المتاحة على الجهاز (Arial على ويندوز، وأقرب خط عربي لو مش موجود).</summary>
    public static string ArabicFont => ArabicFonts.Family;

    static PdfDocuments()
    {
        // الخط بيتسجل مرة واحدة من ArabicFonts (ويندوز أو بديل عربي)، والمتغير ArabicFont بياخده من هناك.
        _ = ArabicFonts.Family;
    }

    private static void Header(IContainer container, CompanyHeader company, string title, string reference)
    {
        container.Column(column =>
        {
            column.Item().Row(row =>
            {
                row.RelativeItem().Column(col =>
                {
                    col.Item().Text(company.Name).FontSize(18).SemiBold().FontColor(Colors.Black);
                    col.Item().Text($"{company.Address}").FontSize(9).FontColor(Colors.Grey.Darken2);
                    if (!string.IsNullOrWhiteSpace(company.TaxNumber))
                        col.Item().Text($"الرقم الضريبي: {Isolate(company.TaxNumber)}").FontSize(9);
                });
                row.ConstantItem(160).Column(col =>
                {
                    col.Item().AlignLeft().Text(title).FontSize(14).Bold();
                    col.Item().AlignLeft().Text(reference).FontSize(9).FontColor(Colors.Grey.Darken2);
                });
            });
            column.Item().PaddingTop(6).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
        });
    }

    private static void RtlText(this IContainer container, string text, float size = 10, bool bold = false)
    {
        var span = container.Text(text).FontFamily(ArabicFont).FontSize(size).DirectionFromRightToLeft();
        if (bold) span.SemiBold();
    }

    /// <summary>
    /// قيمة لاتينية/رقمية جوه سطر عربي بتتعزل LTR كوحدة واحدة (LRI…PDI).
    /// من غير العزل «512-345-678» بتطلع «678-345-512» و«0100-123-4567» بتطلع «4567-123-0100»:
    /// الشرطة محايدة اتجاهيًا فالمقاطع الرقمية بتترتب معكوسة. رقم ضريبي مقلوب على مستند رسمي = مستند غلط.
    /// </summary>
    internal static string Isolate(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        // نص فيه حروف عربية بيتساب زي ما هو — عزل LTR ليه بيلخبط ترتيبه.
        if (value.Any(c => c >= '\u0600' && c <= '\u06FF')) return value;
        return "\u2066" + value + "\u2069";
    }

    /// <summary>
    /// رقم مبلغ في مستند مطبوع. السالب بيتعزل LTR: في نص عربي علامة الناقص بتقفز لآخر
    /// الرقم («142,000.00-») وده رقم بيتقرا غلط في قائمة مالية.
    /// </summary>
    internal static string PrintMoney(decimal value, string format = "N2") =>
        value < 0m ? "\u2066" + value.ToString(format, CultureInfo.InvariantCulture) + "\u2069"
                   : value.ToString(format, CultureInfo.InvariantCulture);

    /// <summary>
    /// مقاس خط خانة المبلغ: المبلغ الكبير (ملايين) بيتصغّر بدل ما يتكسر على سطرين —
    /// «1,680,000.00» مكسورة على «1,680,000.0» و«0» في خانة الضريبة بتقرا رقم تاني خالص.
    /// </summary>
    internal static float AmountSize(string text, float normal = 9f) => text.Length switch
    {
        <= 9 => normal,
        <= 12 => normal - 0.8f,
        <= 15 => normal - 1.6f,
        _ => normal - 2.4f
    };

    public static IDocument Invoice(InvoicePrintModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(24);
            page.DefaultTextStyle(style => style.FontFamily(ArabicFont).FontSize(10));
            // مستند عربي: ترتيب الأعمدة من اليمين — «#» يمين، وبعده البيان، والفلوس ناحية الشمال.
            page.Content().ContentFromRightToLeft().Column(column =>
            {
                column.Item().Element(c => Header(c, model.Company, "فاتورة", model.InvoiceNumber));
                column.Item().PaddingTop(8).Row(row =>
                {
                    row.RelativeItem().RtlText($"العميل: {model.CustomerName}");
                    row.ConstantItem(150).RtlText($"التاريخ: {model.InvoiceDate:dd/MM/yyyy}");
                });

                column.Item().PaddingTop(10).Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(26);
                        columns.RelativeColumn(3);
                        columns.ConstantColumn(46);
                        columns.ConstantColumn(62);
                        columns.ConstantColumn(58);
                        columns.ConstantColumn(66);
                        columns.ConstantColumn(62);
                    });

                    table.Header(header =>
                    {
                        foreach (var title in new[] { "#", "البيان", "الكمية", "السعر", "خصم", "الصافي", "الضريبة" })
                            header.Cell().Padding(4).BorderBottom(1).BorderColor(Colors.Black).RtlText(title, 9);
                    });

                    foreach (var line in model.Lines)
                    {
                        var qty = line.Qty.ToString("0.###");
                        var price = line.UnitPrice.ToString("N2");
                        var discount = line.Discount.ToString("N2");
                        var net = line.Net.ToString("N2");
                        var vat = line.Vat.ToString("N2");
                        table.Cell().Padding(4).RtlText(line.LineNo.ToString(), 9);
                        table.Cell().Padding(4).RtlText(line.Description, 9);
                        table.Cell().Padding(4).RtlText(qty, AmountSize(qty));
                        table.Cell().Padding(4).RtlText(price, AmountSize(price));
                        table.Cell().Padding(4).RtlText(discount, AmountSize(discount));
                        table.Cell().Padding(4).RtlText(net, AmountSize(net));
                        table.Cell().Padding(4).RtlText(vat, AmountSize(vat));
                    }
                });

                column.Item().PaddingTop(10).AlignLeft().Column(totals =>
                {
                    totals.Item().RtlText($"الصافي: {model.Subtotal:N2} {model.CurrencySymbol}");
                    totals.Item().RtlText($"الخصم: {model.DiscountAmount:N2} {model.CurrencySymbol}");
                    totals.Item().RtlText($"الإضافة: {model.AdditionAmount:N2} {model.CurrencySymbol}");
                    totals.Item().RtlText($"الضريبة: {model.VatAmount:N2} {model.CurrencySymbol}");
                    totals.Item().RtlText($"الإجمالي: {model.Total:N2} {model.CurrencySymbol}", bold: true);
                    totals.Item().RtlText($"المدفوع: {model.PaidAmount:N2} {model.CurrencySymbol}");
                    totals.Item().RtlText($"المتبقي: {PrintMoney(RoundingPolicy.Money(model.Total - model.PaidAmount))} {model.CurrencySymbol}");
                });

                // المبلغ كتابةً: بند في الفاتورة الضريبية المصرية. سطر مستقل بعرض الصفحة كله — جوه
                // بلوك الإجماليات (عرضه على قد أطول سطر) بيتجاوز الحد ويتكسر في مكان غريب بالملايين.
                column.Item().PaddingTop(6).RtlText(
                    $"المبلغ كتابةً: {Paper.Tafqeet.Amount(model.Total)}", 8);
            });
            page.Footer().AlignCenter().RtlText("شكرًا لتعاملكم معنا", 8);
        });
    });

    public static IDocument Receipt(ReceiptPrintModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            page.Size(PageSizes.A5.Landscape());
            page.Margin(20);
            page.DefaultTextStyle(style => style.FontFamily(ArabicFont).FontSize(10));
            page.Content().ContentFromRightToLeft().Column(column =>
            {
                column.Item().Element(c => Header(c, model.Company, "إيصال تحصيل", model.VoucherNumber));
                column.Item().PaddingTop(12).RtlText($"استلمنا من السيد/السيدات: {model.CustomerName}", 12);
                column.Item().PaddingTop(8).RtlText($"مبلغًا وقدره: {model.Amount:N2}", 14, bold: true);
                column.Item().PaddingTop(8).RtlText($"المخصص على فواتير: {model.Allocated:N2}");
                column.Item().RtlText($"رصيد دائن متبقٍ: {model.CreditBalance:N2}");
                column.Item().PaddingTop(8).RtlText($"التاريخ: {model.Date:dd/MM/yyyy}");
                if (!string.IsNullOrWhiteSpace(model.Notes))
                    column.Item().PaddingTop(8).RtlText($"ملاحظات: {model.Notes}");
            });
            page.Footer().PaddingTop(24).ContentFromRightToLeft().Row(row =>
            {
                row.RelativeItem().RtlText("توقيع المستلم: ....................");
                row.RelativeItem().RtlText("توقيع العميل: ....................");
            });
        });
    });

    public static IDocument JobTraveler(JobTravelerPrintModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            page.Size(PageSizes.A5.Landscape());
            page.Margin(20);
            page.DefaultTextStyle(style => style.FontFamily(ArabicFont).FontSize(10));
            page.Content().ContentFromRightToLeft().Column(column =>
            {
                column.Item().Element(c => Header(c, model.Company, "كارت تشغيل أمر طباعة", model.JobNumber));
                column.Item().PaddingTop(10).RtlText($"التصميم: {model.DesignName ?? "-"}");
                column.Item().RtlText($"العميل: {model.CustomerName}");
                column.Item().RtlText($"الكمية المطلوبة: {model.QtyRequired}");
                column.Item().RtlText($"عدد الألوان: {model.ColorsCount} · عدد الشبلونات: {model.ScreensCount}");
                column.Item().RtlText($"نوع الحبر: {model.InkType ?? "-"} · مكان الطباعة: {model.PrintLocation ?? "-"}");
                column.Item().RtlText($"تاريخ الإنشاء: {model.CreatedOn:dd/MM/yyyy}");
                if (!string.IsNullOrWhiteSpace(model.Notes))
                    column.Item().PaddingTop(6).RtlText($"ملاحظات: {model.Notes}");
                column.Item().PaddingTop(18).Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.RelativeColumn();
                        columns.RelativeColumn();
                        columns.RelativeColumn();
                        columns.RelativeColumn();
                    });
                    table.Header(header =>
                    {
                        foreach (var title in new[] { "تجهيز الشبلونة", "الطباعة", "الفرن", "الجودة" })
                            header.Cell().Padding(6).RtlText(title, 9);
                    });
                    for (var i = 0; i < 1; i++)
                        for (var c = 0; c < 4; c++)
                            table.Cell().Height(46).Border(1).BorderColor(Colors.Grey.Lighten2).Padding(4)
                                .RtlText("توقيع / وقت", 8);
                });
            });
        });
    });

    public static IDocument WorkerSlip(WorkerSlipPrintModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            page.Size(PageSizes.A6.Landscape());
            page.Margin(16);
            page.DefaultTextStyle(style => style.FontFamily(ArabicFont).FontSize(10));
            page.Content().ContentFromRightToLeft().Column(column =>
            {
                column.Item().Element(c => Header(c, model.Company, "إيصال إنتاج عامل", model.OrderNumber));
                column.Item().PaddingTop(8).RtlText($"العامل: {model.EmployeeName}");
                column.Item().RtlText($"المرحلة: {model.Stage} · التاريخ: {model.WorkDate:dd/MM/yyyy}");
                column.Item().RtlText($"الكمية السليمة: {model.QtyGood} · التالف: {model.QtyDefect}");
                column.Item().RtlText($"سعر القطعة: {model.PieceRate:N2} · الأجر: {model.Wage:N2}", bold: true);
            });
        });
    });

    public static IDocument PayrollSheet(PayrollSheetPrintModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(20);
            page.DefaultTextStyle(style => style.FontFamily(ArabicFont).FontSize(10));
            page.Content().ContentFromRightToLeft().Column(column =>
            {
                column.Item().Element(c => Header(c, model.Company, "مسير رواتب", model.Month));
                column.Item().PaddingTop(10).Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.RelativeColumn(2);
                        columns.ConstantColumn(70);
                        columns.ConstantColumn(70);
                        columns.ConstantColumn(60);
                        columns.ConstantColumn(70);
                        columns.ConstantColumn(75);
                    });
                    table.Header(header =>
                    {
                        foreach (var title in new[] { "الموظف", "الأساسي", "بالقطعة", "بدلات", "خصومات", "الصافي" })
                            header.Cell().Padding(4).BorderBottom(1).BorderColor(Colors.Black).RtlText(title, 9);
                    });
                    foreach (var line in model.Lines)
                    {
                        var basePay = line.Base.ToString("N2");
                        var piecework = line.Piecework.ToString("N2");
                        var allowance = line.Allowance.ToString("N2");
                        var deductions = line.Deductions.ToString("N2");
                        var net = line.Net.ToString("N2");
                        table.Cell().Padding(4).RtlText(line.EmployeeName, 9);
                        table.Cell().Padding(4).RtlText(basePay, AmountSize(basePay));
                        table.Cell().Padding(4).RtlText(piecework, AmountSize(piecework));
                        table.Cell().Padding(4).RtlText(allowance, AmountSize(allowance));
                        table.Cell().Padding(4).RtlText(deductions, AmountSize(deductions));
                        table.Cell().Padding(4).RtlText(net, AmountSize(net));
                    }
                });
                column.Item().PaddingTop(10).AlignLeft().RtlText($"إجمالي الصافي: {model.TotalNet:N2}", bold: true);
            });
        });
    });

    public static IDocument Payslip(PayslipPrintModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            page.Size(PageSizes.A5.Landscape());
            page.Margin(20);
            page.DefaultTextStyle(style => style.FontFamily(ArabicFont).FontSize(10));
            page.Content().ContentFromRightToLeft().Column(column =>
            {
                column.Item().Element(c => Header(c, model.Company, "قسيمة راتب", model.Month));
                column.Item().PaddingTop(10).RtlText($"الموظف: {model.EmployeeName}", bold: true);
                column.Item().RtlText($"الأساسي: {model.Base:N2}");
                column.Item().RtlText($"بالقطعة: {model.Piecework:N2}");
                column.Item().RtlText($"إضافي: {model.Overtime:N2}");
                column.Item().RtlText($"بدلات: {model.Allowance:N2}");
                column.Item().RtlText($"خصم سلف: {model.LoanDeduction:N2}");
                column.Item().RtlText($"خصم غياب: {model.AbsenceDeduction:N2}");
                column.Item().PaddingTop(8).RtlText($"الصافي: {model.Net:N2}", bold: true);
            });
        });
    });

    public static IDocument ExpenseVoucher(ExpenseVoucherPrintModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            page.Size(PageSizes.A5.Landscape());
            page.Margin(20);
            page.DefaultTextStyle(style => style.FontFamily(ArabicFont).FontSize(10));
            page.Content().ContentFromRightToLeft().Column(column =>
            {
                column.Item().Element(c => Header(c, model.Company, "سند مصروف", model.VoucherNumber));
                column.Item().PaddingTop(10).RtlText($"البيان: {model.Title}");
                column.Item().RtlText($"التصنيف: {model.Category} · التاريخ: {model.Date:dd/MM/yyyy}");
                column.Item().RtlText($"المبلغ: {model.Amount:N2} · الضريبة: {model.VatAmount:N2}", bold: true);
                if (!string.IsNullOrWhiteSpace(model.Notes))
                    column.Item().RtlText($"ملاحظات: {model.Notes}");
                column.Item().PaddingTop(20).Row(row =>
                {
                    row.RelativeItem().RtlText("المحاسب: ....................");
                    row.RelativeItem().RtlText("المستلم: ....................");
                });
            });
        });
    });

    public static IDocument FinancialReport(FinancialReportPrintModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(24);
            page.DefaultTextStyle(style => style.FontFamily(ArabicFont).FontSize(10));
            page.Content().ContentFromRightToLeft().Column(column =>
            {
                column.Item().Element(c => Header(c, model.Company, model.Title,
                    $"{model.FromDate:dd/MM/yyyy} — {model.ToDate:dd/MM/yyyy}"));
                column.Item().PaddingTop(10).Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(70);
                        columns.RelativeColumn(3);
                        columns.ConstantColumn(110);
                    });
                    table.Header(header =>
                    {
                        foreach (var title in new[] { "الكود", "البيان", "المبلغ" })
                            header.Cell().Padding(4).BorderBottom(1).BorderColor(Colors.Black).RtlText(title, 9);
                    });
                    foreach (var row in model.Rows)
                    {
                        var amount = PrintMoney(row.Amount);
                        table.Cell().Padding(4).RtlText(row.Code, 9);
                        table.Cell().Padding(4).RtlText(row.Name, 9);
                        table.Cell().Padding(4).RtlText(amount, AmountSize(amount));
                    }
                });
                column.Item().PaddingTop(10).AlignLeft()
                    .RtlText($"الإجمالي: {PrintMoney(model.Total)} {model.CurrencySymbol}", bold: true);
            });
        });
    });
}
