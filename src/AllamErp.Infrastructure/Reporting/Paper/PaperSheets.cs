using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace AllamErp.Infrastructure.Reporting.Paper;

/// <summary>ورقة تكلفة: تكلفة القطعة والهامش ونقطة التعادل وسيناريوهات الحساسية.</summary>
public sealed record CostSheetPaperModel(
    PaperCompany Company,
    string Number,
    DateOnly Date,
    string CustomerName,
    string Garment,
    PaperStrip Strip,
    PaperTable CostLines,
    PaperTable Scenarios,
    string? Note,
    IReadOnlyList<PaperSignature> Signatures,
    string FooterNote);

/// <summary>إذن صرف مخزن: الأصناف المصروفة والرصيد بعد الصرف.</summary>
public sealed record WarehouseIssuePaperModel(
    PaperCompany Company,
    string Number,
    DateOnly Date,
    string Department,
    string? OrderNumber,
    string RequestedBy,
    string StoreKeeper,
    PaperStrip Strip,
    PaperTable Lines,
    string? Note,
    IReadOnlyList<PaperSignature> Signatures,
    string FooterNote);

/// <summary>إذن تسليم: المحتويات والكراتين والمستندات المرافقة والاستلام.</summary>
public sealed record DeliveryPaperModel(
    PaperCompany Company,
    string Number,
    DateOnly Date,
    string CustomerName,
    string? CustomerAddress,
    string? CustomerPhone,
    string? OrderNumber,
    string? Carrier,
    PaperStrip Strip,
    PaperTable Lines,
    IReadOnlyList<string> AttachedDocuments,
    string ReceiveText,
    string? Terms,
    IReadOnlyList<PaperSignature> Signatures,
    string FooterNote);

/// <summary>التقرير الشهري — صفحتين: أرقام وأوامر، وبعدها أقسام وأعمار مستحقات.</summary>
public sealed record ReportPaperModel(
    PaperCompany Company,
    string Title,
    DateOnly FromDate,
    DateOnly ToDate,
    PaperStrip Strip,
    PaperTable Orders,
    PaperTable Departments,
    PaperTable Aging,
    string? Note,
    string FooterNote);

public static class PaperSheets
{
    public static IDocument CostSheet(CostSheetPaperModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            AllamPaper.Setup(page);
            page.Content().Column(column =>
            {
                column.Item().Element(c => AllamPaper.Header(c, model.Company, "ورقة تكلفة", model.Number, model.Date));
                column.Item().Element(c => AllamPaper.NumberStrip(c, model.Strip));
                column.Item().Element(c => AllamPaper.Rtl(c, $"العميل: {model.CustomerName}  ·  {model.Garment}", 9.5f, bold: true));

                column.Item().Element(c => AllamPaper.Section(c, "بنود التكلفة"));
                column.Item().Element(c => AllamPaper.Table(c, model.CostLines));

                if (model.Scenarios.Rows.Count > 0)
                {
                    column.Item().Element(c => AllamPaper.Section(c, "سيناريوهات السعر"));
                    column.Item().Element(c => AllamPaper.Table(c, model.Scenarios));
                }

                if (!string.IsNullOrWhiteSpace(model.Note))
                    column.Item().PaddingTop(6).Element(c => AllamPaper.Rtl(c, model.Note!, 8f));

                column.Item().Element(c => AllamPaper.Signatures(c, model.Signatures));
            });
            AllamPaper.Footer(page, model.FooterNote, DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
        });
    });

    public static IDocument WarehouseIssue(WarehouseIssuePaperModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            AllamPaper.Setup(page);
            page.Content().Column(column =>
            {
                column.Item().Element(c => AllamPaper.Header(c, model.Company, "إذن صرف مخزن", model.Number, model.Date));
                column.Item().Element(c => AllamPaper.NumberStrip(c, model.Strip));

                column.Item().Row(row =>
                {
                    row.RelativeItem().Column(col =>
                    {
                        col.Item().Element(c => AllamPaper.Rtl(c, $"القسم: {model.Department}", 9.5f, bold: true));
                        if (!string.IsNullOrWhiteSpace(model.OrderNumber))
                            col.Item().Element(c => AllamPaper.Rtl(c, $"أمر شغل: {AllamPaper.Ltr(model.OrderNumber!)}", 8.5f));
                    });
                    row.ConstantItem(200).Column(col =>
                    {
                        col.Item().Element(c => AllamPaper.Rtl(c, $"طلب الصرف: {model.RequestedBy}", 8.5f));
                        col.Item().Element(c => AllamPaper.Rtl(c, $"أمين المخزن: {model.StoreKeeper}", 8.5f));
                    });
                });

                column.Item().Element(c => AllamPaper.Section(c, "الأصناف"));
                column.Item().Element(c => AllamPaper.Table(c, model.Lines));

                if (!string.IsNullOrWhiteSpace(model.Note))
                    column.Item().PaddingTop(6).Element(c => AllamPaper.Rtl(c, model.Note!, 8f));

                column.Item().Element(c => AllamPaper.Signatures(c, model.Signatures));
            });
            AllamPaper.Footer(page, model.FooterNote, DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
        });
    });

    public static IDocument Delivery(DeliveryPaperModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            AllamPaper.Setup(page);
            page.Content().Column(column =>
            {
                column.Item().Element(c => AllamPaper.Header(c, model.Company, "إذن تسليم", model.Number, model.Date));
                column.Item().Element(c => AllamPaper.NumberStrip(c, model.Strip));

                column.Item().Row(row =>
                {
                    row.RelativeItem().Column(col =>
                    {
                        col.Item().Element(c => AllamPaper.Rtl(c, $"العميل: {model.CustomerName}", 9.5f, bold: true));
                        if (!string.IsNullOrWhiteSpace(model.CustomerAddress))
                            col.Item().Element(c => AllamPaper.Rtl(c, model.CustomerAddress!, 8.5f));
                        if (!string.IsNullOrWhiteSpace(model.CustomerPhone))
                            col.Item().Element(c => AllamPaper.Rtl(c, $"تليفون: {AllamPaper.Ltr(model.CustomerPhone!)}", 8.5f));
                    });
                    row.ConstantItem(190).Column(col =>
                    {
                        if (!string.IsNullOrWhiteSpace(model.OrderNumber))
                            col.Item().Element(c => AllamPaper.Rtl(c, $"أمر شغل: {AllamPaper.Ltr(model.OrderNumber!)}", 8.5f));
                        if (!string.IsNullOrWhiteSpace(model.Carrier))
                            col.Item().Element(c => AllamPaper.Rtl(c, $"النقل: {model.Carrier}", 8.5f));
                    });
                });

                column.Item().Element(c => AllamPaper.Section(c, "المحتويات"));
                column.Item().Element(c => AllamPaper.Table(c, model.Lines));

                if (model.AttachedDocuments.Count > 0)
                {
                    column.Item().Element(c => AllamPaper.Section(c, "المستندات المرافقة"));
                    column.Item().Element(c => AllamPaper.Rtl(c, string.Join("  ·  ", model.AttachedDocuments), 8.5f));
                }

                column.Item().Element(c => AllamPaper.Section(c, "الاستلام"));
                column.Item().Element(c => AllamPaper.Rtl(c, model.ReceiveText, 8.5f));
                if (!string.IsNullOrWhiteSpace(model.Terms))
                    column.Item().PaddingTop(4).Element(c => AllamPaper.Rtl(c, model.Terms!, 8f));

                column.Item().Element(c => AllamPaper.Signatures(c, model.Signatures));
            });
            AllamPaper.Footer(page, model.FooterNote, DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
        });
    });

    public static IDocument Report(ReportPaperModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            AllamPaper.Setup(page);
            page.Content().Column(column =>
            {
                column.Item().Element(c => AllamPaper.Header(c, model.Company, model.Title, "تقرير", model.FromDate));
                column.Item().Element(c => AllamPaper.Rtl(c, $"الفترة: {AllamPaper.Ltr(model.FromDate.ToString("yyyy-MM-dd"))} — {AllamPaper.Ltr(model.ToDate.ToString("yyyy-MM-dd"))}", 9f));
                column.Item().Element(c => AllamPaper.NumberStrip(c, model.Strip));

                column.Item().Element(c => AllamPaper.Section(c, "أوامر الشهر"));
                column.Item().Element(c => AllamPaper.Table(c, model.Orders));
            });
            AllamPaper.Footer(page, model.FooterNote, DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
        });

        container.Page(page =>
        {
            AllamPaper.Setup(page);
            page.Content().Column(column =>
            {
                column.Item().Element(c => AllamPaper.Strong(c, model.Title, 13f, rightAligned: true));
                AllamPaper.Rule(column.Item());

                column.Item().Element(c => AllamPaper.Section(c, "الأقسام"));
                column.Item().Element(c => AllamPaper.Table(c, model.Departments));

                column.Item().Element(c => AllamPaper.Section(c, "أعمار المستحقات"));
                column.Item().Element(c => AllamPaper.Table(c, model.Aging));

                if (!string.IsNullOrWhiteSpace(model.Note))
                    column.Item().PaddingTop(8).Element(c => AllamPaper.Rtl(c, model.Note!, 8.5f));
            });
            AllamPaper.Footer(page, model.FooterNote, DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
        });
    });
}
