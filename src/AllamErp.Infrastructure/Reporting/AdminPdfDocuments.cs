using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

using AllamErp.Infrastructure.Reporting.Paper;

namespace AllamErp.Infrastructure.Reporting;

public sealed record VoucherPrintModel(CompanyHeader Company, string Title, string VoucherNumber, DateOnly Date,
    string PartyName, decimal Amount, string PaymentMethod, string CashBoxName, string? Notes,
    string? Signature1, string? Signature2, string? Signature3,
    // المبلغ كتابةً: مطلوب في السندات المحاسبية المصرية — القبض والصرف بيتسلّموا بتوقيع
    // والرقم بالحروف بيمنع التعديل على الأرقام. فاضي = بيتحسب من المبلغ نفسه.
    string? AmountInWords = null);

public sealed record LabelPrintModel(string Title, string Code, string? Subtitle, string? Workshop, int Copies);

/// <summary>بيانات شهادة الخصم والإضافة اللي بتتطبع وتتسلم للمورد.</summary>
public sealed record WhtCertificatePrintModel(CompanyHeader Company, string CertNumber, DateOnly Date,
    string SupplierName, string? SupplierTaxNumber, decimal GrossAmount, decimal RatePct, decimal WhtAmount,
    string? VoucherNumber, string? Notes);

/// <summary>
/// طباعة السندات بتوقيعاتها (٧.١) وملصقات الرف/الكرتونة/الشبلونة بالباركود (١٣.٩).
/// </summary>
public static class AdminPdfDocuments
{
    private static string ArabicFont => PdfDocuments.ArabicFont;

    static AdminPdfDocuments()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        QuestPDF.Settings.UseEnvironmentFonts = true;
    }

    /// <summary>جدول Code 39 (نسبة ٢:١): كل حرف ١٢ موديول و٣ عناصر عريضة.</summary>
    private static readonly Dictionary<char, string> Code39 = new()
    {
        ['0'] = "101001101101", ['1'] = "110100101011", ['2'] = "101100101011", ['3'] = "110110010101",
        ['4'] = "101001101011", ['5'] = "110100110101", ['6'] = "101100110101", ['7'] = "101001011011",
        ['8'] = "110100101101", ['9'] = "101100101101", ['A'] = "110101001011", ['B'] = "101101001011",
        ['C'] = "110110100101", ['D'] = "101011001011", ['E'] = "110101100101", ['F'] = "101101100101",
        ['G'] = "101010011011", ['H'] = "110101001101", ['I'] = "101101001101", ['J'] = "101011001101",
        ['K'] = "110101010011", ['L'] = "101101010011", ['M'] = "110110101001", ['N'] = "101011010011",
        ['O'] = "110101101001", ['P'] = "101101101001", ['Q'] = "101010110011", ['R'] = "110101011001",
        ['S'] = "101101011001", ['T'] = "101011011001", ['U'] = "110010101011", ['V'] = "100110101011",
        ['W'] = "110011010101", ['X'] = "100101101011", ['Y'] = "110010110101", ['Z'] = "100110110101",
        ['-'] = "100101011011", ['.'] = "110010101101", [' '] = "100110101101", ['*'] = "100101101101"
    };

    /// <summary>باركود Code 39 كسلسلة من الموديولات (١ = أسود).</summary>
    public static string BarcodeModules(string value)
    {
        var text = new string(value.ToUpperInvariant().Where(c => Code39.ContainsKey(c) && c != '*').ToArray());
        if (text.Length == 0) text = "0";
        var builder = new System.Text.StringBuilder();
        builder.Append(Code39['*']).Append('0');
        foreach (var character in text)
        {
            builder.Append(Code39[character]).Append('0');
        }

        builder.Append(Code39['*']);
        return builder.ToString();
    }

    public static IDocument Voucher(VoucherPrintModel model)
    {
        // سند بصفر جنيه في دفتر محاسب أو مراجع بيبقى سؤال مالوش إجابة. ارفضه قبل الطباعة.
        if (model.Amount == 0m)
            throw new AllamErp.Domain.Common.DomainException("سند بمبلغ صفر مايتطبعش — راجع المبلغ الأول");
        return VoucherDocument(model);
    }

    private static IDocument VoucherDocument(VoucherPrintModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            page.Size(PageSizes.A5.Landscape());
            page.Margin(20);
            page.DefaultTextStyle(style => style.FontFamily(ArabicFont).FontSize(10));
            page.Content().ContentFromRightToLeft().Column(column =>
            {
                column.Item().Row(row =>
                {
                    row.RelativeItem().Column(col =>
                    {
                        col.Item().Text(model.Company.Name).FontSize(16).SemiBold().FontColor(Colors.Black);
                        col.Item().Text(model.Company.Address).FontSize(8).FontColor(Colors.Grey.Darken2);
                        if (!string.IsNullOrWhiteSpace(model.Company.TaxNumber))
                            col.Item().Text($"الرقم الضريبي: {PdfDocuments.Isolate(model.Company.TaxNumber)}").FontSize(8);
                    });
                    row.ConstantItem(170).Column(col =>
                    {
                        col.Item().AlignLeft().Text(model.Title).FontSize(14).Bold();
                        col.Item().AlignLeft().Text($"رقم: {model.VoucherNumber}").FontSize(9);
                        col.Item().AlignLeft().Text($"التاريخ: {model.Date:dd/MM/yyyy}").FontSize(9);
                    });
                });

                column.Item().PaddingTop(6).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);

                column.Item().PaddingTop(12).Text($"الطرف: {model.PartyName}")
                    .FontFamily(ArabicFont).FontSize(11).DirectionFromRightToLeft();
                column.Item().PaddingTop(6).Text($"المبلغ: {(model.Amount).ToString("N2", CultureInfo.InvariantCulture)}")
                    .FontFamily(ArabicFont).FontSize(14).Bold().DirectionFromRightToLeft();
                // كان السند بيطلع بالرقم بس، وأي سند قبض/صرف بيتسلّم للطرف لازم يبقى فيه المبلغ بالحروف.
                var words = model.AmountInWords is { Length: > 0 } w ? w : Paper.Tafqeet.Amount(model.Amount);
                column.Item().PaddingTop(2).Text($"المبلغ كتابةً: {words}")
                    .FontFamily(ArabicFont).FontSize(9).DirectionFromRightToLeft();
                column.Item().PaddingTop(4).Text($"طريقة الدفع: {model.PaymentMethod} · الخزينة: {model.CashBoxName}")
                    .FontFamily(ArabicFont).FontSize(9).DirectionFromRightToLeft();

                if (!string.IsNullOrWhiteSpace(model.Notes))
                {
                    column.Item().PaddingTop(4).Text($"البيان: {model.Notes}")
                        .FontFamily(ArabicFont).FontSize(9).DirectionFromRightToLeft();
                }

                column.Item().PaddingTop(28).Row(row =>
                {
                    foreach (var signature in new[] { model.Signature1, model.Signature2, model.Signature3 })
                    {
                        if (string.IsNullOrWhiteSpace(signature)) continue;
                        row.RelativeItem().Column(col =>
                        {
                            col.Item().Text(".............................").FontSize(9);
                            col.Item().Text(signature).FontFamily(ArabicFont).FontSize(9)
                                .DirectionFromRightToLeft();
                        });
                    }
                });
            });
            page.Footer().AlignCenter().Text("تم إنشاء المستند من نظام علام تكستايل")
                .FontFamily(ArabicFont).FontSize(7).FontColor(Colors.Grey.Darken1).DirectionFromRightToLeft();
        });
    });

    /// <summary>مقاسات الملصقات: رف ٥٠×٣٠ مم، كرتونة ١٠٠×٥٠ مم، شبلونة ٧٠×٥٠ مم.</summary>
    /// <summary>شهادة خصم وإضافة على مورد — A5 بالعربي.</summary>
    public static IDocument WhtCertificate(WhtCertificatePrintModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            page.Size(PageSizes.A5);
            page.Margin(22);
            page.DefaultTextStyle(style => style.FontFamily(ArabicFont).FontSize(10));
            page.Content().ContentFromRightToLeft().Column(column =>
            {
                column.Item().Text(model.Company.Name).FontSize(15).SemiBold().FontColor(Colors.Black);
                // الشهادة بتتسلّم لمأمورية الضرائب، فبيانات الشركة الضريبية لازم تكون عليها
                if (!string.IsNullOrWhiteSpace(model.Company.Address))
                    column.Item().Text(model.Company.Address).FontSize(8).FontColor(Colors.Grey.Darken2);
                if (!string.IsNullOrWhiteSpace(model.Company.TaxNumber))
                    column.Item().Text(text =>
                    {
                        text.Span("الرقم الضريبي للشركة: ").FontSize(8);
                        text.Span(PdfDocuments.Isolate(model.Company.TaxNumber!)).FontSize(8);
                    });
                column.Item().Text("شهادة خصم وإضافة من المنبع").FontSize(13).Bold();
                column.Item().Text($"رقم: {model.CertNumber}    التاريخ: {model.Date:dd/MM/yyyy}").FontSize(9);
                column.Item().PaddingTop(8).LineHorizontal(1).LineColor(Colors.Grey.Medium);

                column.Item().PaddingTop(8).Text(text =>
                {
                    text.Span("المورد: ").SemiBold();
                    text.Span(model.SupplierName);
                });
                if (!string.IsNullOrWhiteSpace(model.SupplierTaxNumber))
                {
                    column.Item().Text(text =>
                    {
                        text.Span("الرقم الضريبي: ").SemiBold();
                        text.Span(PdfDocuments.Isolate(model.SupplierTaxNumber));
                    });
                }
                if (!string.IsNullOrWhiteSpace(model.VoucherNumber))
                {
                    column.Item().Text(text =>
                    {
                        text.Span("سند الصرف: ").SemiBold();
                        text.Span(model.VoucherNumber);
                    });
                }

                column.Item().PaddingTop(10).Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.RelativeColumn(3);
                        columns.RelativeColumn(2);
                    });

                    void Row(string label, string value)
                    {
                        table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten2).Padding(4).Text(label);
                        table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten2).Padding(4)
                            .AlignLeft().Text(value).FontFamily(ArabicFont);
                    }

                    // شهادة بتتسلّم للمورد ولمأمورية الضرائب: كل مبلغ بعملته، والصافي مكتوب
                    // بالحروف كمان — ورقة مالية بأرقام بس مش كافية لو حصل خلاف على رقم.
                    var net = model.GrossAmount - model.WhtAmount;
                    Row("إجمالي المبلغ قبل الخصم", model.GrossAmount.ToString("N2", CultureInfo.InvariantCulture) + " ج.م");
                    Row("نسبة الخصم", model.RatePct.ToString("N2", CultureInfo.InvariantCulture) + "٪");
                    Row("قيمة الخصم المحتجزة", model.WhtAmount.ToString("N2", CultureInfo.InvariantCulture) + " ج.م");
                    Row("الصافي المدفوع", net.ToString("N2", CultureInfo.InvariantCulture) + " ج.م");
                    table.Cell().ColumnSpan(2).Padding(4).Text(text =>
                    {
                        text.Span("الصافي بالحروف: ").SemiBold();
                        text.Span(Tafqeet.Amount(net));
                    });
                });

                if (!string.IsNullOrWhiteSpace(model.Notes))
                    column.Item().PaddingTop(8).Text($"ملاحظات: {model.Notes}").FontSize(9);

                column.Item().PaddingTop(12).Text(
                    "تشهد الشركة بأنها خصمت المبلغ الموضح أعلاه من مستحقات المورد طبقًا لقانون الضريبة على الدخل، " +
                    "وأن هذه الشهادة تُسلَّم للمورد لتقديمها لمأمورية الضرائب المختصة.")
                    .FontSize(8).FontColor(Colors.Grey.Darken2);

                column.Item().PaddingTop(20).Row(row =>
                {
                    row.RelativeItem().Column(sign =>
                    {
                        sign.Item().Text("توقيع المورد").FontSize(9);
                        sign.Item().PaddingTop(18).LineHorizontal(1).LineColor(Colors.Grey.Medium);
                    });
                    row.ConstantItem(20);
                    row.RelativeItem().Column(sign =>
                    {
                        sign.Item().Text("ختم وتوقيع الشركة").FontSize(9);
                        sign.Item().PaddingTop(18).LineHorizontal(1).LineColor(Colors.Grey.Medium);
                    });
                });
            });
        });
    });

    public static (float Width, float Height) LabelSize(string kind) => kind switch
    {
        "carton" => (100f, 50f),
        "screen" => (70f, 50f),
        _ => (50f, 30f)
    };

    public static IDocument Labels(LabelPrintModel model, string kind) => Document.Create(container =>
    {
        var size = LabelSize(kind);
        var modules = BarcodeModules(model.Code);

        container.Page(page =>
        {
            page.Size(new PageSize(size.Width, size.Height, Unit.Millimetre));
            page.Margin(3);
            page.DefaultTextStyle(style => style.FontFamily(ArabicFont).FontSize(7));
            page.Content().Column(column =>
            {
                column.Item().Text(model.Title).FontFamily(ArabicFont)
                    .FontSize(kind == "carton" ? 11 : 9).Bold().DirectionFromRightToLeft();

                if (!string.IsNullOrWhiteSpace(model.Subtitle))
                {
                    column.Item().Text(model.Subtitle).FontFamily(ArabicFont)
                        .FontSize(7).FontColor(Colors.Grey.Darken2).DirectionFromRightToLeft();
                }

                column.Item().PaddingTop(2).Height(kind == "carton" ? 16 : 11).Row(row =>
                {
                    foreach (var module in modules)
                    {
                        row.ConstantItem(0.33f).Background(module == '1' ? Colors.Black : Colors.White).Height(
                            kind == "carton" ? 16 : 11);
                    }
                });

                column.Item().Text(model.Code).FontSize(kind == "carton" ? 9 : 7).LetterSpacing(0.05f);

                if (!string.IsNullOrWhiteSpace(model.Workshop))
                {
                    column.Item().Text(model.Workshop).FontFamily(ArabicFont)
                        .FontSize(6).FontColor(Colors.Grey.Darken2).DirectionFromRightToLeft();
                }
            });
        });
    });
}
