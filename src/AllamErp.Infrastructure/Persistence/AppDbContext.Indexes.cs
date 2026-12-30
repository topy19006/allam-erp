using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>
/// فهارس المسارات الساخنة (مراجعة موديل البيانات، ٢٥ ديسمبر ٢٠٢٦).
/// سبب الوجود: معظم جداول المستندات مفيهاش علاقات EF (الأعمدة أرقام بس)، فـEF ماولّدش
/// فهارس على المفاتيح الأجنبية زي ما بيعمل مع العلاقات. النتيجة إن استعلامات زي
/// «مبيعات صنف» و«فواتير مورد» و«سطور فاتورة مورد» كانت بتعمل مسح كامل للجدول.
/// كل فهرس هنا مربوط باستعلام حقيقي في الخدمات، والقياس قبل/بعد في tools/Allam.Audit.
/// </summary>
public static class AppDbContextIndexes
{
    /// <summary>أسماء الفهارس اللي DatabaseIndexService بيتأكد منها على قواعد موجودة بالفعل.</summary>
    public static readonly (string Name, string Table, string[] Columns)[] HotPathIndexes =
    {
        ("IX_InvoiceLines_ItemId_InvoiceId", "InvoiceLines", new[] { "ItemId", "InvoiceId" }),
        ("IX_PurchaseOrderLines_ItemId_PoId", "PurchaseOrderLines", new[] { "ItemId", "PoId" }),
        ("IX_PurchaseOrderLines_PoId", "PurchaseOrderLines", new[] { "PoId" }),
        ("IX_PurchaseOrders_OrderDate_Id", "PurchaseOrders", new[] { "OrderDate", "Id" }),
        ("IX_PurchaseOrders_Status_OrderDate", "PurchaseOrders", new[] { "Status", "OrderDate" }),
        ("IX_GoodsReceiptLines_ItemId_ReceiptId", "GoodsReceiptLines", new[] { "ItemId", "ReceiptId" }),
        ("IX_QuoteLines_ItemId", "QuoteLines", new[] { "ItemId" }),
        ("IX_CreditNoteLines_ItemId", "CreditNoteLines", new[] { "ItemId" }),
        ("IX_MaterialIssueLines_ItemId", "MaterialIssueLines", new[] { "ItemId" }),
        ("IX_MaterialIssueLines_IssueId", "MaterialIssueLines", new[] { "IssueId" }),
        ("IX_OrderCostLines_ItemId", "OrderCostLines", new[] { "ItemId" }),
        ("IX_SupplierBillLines_BillId", "SupplierBillLines", new[] { "BillId" }),
        ("IX_SupplierBillLines_ItemId", "SupplierBillLines", new[] { "ItemId" }),
        ("IX_OrderComponents_ProductionOrderId", "OrderComponents", new[] { "ProductionOrderId" }),
        ("IX_SupplierBills_SupplierId_BillDate", "SupplierBills", new[] { "SupplierId", "BillDate" }),
        ("IX_CreditNotes_CustomerId_IssueDate", "CreditNotes", new[] { "CustomerId", "IssueDate" }),
        ("IX_CreditNotes_InvoiceId", "CreditNotes", new[] { "InvoiceId" }),
        ("IX_Quotes_CustomerId_QuoteDate", "Quotes", new[] { "CustomerId", "QuoteDate" }),
        ("IX_GoodsReceipts_SupplierId_ReceiptDate", "GoodsReceipts", new[] { "SupplierId", "ReceiptDate" }),
        ("IX_GoodsReceipts_PoId", "GoodsReceipts", new[] { "PoId" }),
        ("IX_PrintingJobs_CustomerId", "PrintingJobs", new[] { "CustomerId" }),
        ("IX_PrintingJobs_ProductionOrderId", "PrintingJobs", new[] { "ProductionOrderId" }),
        ("IX_MaterialIssues_ProductionOrderId", "MaterialIssues", new[] { "ProductionOrderId" }),
        ("IX_MaterialIssues_WarehouseId", "MaterialIssues", new[] { "WarehouseId" }),
        ("IX_DeliveryNotes_ProductionOrderId", "DeliveryNotes", new[] { "ProductionOrderId" }),
        ("IX_SublimationOrders_CustomerId_OrderDate", "SublimationOrders", new[] { "CustomerId", "OrderDate" }),
        ("IX_SublimationOrders_ProductionOrderId", "SublimationOrders", new[] { "ProductionOrderId" }),
        ("IX_ProductionLogs_EmployeeId_WorkDate", "ProductionLogs", new[] { "EmployeeId", "WorkDate" }),
        ("IX_Items_CategoryId", "Items", new[] { "CategoryId" }),
        // شاشة حركات المخزون: الصفحة والإجماليات بتلف على الأرصدة (صنف × مخزن) وبتقيس آخر حركة.
        ("IX_StockBalances_ItemId_WarehouseId", "StockBalances", new[] { "ItemId", "WarehouseId" }),
        ("IX_StockMovements_ItemId_CreatedAt", "StockMovements", new[] { "ItemId", "CreatedAt" }),
        ("IX_StockMovements_WarehouseId_CreatedAt", "StockMovements", new[] { "WarehouseId", "CreatedAt" }),
        // محرك الإنتاج: كل استعلام لتكلفة أمر أو هالكه كان بيمسح ٥٠٠ ألف سطر (قياس ٣٠ ديسمبر).
        ("IX_OrderCostLines_ProductionOrderId", "OrderCostLines", new[] { "ProductionOrderId" }),
        ("IX_WasteLogs_ProductionOrderId", "WasteLogs", new[] { "ProductionOrderId" }),
        ("IX_PrintingQualityIssues_JobId_IssueDate", "PrintingQualityIssues", new[] { "JobId", "IssueDate" }),
        ("IX_ProductionOrders_DueDate_Status", "ProductionOrders", new[] { "DueDate", "Status" }),
3c014b4 (أداء: فهارس مسارات الإنتاج، إزالة N+1 من المتأخرات، وjoins بدل قوائم مفاتيح في تقارير التكلفة والأقسام)
    };

    public static void ApplyHotPathIndexes(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<InvoiceLine>().HasIndex(x => new { x.ItemId, x.InvoiceId });
        modelBuilder.Entity<PurchaseOrderLine>().HasIndex(x => new { x.ItemId, x.PoId });
        modelBuilder.Entity<GoodsReceiptLine>().HasIndex(x => new { x.ItemId, x.ReceiptId });
        modelBuilder.Entity<QuoteLine>().HasIndex(x => x.ItemId);
        modelBuilder.Entity<CreditNoteLine>().HasIndex(x => x.ItemId);
        modelBuilder.Entity<MaterialIssueLine>().HasIndex(x => x.ItemId);
        modelBuilder.Entity<OrderCostLine>().HasIndex(x => x.ItemId);
        modelBuilder.Entity<SupplierBillLine>().HasIndex(x => x.BillId);
        modelBuilder.Entity<SupplierBillLine>().HasIndex(x => x.ItemId);
        modelBuilder.Entity<OrderComponent>().HasIndex(x => x.ProductionOrderId);
        modelBuilder.Entity<SupplierBill>().HasIndex(x => new { x.SupplierId, x.BillDate });
        modelBuilder.Entity<CreditNote>().HasIndex(x => new { x.CustomerId, x.IssueDate });
        modelBuilder.Entity<CreditNote>().HasIndex(x => x.InvoiceId);
        modelBuilder.Entity<Quote>().HasIndex(x => new { x.CustomerId, x.QuoteDate });
        modelBuilder.Entity<GoodsReceipt>().HasIndex(x => new { x.SupplierId, x.ReceiptDate });
        modelBuilder.Entity<GoodsReceipt>().HasIndex(x => x.PoId);
        modelBuilder.Entity<PrintingJob>().HasIndex(x => x.CustomerId);
        modelBuilder.Entity<PrintingJob>().HasIndex(x => x.ProductionOrderId);
        modelBuilder.Entity<MaterialIssue>().HasIndex(x => x.ProductionOrderId);
        modelBuilder.Entity<MaterialIssue>().HasIndex(x => x.WarehouseId);
        modelBuilder.Entity<DeliveryNote>().HasIndex(x => x.ProductionOrderId);
        modelBuilder.Entity<SublimationOrder>().HasIndex(x => new { x.CustomerId, x.OrderDate });
        modelBuilder.Entity<SublimationOrder>().HasIndex(x => x.ProductionOrderId);
        modelBuilder.Entity<ProductionLog>().HasIndex(x => new { x.EmployeeId, x.WorkDate });
        modelBuilder.Entity<Item>().HasIndex(x => x.CategoryId);
        modelBuilder.Entity<StockBalance>().HasIndex(x => new { x.ItemId, x.WarehouseId });
        modelBuilder.Entity<StockMovement>().HasIndex(x => new { x.ItemId, x.CreatedAt });
        modelBuilder.Entity<StockMovement>().HasIndex(x => new { x.WarehouseId, x.CreatedAt });
        modelBuilder.Entity<OrderCostLine>().HasIndex(x => x.ProductionOrderId);
        modelBuilder.Entity<WasteLog>().HasIndex(x => x.ProductionOrderId);
        modelBuilder.Entity<PrintingQualityIssue>().HasIndex(x => new { x.JobId, x.IssueDate });
        modelBuilder.Entity<ProductionOrder>().HasIndex(x => new { x.DueDate, x.Status });
3c014b4 (أداء: فهارس مسارات الإنتاج، إزالة N+1 من المتأخرات، وjoins بدل قوائم مفاتيح في تقارير التكلفة والأقسام)
    }
}
