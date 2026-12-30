using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace AllamErp.Infrastructure.Reporting;

/// <summary>سطر مرحلة في ورقة المصنعية: المرحلة والكمية ومصنعية القطعة والإجمالي.</summary>
public sealed record SewingFeeSheetRow(string Stage, string Qty, string FeePerPiece, string Fee);

/// <summary>ورقة مصنعية الخياطة A4 — اللي بتتسلّم للعميل في CMT أو تتحفظ على الأمر في «لحسابي».</summary>
public sealed record SewingFeeSheetModel(
    CompanyHeader Company,
    string OrderNumber,
    string CustomerName,
    string? ProductName,
    DateOnly OrderDate,
    DateOnly DueDate,
    int Qty,
    string ModeLabel,
    IReadOnlyList<SewingFeeSheetRow> Rows,
    decimal TotalFee,
    decimal FeePerPiece,
    string? Note);

/// <summary>
/// طباعة قسم الخياطة. ورقة المصنعية أبيض وأسود بس وموفّرة للحبر:
/// مفيش خلفيات ملوّنة ولا مساحات كبيرة سودة — خطوط رفيعة ونص أسود على أبيض.
/// </summary>
public static class SewingPrints
{
    /// <summary>خط المطبوعات الموحّد (Noto Naskh Arabic) — مفيش مستند بيطلع بخط تاني.</summary>
    public static string ArabicFont => PdfDocuments.ArabicFont;

    static SewingPrints()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        QuestPDF.Settings.UseEnvironmentFonts = true;
    }

    public static IDocument FeeSheet(SewingFeeSheetModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            PageSetup.ApplyA4(page, 14);
            page.DefaultTextStyle(style => style.FontFamily(ArabicFont).FontSize(10).FontColor(Colors.Black));

            page.Header().ContentFromRightToLeft().Column(header =>
            {
                header.Item().Row(row =>
                {
                    row.RelativeItem().Column(col =>
                    {
                        col.Item().Text(model.Company.Name).FontSize(15).Bold().FontColor(Colors.Black);
                        col.Item().Text(model.Company.Address).FontSize(8.5f).FontColor(Colors.Black);
                    });
                    row.ConstantItem(170).Column(col =>
                    {
                        col.Item().AlignLeft().Text("ورقة مصنعية خياطة").FontSize(13).Bold();
                        col.Item().AlignLeft().Text(model.OrderNumber).FontSize(9);
                    });
                });

                header.Item().PaddingTop(4).LineHorizontal(0.8f).LineColor(Colors.Black);
            });

            page.Content().ContentFromRightToLeft().PaddingTop(6).Column(column =>
            {
                column.Item().Text(text =>
                {
                    text.Span($"العميل: {model.CustomerName}   ·   الصنف: {model.ProductName ?? "—"}")
                        .DirectionFromRightToLeft();
                });
                column.Item().Text(text =>
                {
                    text.Span($"نوع التشغيل: {model.ModeLabel}   ·   الكمية: {(model.Qty).ToString("N0", CultureInfo.InvariantCulture)} قطعة")
                        .DirectionFromRightToLeft();
                });
                column.Item().Text(text =>
                {
                    text.Span($"التاريخ: {model.OrderDate:dd/MM/yyyy}   ·   التسليم: {model.DueDate:dd/MM/yyyy}")
                        .DirectionFromRightToLeft();
                });

                column.Item().PaddingTop(6).Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.RelativeColumn(3);
                        columns.ConstantColumn(58);
                        columns.ConstantColumn(72);
                        columns.ConstantColumn(78);
                    });

                    table.Header(header =>
                    {
                        header.Cell().BorderBottom(0.8f).BorderColor(Colors.Black).PaddingVertical(4).PaddingHorizontal(3)
                            .Text(text => text.Span("المرحلة").DirectionFromRightToLeft().Bold());
                        header.Cell().BorderBottom(0.8f).BorderColor(Colors.Black).PaddingVertical(4).PaddingHorizontal(3)
                            .Text(text => text.Span("الكمية").DirectionFromRightToLeft().Bold());
                        header.Cell().BorderBottom(0.8f).BorderColor(Colors.Black).PaddingVertical(4).PaddingHorizontal(3)
                            .Text(text => text.Span("للوحدة").DirectionFromRightToLeft().Bold());
                        header.Cell().BorderBottom(0.8f).BorderColor(Colors.Black).PaddingVertical(4).PaddingHorizontal(3)
                            .Text(text => text.Span("الإجمالي").DirectionFromRightToLeft().Bold());
                    });

                    foreach (var row in model.Rows)
                    {
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Grey.Medium).PaddingVertical(3).PaddingHorizontal(3)
                            .Text(text => text.Span(row.Stage).DirectionFromRightToLeft());
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Grey.Medium).PaddingVertical(3).PaddingHorizontal(3)
                            .Text(text => text.Span(row.Qty).DirectionFromRightToLeft());
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Grey.Medium).PaddingVertical(3).PaddingHorizontal(3)
                            .Text(text => text.Span(row.FeePerPiece).DirectionFromRightToLeft());
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Grey.Medium).PaddingVertical(3).PaddingHorizontal(3)
                            .Text(text => text.Span(row.Fee).DirectionFromRightToLeft());
                    }
                });

                column.Item().PaddingTop(6).Row(row =>
                {
                    row.RelativeItem().Text(text => text.Span($"مصنعية القطعة: {(model.FeePerPiece).ToString("N2", CultureInfo.InvariantCulture)}").Bold()
                        .DirectionFromRightToLeft());
                    row.RelativeItem().AlignLeft().Text(text => text.Span($"إجمالي المصنعية: {(model.TotalFee).ToString("N2", CultureInfo.InvariantCulture)}").Bold());
                });

                if (!string.IsNullOrWhiteSpace(model.Note))
                {
                    column.Item().PaddingTop(6).Text(text => text.Span(model.Note).FontSize(9)
                        .DirectionFromRightToLeft());
                }

                column.Item().PaddingTop(14).Row(row =>
                {
                    row.RelativeItem().Text(text => text.Span("توقيع المستلم: ................")
                        .DirectionFromRightToLeft());
                    row.RelativeItem().AlignLeft().Text(text => text.Span("توقيع الورشة: ................"));
                });
            });

            page.Footer().AlignCenter().Text(text =>
            {
                text.Span("ورقة مصنعية من نظام علام تكستايل").FontSize(8).FontColor(Colors.Grey.Darken1);
            });
        });
    });
}
