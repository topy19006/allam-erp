using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace AllamErp.Infrastructure.Reporting.Paper;

/// <summary>سطر في الإشعار الدائن: الصنف والكمية والمبلغ وقرر الجودة.</summary>
public sealed record CreditNoteLinePaper(string Description, decimal Qty, decimal Amount, string ReturnAction);

/// <summary>
/// إشعار دائن — مستند ضريبي بيتسلّم للعميل لما بيرجّع بضاعة. بيعرض الفاتورة الأصلية
/// **قبل وبعد** الإشعار، وسبب الإرجاع، والمبلغ كتابةً. قبله كان الإشعار بيعيش في الداتابيز
/// وبس: الفاتورة بتتعدّل على الشاشة والعميل مالوش ورقة تشرح التعديل.
/// </summary>
public sealed record CreditNotePaperModel(
    PaperCompany Company,
    string Number,
    DateOnly IssueDate,
    string CustomerName,
    string? CustomerCode,
    string InvoiceNumber,
    DateOnly InvoiceDate,
    decimal InvoiceTotal,
    decimal CreditTotal,
    string? Reason,
    IReadOnlyList<CreditNoteLinePaper> Lines,
    decimal Subtotal,
    decimal VatAmount,
    decimal VatRatePct,
    decimal Total,
    string AmountInWords,
    IReadOnlyList<PaperSignature> Signatures,
    string FooterNote,
    string? PrintedBy = null);

/// <summary>
/// سلّم مجاميع الإشعار الدائن كما بيطبع: صافي + ضريبة = إجمالي الإشعار، ثم الفاتورة الأصلية
/// وبعد الإشعار. الأرقام كلها من الموديل — والتست بيجمع المطبوع نفسه ويتأكد إنه بيقفل.
/// </summary>
public static class CreditNoteTotals
{
    public static IReadOnlyList<(string Label, string Value, bool Bold)> Rows(CreditNotePaperModel model) => new[]
    {
        ("الصافي", Money(model.Subtotal), false),
        ($"ضريبة {model.VatRatePct.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}٪",
            Money(model.VatAmount), false),
        ("إجمالي الإشعار", Money(model.Total), true),
        // الفاتورة الأصلية قبل وبعد: العميل لازم يشوف «فاكتورتك كانت كذا وبقت كذا».
        ("الفاتورة الأصلية", Money(model.InvoiceTotal), false),
        ("بعد الإشعار", Money(model.InvoiceTotal - model.CreditTotal), true)
    };

    private static string Money(decimal value) => value.ToString("N2", System.Globalization.CultureInfo.InvariantCulture);
}

public static class PaperCreditNote
{
    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
    private static string Day(DateOnly value) => value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    public static IDocument Document(CreditNotePaperModel model)
    {
        if (model.Lines.Count == 0)
            throw new AllamErp.Domain.Common.DomainException("الإشعار مفيهوش سطور — مفيش ورقة تتطبع");

        // فحص صف-بصف: الصافي + الضريبة = الإجمالي، ومجموع السطور = الصافي.
        var linesTotal = model.Lines.Sum(l => l.Amount);
        if (linesTotal != model.Subtotal)
            throw new AllamErp.Domain.Common.DomainException(
                $"الإشعار {model.Number}: مجموع السطور {Money(linesTotal)} ≠ الصافي {Money(model.Subtotal)}");
        if (model.Subtotal + model.VatAmount != model.Total)
            throw new AllamErp.Domain.Common.DomainException(
                $"الإشعار {model.Number}: الصافي + الضريبة {Money(model.Subtotal + model.VatAmount)} ≠ الإجمالي {Money(model.Total)}");

        ArabicFonts.Prepare();
        return QuestPDF.Fluent.Document.Create(container => container.Page(page =>
        {
            AllamPaper.Setup(page);

            page.Content().Column(column =>
            {
                column.Item().Element(c => AllamPaperV2.Identity(c, model.Company));
                column.Item().Element(c => AllamPaperV2.Title(c, "إشعار دائن", "CREDIT NOTE",
                    ("رقم الإشعار", model.Number),
                    ("التاريخ", Day(model.IssueDate))));

                column.Item().Element(c => AllamPaperV2.Section(c, "01", "بيانات الإشعار", model.Reason));
                column.Item().Element(c => AllamPaperV2.CellRow(c,
                    ("العميل", model.CustomerName),
                    ("كود العميل", model.CustomerCode),
                    ("الفاتورة الأصلية", model.InvoiceNumber),
                    ("تاريخ الفاتورة", Day(model.InvoiceDate))));

                column.Item().Element(c => AllamPaperV2.Section(c, "02", "البنود المرتجعة",
                    $"{model.Lines.Count} بند"));

                column.Item().Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(24);
                        columns.RelativeColumn(3);
                        columns.ConstantColumn(56);
                        columns.ConstantColumn(70);
                        columns.ConstantColumn(64);
                    });

                    table.Header(header =>
                    {
                        foreach (var title in new[] { "#", "الوصف", "الكمية", "قرار الجودة", "المبلغ" })
                        {
                            header.Cell().BorderBottom(0.8f).BorderColor(Colors.Black)
                                .PaddingBottom(2).PaddingTop(2).AlignCenter()
                                .Element(c => AllamPaperV2.Caption(c, title));
                        }
                    });

                    var index = 1;
                    foreach (var line in model.Lines)
                    {
                        void Cell(IContainer c, string text, bool bold = false) =>
                            AllamPaperV2.LtrText(c, text, 7.5f, bold);

                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2).PaddingBottom(2)
                            .Element(c => Cell(c, index.ToString(CultureInfo.InvariantCulture)));
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2).PaddingBottom(2)
                            .Element(c => AllamPaperV2.Strong(c, line.Description, 7.5f, rightAligned: true));
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2).PaddingBottom(2)
                            .Element(c => Cell(c, line.Qty.ToString("0.###", CultureInfo.InvariantCulture)));
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2).PaddingBottom(2)
                            .Element(c => AllamPaperV2.Rtl(c, line.ReturnAction, 7.5f));
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(2).PaddingBottom(2)
                            .Element(c => Cell(c, Money(line.Amount), bold: true));
                        index++;
                    }
                });

                column.Item().PaddingTop(4).Row(row =>
                {
                    row.RelativeItem().Column(col =>
                    {
                        AllamPaperV2.GrandTotal(col.Item(), "إجمالي الإشعار", model.Total);
                        col.Item().PaddingTop(3).Element(c => AllamPaperV2.Caption(c, $"المبلغ كتابةً: {model.AmountInWords}"));
                    });

                    row.ConstantItem(150).Column(col =>
                    {
                        void Line(string label, string value, bool bold = false)
                        {
                            col.Item().PaddingTop(2).Row(r =>
                            {
                                r.RelativeItem().AlignLeft().Element(c => AllamPaperV2.Rtl(c, label, 8f));
                                r.ConstantItem(82).AlignRight().PaddingRight(6)
                                    .Element(c => AllamPaperV2.LtrText(c, value, bold ? 9.5f : 8.5f, bold));
                            });
                        }

                        foreach (var (label, value, bold) in CreditNoteTotals.Rows(model))
                        {
                            Line(label, value, bold);
                        }
                    });
                });

                column.Item().PaddingTop(6).Element(c => AllamPaperV2.SignatureBoxes(c, model.Signatures));
                column.Item().PaddingTop(3).Element(c => AllamPaperV2.Caption(c, model.FooterNote));
            });

            AllamPaperV2.Footer(page, "إشعار دائن", model.Number,
                DateTime.Now.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture), model.PrintedBy);
        }));
    }
}
