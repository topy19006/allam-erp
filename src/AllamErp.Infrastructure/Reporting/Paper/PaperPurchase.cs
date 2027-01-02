using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace AllamErp.Infrastructure.Reporting.Paper;

/// <summary>
/// أمر شراء كمستند مورد رسمي: ترويسة الشركة، بيانات المورد كاملة، البنود، ثم
/// قبل الضريبة + الضريبة + الإجمالي — والتلاتة محسوبين من البنود نفسها مش أرقام مكتوبة بإيدها.
/// </summary>
public sealed record PurchaseOrderPaperModel(
    PaperCompany Company,
    string Number,
    DateOnly Date,
    DateOnly? ExpectedDate,
    string SupplierName,
    string? SupplierCr,
    string? SupplierTaxId,
    string? SupplierAddress,
    string? SupplierPhone,
    PaperTable Lines,
    decimal Subtotal,
    decimal VatAmount,
    decimal Total,
    string? Notes,
    IReadOnlyList<PaperSignature> Signatures,
    string FooterNote);

/// <summary>
/// إذن استلام البضاعة: بيخرج مع الخزنة ومع البضاعة نفسها — مورد، أمر الشراء، المخزن،
/// والبنود بالكميات المستلمة والمرفوضة، وتوقيعات المستلم وأمين المخزن.
/// </summary>
public sealed record GoodsReceiptPaperModel(
    PaperCompany Company,
    string Number,
    DateOnly Date,
    string SupplierName,
    string? SupplierCr,
    string? SupplierTaxId,
    string? SupplierAddress,
    string? SupplierPhone,
    string? PoNumber,
    string? WarehouseName,
    string ReceivedBy,
    string StoreKeeper,
    PaperTable Lines,
    decimal Total,
    string? Notes,
    IReadOnlyList<PaperSignature> Signatures,
    string FooterNote);

/// <summary>ورق المشتريات: أمر الشراء وإذن الاستلام.</summary>
/// <summary>
/// سلّم أمر الشراء كما بيطبع: قبل الضريبة + الضريبة = الإجمالي. التست بيجمع المطبوع نفسه.
/// </summary>
public static class PurchaseTotals
{
    public static IReadOnlyList<(string Label, string Value)> Rows(PurchaseOrderPaperModel model) => new[]
    {
        ("قبل الضريبة", Money(model.Subtotal)),
        ("الضريبة", Money(model.VatAmount)),
        ("الإجمالي", Money(model.Total))
    };

    private static string Money(decimal value) => value.ToString("N2", System.Globalization.CultureInfo.InvariantCulture);
}

public static class PaperPurchase
{
    public static IDocument PurchaseOrder(PurchaseOrderPaperModel model) =>
        Document.Create(container => container.Page(page => PurchaseOrderPage(page, model)));

    /// <summary>أوامر شراء كتير في ملف واحد — صفحة لكل أمر، كل واحدة كاملة بترويسة الشركة.</summary>
    public static IDocument PurchaseOrders(IReadOnlyList<PurchaseOrderPaperModel> models) =>
        Document.Create(container =>
        {
            foreach (var model in models)
                container.Page(page => PurchaseOrderPage(page, model));
        });

    private static void PurchaseOrderPage(PageDescriptor page, PurchaseOrderPaperModel model)
    {
        {
            AllamPaper.Setup(page);
            page.Content().Column(column =>
            {
                column.Item().Element(c => AllamPaperV2.Identity(c, model.Company));

                column.Item().Element(c => AllamPaperV2.Title(c, "أمر شراء", "PURCHASE ORDER",
                    ("رقم الأمر", model.Number),
                    ("التاريخ", Day(model.Date)),
                    ("التوريد المتوقع", model.ExpectedDate is { } expected ? Day(expected) : null)));

                var supplierCells = Cells(
                    ("المورد", model.SupplierName),
                    ("السجل التجاري", model.SupplierCr),
                    ("البطاقة الضريبية", model.SupplierTaxId),
                    ("العنوان", model.SupplierAddress),
                    ("التليفون", model.SupplierPhone));
                if (supplierCells.Length > 0)
                {
                    column.Item().Element(c => AllamPaperV2.Section(c, "01", "بيانات المورد"));
                    column.Item().Element(c => AllamPaperV2.CellRow(c, supplierCells));
                }

                column.Item().Element(c => AllamPaperV2.Section(c, "02", "بنود الأمر",
                    $"{model.Lines.Rows.Count} بند"));
                column.Item().Element(c => AllamPaperV2.Table(c, model.Lines));

                column.Item().PaddingTop(3f, Unit.Millimetre).Row(row =>
                {
                    row.RelativeItem().Element(c => AllamPaperV2.GrandTotal(c, "الإجمالي", model.Total));

                    row.ConstantItem(96, Unit.Millimetre).Column(col =>
                    {
                        foreach (var (label, value) in PurchaseTotals.Rows(model))
                            col.Item().Element(c => AllamPaperV2.FactRows(c, (label, value)));
                    });
                });

                column.Item().PaddingTop(2f, Unit.Millimetre)
                    .Element(c => AllamPaperV2.Notes(c, "ملاحظات وشروط التوريد", model.Notes, 16f));

                column.Item().Element(c => AllamPaperV2.SignatureBoxes(c, model.Signatures));
            });

            AllamPaperV2.Footer(page, "أمر شراء", model.Number, Printed(), null);
        }
    }

    public static IDocument GoodsReceipt(GoodsReceiptPaperModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            AllamPaper.Setup(page);
            page.Content().Column(column =>
            {
                column.Item().Element(c => AllamPaperV2.Identity(c, model.Company));

                column.Item().Element(c => AllamPaperV2.Title(c, "إذن استلام", "GOODS RECEIPT NOTE",
                    ("رقم الإذن", model.Number),
                    ("التاريخ", Day(model.Date)),
                    ("أمر الشراء", model.PoNumber)));

                var cells = Cells(
                    ("المورد", model.SupplierName),
                    ("السجل التجاري", model.SupplierCr),
                    ("البطاقة الضريبية", model.SupplierTaxId),
                    ("العنوان", model.SupplierAddress),
                    ("التليفون", model.SupplierPhone),
                    ("المخزن", model.WarehouseName),
                    ("المستلم", model.ReceivedBy),
                    ("أمين المخزن", model.StoreKeeper));
                if (cells.Length > 0)
                {
                    column.Item().Element(c => AllamPaperV2.Section(c, "01", "بيانات الاستلام"));
                    column.Item().Element(c => AllamPaperV2.CellRow(c, cells));
                }

                column.Item().Element(c => AllamPaperV2.Section(c, "02", "البنود المستلمة",
                    $"{model.Lines.Rows.Count} بند"));
                column.Item().Element(c => AllamPaperV2.Table(c, model.Lines));

                column.Item().PaddingTop(3f, Unit.Millimetre).Row(row =>
                {
                    row.RelativeItem().Element(c => AllamPaperV2.GrandTotal(c, "إجمالي القيمة", model.Total));
                    row.ConstantItem(96, Unit.Millimetre).Column(col =>
                    {
                        col.Item().Element(c => AllamPaperV2.Caption(c, "عدد البنود"));
                        col.Item().PaddingTop(0.8f, Unit.Millimetre)
                            .Element(c => AllamPaperV2.Rtl(c,
                                model.Lines.Rows.Count.ToString("N0", CultureInfo.InvariantCulture), 6.6f));
                    });
                });

                column.Item().PaddingTop(2f, Unit.Millimetre)
                    .Element(c => AllamPaperV2.Notes(c, "ملاحظات الاستلام", model.Notes, 16f));

                column.Item().Element(c => AllamPaperV2.SignatureBoxes(c, model.Signatures));
            });

            AllamPaperV2.Footer(page, "إذن استلام", model.Number, Printed(), null);
        });
    });

    /// <summary>خانات بيانات: الفاضي بيتشال خالص بدل ما يطلع «—» على الورق.</summary>
    private static (string Label, string? Value)[] Cells(params (string Label, string? Value)[] cells) =>
        cells.Where(cell => !string.IsNullOrWhiteSpace(cell.Value)).ToArray();

    private static string Day(DateOnly date) => date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

    private static string Printed() => DateTime.Now.ToString("dd/MM/yyyy · HH:mm", CultureInfo.InvariantCulture);
}
