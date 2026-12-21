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
    public const string ArabicFont = "Arial";

    static PdfDocuments()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        // Since QuestPDF 2026.9 system fonts are not used unless enabled, and an unavailable
        // family stops generation. The Arabic templates need the installed Windows fonts.
        QuestPDF.Settings.UseEnvironmentFonts = true;
        RegisterInstalledArabicFonts();
    }

    /// <summary>
    /// QuestPDF 2026.9 stopped using system fonts implicitly, so the Arabic templates register the
    /// installed Windows fonts explicitly. Missing fonts never crash the app: the document falls back
    /// to whatever family is available and generation reports the problem to the caller.
    /// </summary>
    private static void RegisterInstalledArabicFonts()
    {
        try
        {
            var fontsFolder = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            if (!Directory.Exists(fontsFolder)) return;

            foreach (var name in new[] { "arial.ttf", "tahoma.ttf", "segoeui.ttf", "calibri.ttf" })
            {
                var path = Path.Combine(fontsFolder, name);
                if (!File.Exists(path)) continue;
                using var stream = File.OpenRead(path);
                QuestPDF.Drawing.FontManager.RegisterFont(stream);
            }
        }
        catch
        {
            // font registration is best effort
        }
    }

    private static void Header(IContainer container, CompanyHeader company, string title, string reference)
    {
        container.Column(column =>
        {
            column.Item().Row(row =>
            {
                row.RelativeItem().Column(col =>
                {
                    col.Item().Text(company.Name).FontSize(18).SemiBold().FontColor(Colors.Green.Darken3);
                    col.Item().Text($"{company.Address}").FontSize(9).FontColor(Colors.Grey.Darken2);
                    if (!string.IsNullOrWhiteSpace(company.TaxNumber))
                        col.Item().Text($"الرقم الضريبي: {company.TaxNumber}").FontSize(9);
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

    public static IDocument Invoice(InvoicePrintModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(24);
            page.DefaultTextStyle(style => style.FontFamily(ArabicFont).FontSize(10));
            page.Content().Column(column =>
            {
                column.Item().Element(c => Header(c, model.Company, "فاتورة", model.InvoiceNumber));
                column.Item().PaddingTop(8).Row(row =>
                {
                    row.RelativeItem().RtlText($"العميل: {model.CustomerName}");
                    row.ConstantItem(150).RtlText($"التاريخ: {model.InvoiceDate:yyyy-MM-dd}");
                });

                column.Item().PaddingTop(10).Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(28);
                        columns.RelativeColumn(3);
                        columns.ConstantColumn(50);
                        columns.ConstantColumn(60);
                        columns.ConstantColumn(55);
                        columns.ConstantColumn(65);
                        columns.ConstantColumn(55);
                    });

                    table.Header(header =>
                    {
                        foreach (var title in new[] { "#", "البيان", "الكمية", "السعر", "خصم", "الصافي", "الضريبة" })
                            header.Cell().Background(Colors.Grey.Lighten3).Padding(4).RtlText(title, 9);
                    });

                    foreach (var line in model.Lines)
                    {
                        table.Cell().Padding(4).RtlText(line.LineNo.ToString(), 9);
                        table.Cell().Padding(4).RtlText(line.Description, 9);
                        table.Cell().Padding(4).RtlText(line.Qty.ToString("0.###"), 9);
                        table.Cell().Padding(4).RtlText(line.UnitPrice.ToString("0.0000"), 9);
                        table.Cell().Padding(4).RtlText(line.Discount.ToString("0.0000"), 9);
                        table.Cell().Padding(4).RtlText(line.Net.ToString("0.0000"), 9);
                        table.Cell().Padding(4).RtlText(line.Vat.ToString("0.0000"), 9);
                    }
                });

                column.Item().PaddingTop(10).AlignLeft().Column(totals =>
                {
                    totals.Item().RtlText($"الصافي: {model.Subtotal:0.0000} {model.CurrencySymbol}");
                    totals.Item().RtlText($"الخصم: {model.DiscountAmount:0.0000} {model.CurrencySymbol}");
                    totals.Item().RtlText($"الإضافة: {model.AdditionAmount:0.0000} {model.CurrencySymbol}");
                    totals.Item().RtlText($"الضريبة: {model.VatAmount:0.0000} {model.CurrencySymbol}");
                    totals.Item().RtlText($"الإجمالي: {model.Total:0.0000} {model.CurrencySymbol}", bold: true);
                    totals.Item().RtlText($"المدفوع: {model.PaidAmount:0.0000} {model.CurrencySymbol}");
                    totals.Item().RtlText($"المتبقي: {RoundingPolicy.Money(model.Total - model.PaidAmount):0.0000} {model.CurrencySymbol}");
                });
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
            page.Content().Column(column =>
            {
                column.Item().Element(c => Header(c, model.Company, "إيصال تحصيل", model.VoucherNumber));
                column.Item().PaddingTop(12).RtlText($"استلمنا من السيد/السيدات: {model.CustomerName}", 12);
                column.Item().PaddingTop(8).RtlText($"مبلغًا وقدره: {model.Amount:0.0000}", 14, bold: true);
                column.Item().PaddingTop(8).RtlText($"المخصص على فواتير: {model.Allocated:0.0000}");
                column.Item().RtlText($"رصيد دائن متبقٍ: {model.CreditBalance:0.0000}");
                column.Item().PaddingTop(8).RtlText($"التاريخ: {model.Date:yyyy-MM-dd}");
                if (!string.IsNullOrWhiteSpace(model.Notes))
                    column.Item().PaddingTop(8).RtlText($"ملاحظات: {model.Notes}");
            });
            page.Footer().PaddingTop(24).Row(row =>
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
            page.Content().Column(column =>
            {
                column.Item().Element(c => Header(c, model.Company, "كارت تشغيل أمر طباعة", model.JobNumber));
                column.Item().PaddingTop(10).RtlText($"التصميم: {model.DesignName ?? "-"}");
                column.Item().RtlText($"العميل: {model.CustomerName}");
                column.Item().RtlText($"الكمية المطلوبة: {model.QtyRequired}");
                column.Item().RtlText($"عدد الألوان: {model.ColorsCount} · عدد الشبلونات: {model.ScreensCount}");
                column.Item().RtlText($"نوع الحبر: {model.InkType ?? "-"} · مكان الطباعة: {model.PrintLocation ?? "-"}");
                column.Item().RtlText($"تاريخ الإنشاء: {model.CreatedOn:yyyy-MM-dd}");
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
                            header.Cell().Background(Colors.Grey.Lighten3).Padding(6).RtlText(title, 9);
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
            page.Content().Column(column =>
            {
                column.Item().Element(c => Header(c, model.Company, "إيصال إنتاج عامل", model.OrderNumber));
                column.Item().PaddingTop(8).RtlText($"العامل: {model.EmployeeName}");
                column.Item().RtlText($"المرحلة: {model.Stage} · التاريخ: {model.WorkDate:yyyy-MM-dd}");
                column.Item().RtlText($"الكمية السليمة: {model.QtyGood} · التالف: {model.QtyDefect}");
                column.Item().RtlText($"سعر القطعة: {model.PieceRate:0.0000} · الأجر: {model.Wage:0.0000}", bold: true);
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
            page.Content().Column(column =>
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
                            header.Cell().Background(Colors.Grey.Lighten3).Padding(4).RtlText(title, 9);
                    });
                    foreach (var line in model.Lines)
                    {
                        table.Cell().Padding(4).RtlText(line.EmployeeName, 9);
                        table.Cell().Padding(4).RtlText(line.Base.ToString("0.0000"), 9);
                        table.Cell().Padding(4).RtlText(line.Piecework.ToString("0.0000"), 9);
                        table.Cell().Padding(4).RtlText(line.Allowance.ToString("0.0000"), 9);
                        table.Cell().Padding(4).RtlText(line.Deductions.ToString("0.0000"), 9);
                        table.Cell().Padding(4).RtlText(line.Net.ToString("0.0000"), 9);
                    }
                });
                column.Item().PaddingTop(10).AlignLeft().RtlText($"إجمالي الصافي: {model.TotalNet:0.0000}", bold: true);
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
            page.Content().Column(column =>
            {
                column.Item().Element(c => Header(c, model.Company, "قسيمة راتب", model.Month));
                column.Item().PaddingTop(10).RtlText($"الموظف: {model.EmployeeName}", bold: true);
                column.Item().RtlText($"الأساسي: {model.Base:0.0000}");
                column.Item().RtlText($"بالقطعة: {model.Piecework:0.0000}");
                column.Item().RtlText($"إضافي: {model.Overtime:0.0000}");
                column.Item().RtlText($"بدلات: {model.Allowance:0.0000}");
                column.Item().RtlText($"خصم سلف: {model.LoanDeduction:0.0000}");
                column.Item().RtlText($"خصم غياب: {model.AbsenceDeduction:0.0000}");
                column.Item().PaddingTop(8).RtlText($"الصافي: {model.Net:0.0000}", bold: true);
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
            page.Content().Column(column =>
            {
                column.Item().Element(c => Header(c, model.Company, "سند مصروف", model.VoucherNumber));
                column.Item().PaddingTop(10).RtlText($"البيان: {model.Title}");
                column.Item().RtlText($"التصنيف: {model.Category} · التاريخ: {model.Date:yyyy-MM-dd}");
                column.Item().RtlText($"المبلغ: {model.Amount:0.0000} · الضريبة: {model.VatAmount:0.0000}", bold: true);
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
            page.Content().Column(column =>
            {
                column.Item().Element(c => Header(c, model.Company, model.Title,
                    $"{model.FromDate:yyyy-MM-dd} — {model.ToDate:yyyy-MM-dd}"));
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
                            header.Cell().Background(Colors.Grey.Lighten3).Padding(4).RtlText(title, 9);
                    });
                    foreach (var row in model.Rows)
                    {
                        table.Cell().Padding(4).RtlText(row.Code, 9);
                        table.Cell().Padding(4).RtlText(row.Name, 9);
                        table.Cell().Padding(4).RtlText(row.Amount.ToString("0.0000"), 9);
                    }
                });
                column.Item().PaddingTop(10).AlignLeft()
                    .RtlText($"الإجمالي: {model.Total:0.0000} {model.CurrencySymbol}", bold: true);
            });
        });
    });
}
