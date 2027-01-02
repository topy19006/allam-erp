using System.Globalization;
using System.IO;
using AllamErp.Infrastructure.Reporting.Paper;
using AllamErp.Shared;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace AllamErp.Wpf.Services;

/// <summary>الورق المطبوع اللي بيطلع من الشاشات.</summary>
public enum PaperKind
{
    Invoice,
    WorkOrder,
    SilkCard,
    SewingCard,
    CostSheet,
    WarehouseIssue,
    Voucher,
    Delivery,
    PurchaseOrder,
    GoodsReceipt,
    CreditNote,
    Report
}

/// <summary>
/// طباعة الورق الرسمي: بياخد رقم السجل، يبني المستند من البيانات الحقيقية بنفس قوالب الورق،
/// ويحفظه PDF في مجلد الطباعة. مفيش بيانات تجريبية هنا — اللي بيطبع هو اللي في القاعدة.
/// </summary>
public sealed class PaperPrintService
{
    private readonly PaperDataService _data;

    public PaperPrintService(PaperDataService data) => _data = data;

    /// <summary>يحفظ المستند ويرجّع مساره — أو رسالة واضحة لو السجل مش موجود.</summary>
    public async Task<Result<string>> PrintAsync(PaperKind kind, int id, DateOnly? from = null, DateOnly? to = null,
        CancellationToken cancellationToken = default)
    {
        var built = await BuildAsync(kind, id, from, to, cancellationToken);
        if (built.Document is null)
            return Result.Failure<string>(new Error("paper.missing", "مفيش سجل بالرقم ده — اعمل تحديث واختار تاني"));

        var path = Path.Combine(PrintService.PrintFolder,
            $"{built.Stem}-{DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.pdf");

        try
        {
            built.Document.GeneratePdf(path);
            return Result.Success(path);
        }
        catch (Exception ex)
        {
            return Fail(ex, $"{kind}#{id}");
        }
    }

    /// <summary>
    /// أوامر شراء مختارة في ملف واحد — صفحة لكل أمر، كل صفحة مستند مورد كامل.
    /// نفس القالب اللي بيطلع من مركز الطباعة، مش تصدير جدول.
    /// </summary>
    public async Task<Result<string>> PrintPurchaseOrdersAsync(IReadOnlyList<int> ids,
        CancellationToken cancellationToken = default)
    {
        var models = new List<PurchaseOrderPaperModel>();
        foreach (var id in ids)
        {
            var model = await _data.PurchaseOrderAsync(id, cancellationToken);
            if (model is not null) models.Add(model);
        }

        if (models.Count == 0)
            return Result.Failure<string>(new Error("paper.missing", "مفيش أوامر شراء بالأرقام دي"));

        var path = Path.Combine(PrintService.PrintFolder,
            $"purchase-orders-{DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.pdf");
        try
        {
            PaperPurchase.PurchaseOrders(models).GeneratePdf(path);
            return Result.Success(path);
        }
        catch (Exception ex)
        {
            return Fail(ex, $"purchase-orders[{string.Join(',', ids)}]");
        }
    }

    /// <summary>عنوان الورق بالعربي — للعرض في الشاشة والرسائل.</summary>
    public static string Title(PaperKind kind) => kind switch
    {
        PaperKind.Invoice => "فاتورة ضريبية",
        PaperKind.WorkOrder => "أمر شغل",
        PaperKind.SilkCard => "كارت سلك سكرين",
        PaperKind.SewingCard => "كارت خياطة",
        PaperKind.CostSheet => "ورقة تكلفة",
        PaperKind.WarehouseIssue => "إذن صرف مخزن",
        PaperKind.Voucher => "قسيمة قبض / دفع",
        PaperKind.PurchaseOrder => "أمر شراء",
        PaperKind.GoodsReceipt => "إذن استلام",
        PaperKind.Delivery => "إذن تسليم",
        PaperKind.CreditNote => "إشعار دائن",
        _ => "تقرير المبيعات والإنتاج"
    };

    private sealed record BuiltDocument(IDocument? Document, string Stem);

    private async Task<BuiltDocument> BuildAsync(PaperKind kind, int id, DateOnly? from, DateOnly? to,
        CancellationToken cancellationToken)
    {
        switch (kind)
        {
            case PaperKind.Invoice:
            {
                var model = await _data.InvoiceAsync(id, cancellationToken);
                if (model is null) return new BuiltDocument(null, string.Empty);
                return new BuiltDocument(PaperDocuments.Invoice(model), $"invoice-{Safe(model.Number)}");
            }
            case PaperKind.WorkOrder:
            {
                var model = await _data.WorkOrderAsync(id, cancellationToken);
                if (model is null) return new BuiltDocument(null, string.Empty);
                return new BuiltDocument(PaperCards.WorkOrder(model), $"workorder-{Safe(model.Number)}");
            }
            case PaperKind.SilkCard:
            {
                var model = await _data.SilkCardAsync(id, cancellationToken);
                if (model is null) return new BuiltDocument(null, string.Empty);
                return new BuiltDocument(PaperCards.DepartmentCard(model), $"silk-{Safe(model.Number)}");
            }
            case PaperKind.SewingCard:
            {
                var model = await _data.SewingCardAsync(id, cancellationToken);
                if (model is null) return new BuiltDocument(null, string.Empty);
                return new BuiltDocument(PaperCards.DepartmentCard(model), $"sewing-{Safe(model.Number)}");
            }
            case PaperKind.CostSheet:
            {
                var model = await _data.CostSheetAsync(id, cancellationToken);
                if (model is null) return new BuiltDocument(null, string.Empty);
                return new BuiltDocument(PaperSheets.CostSheet(model), $"cost-{Safe(model.Number)}");
            }
            case PaperKind.WarehouseIssue:
            {
                var model = await _data.WarehouseIssueAsync(id, cancellationToken);
                if (model is null) return new BuiltDocument(null, string.Empty);
                return new BuiltDocument(PaperSheets.WarehouseIssue(model), $"issue-{Safe(model.Number)}");
            }
            case PaperKind.Voucher:
            {
                var model = await _data.VoucherAsync(id, cancellationToken);
                if (model is null) return new BuiltDocument(null, string.Empty);
                return new BuiltDocument(PaperCards.Voucher(model), $"voucher-{Safe(model.Number)}");
            }
            case PaperKind.Delivery:
            {
                var model = await _data.DeliveryAsync(id, cancellationToken);
                if (model is null) return new BuiltDocument(null, string.Empty);
                return new BuiltDocument(PaperSheets.Delivery(model), $"delivery-{Safe(model.Number)}");
            }
            case PaperKind.PurchaseOrder:
            {
                var model = await _data.PurchaseOrderAsync(id, cancellationToken);
                if (model is null) return new BuiltDocument(null, string.Empty);
                return new BuiltDocument(PaperPurchase.PurchaseOrder(model), $"purchase-{Safe(model.Number)}");
            }
            case PaperKind.CreditNote:
            {
                var model = await _data.CreditNoteAsync(id, cancellationToken);
                if (model is null) return new BuiltDocument(null, string.Empty);
                return new BuiltDocument(PaperCreditNote.Document(model), $"credit-{Safe(model.Number)}");
            }
            case PaperKind.GoodsReceipt:
            {
                var model = await _data.GoodsReceiptAsync(id, cancellationToken);
                if (model is null) return new BuiltDocument(null, string.Empty);
                return new BuiltDocument(PaperPurchase.GoodsReceipt(model), $"receipt-{Safe(model.Number)}");
            }
            default:
            {
                var today = DateOnly.FromDateTime(DateTime.Today);
                var start = from ?? new DateOnly(today.Year, today.Month, 1);
                var end = to ?? today;
                var model = await _data.ReportAsync(start, end, cancellationToken);
                return new BuiltDocument(PaperReports.Sales(model), $"report-{start:yyyyMMdd}-{end:yyyyMMdd}");
            }
        }
    }

    private static string Safe(string value)
    {
        var cleaned = new string(value.Where(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_').ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "doc" : cleaned;
    }

    /// <summary>
    /// فشل الطباعة: السبب الحقيقي بيتسجل (نوع الاستثناء + الرسالة + أول ٣ سطور من الـstack)،
    /// والمستخدم بيشوف سبب مفهوم + رقم مرجعي — مش «تعذر تجهيز الورق» وخلاص.
    /// </summary>
    private static Result<string> Fail(Exception exception, string context)
    {
        var error = AllamErp.Application.Services.PaperFailure.Describe(exception, context);
        Serilog.Log.Error("{PaperFailure}", error.Technical);
        return Result.Failure<string>(new Error("paper.failed", $"تعذر تجهيز الورق: {error.Display}"));
    }
}
