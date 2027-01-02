namespace AllamErp.Domain.Entities;

public class ItemCategory
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int? ParentId { get; set; }
    public bool IsDeleted { get; set; }
}

public class Item
{
    public int Id { get; set; }
    public string Sku { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int? CategoryId { get; set; }
    public string? BaseUnit { get; set; }
    public string? NameEn { get; set; }
    public decimal SalePrice { get; set; }
    public decimal MinQty { get; set; }
    public decimal AvgCost { get; set; }
    /// <summary>الصنف بيتتبع بالرول (من النظام القديم).</summary>
    public bool TrackedByRoll { get; set; }

    /// <summary>تصنيف خامات الطباعة: ink / emulsion / film / screen / other. باقي الأصناف فاضية.</summary>
    public string? MaterialKind { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsDeleted { get; set; }
    public DateTime CreatedAt { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}

public class Warehouse
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string NameAr { get; set; } = string.Empty;
    public string Kind { get; set; } = "raw";
    /// <summary>المخزن الأب في شجرة المخازن: مخزن القسم بيتبع المخزن المركزي.</summary>
    public int? ParentWarehouseId { get; set; }
    /// <summary>الفرع اللي المخزن بيتبعه (بند ١٨٣) — null يعني مخزن الشركة.</summary>
    public int? BranchId { get; set; }
    /// <summary>مسؤول المخزن (أمين المخزن) — للعرض والمسؤولية، مش مستخدم في الحساب.</summary>
    public string? ResponsibleName { get; set; }
    public bool IsDeleted { get; set; }
}

public class StockBalance
{
    public int Id { get; set; }
    public int ItemId { get; set; }
    public int WarehouseId { get; set; }
    public decimal Qty { get; set; }

    /// <summary>
    /// متوسط تكلفة المخزن ده تحديدًا (متوسط مرجح بيتحدّث مع كل استلام/رصيد افتتاحي/استلام تحويل).
    /// null = صف قديم قبل ما العمود يتضاف — القارئ بيرجع لمتوسط الصنف، فالبيانات القديمة بتتقيّم
    /// بنفس القيمة اللي كانت بتطلع قبل التغيير بالظبط.
    /// </summary>
    public decimal? AvgCost { get; set; }
    public DateTime UpdatedAt { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}

public class StockMovement
{
    public int Id { get; set; }
    public int ItemId { get; set; }
    public int WarehouseId { get; set; }
    public int? ToWarehouseId { get; set; }
    public string MovementType { get; set; } = "in";
    public int? BatchId { get; set; }
    public decimal Qty { get; set; }
    public decimal UnitCost { get; set; }
    public decimal TotalCost { get; set; }
    public int? ProductionOrderId { get; set; }
    public int? PrintingJobId { get; set; }
    /// <summary>حركة صرف/رجوع مرتبطة بأمر DTF — بيظهر في تكلفة الأمر وفي حركته.</summary>
    public int? DtfOrderId { get; set; }
    public string? ReferenceType { get; set; }
    public int? ReferenceId { get; set; }
    public string? Reason { get; set; }
    public int? CostCenterId { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? CreatedByUserId { get; set; }
}

/// <summary>
/// محجوز لـFIFO — **مؤجل**: المتوسط المرجح هو الشغال في كل مسارات التكلفة (WacCalculator)،
/// والجدول ده مش بيتكتب فيه أي صف ومش بيتقرأ في أي حساب.
/// </summary>
public class CostLayer
{
    public int Id { get; set; }
    public int ItemId { get; set; }
    public string SourceType { get; set; } = "receipt";
    public int? SourceMovementId { get; set; }
    public decimal QtyIn { get; set; }
    public decimal QtyRemaining { get; set; }
    public decimal UnitCost { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class PurchaseOrder
{
    public int Id { get; set; }
    public string PoNumber { get; set; } = string.Empty;
    public int SupplierId { get; set; }
    public DateOnly OrderDate { get; set; }
    public DateOnly? ExpectedDate { get; set; }
    public string Status { get; set; } = "draft";
    public int? ProductionOrderId { get; set; }
    public string? FollowUpOwner { get; set; }
    public decimal Subtotal { get; set; }
    public decimal VatAmount { get; set; }
    public decimal Total { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime CreatedAt { get; set; }
    /// <summary>موافقة على أمر الشراء فوق حد المبلغ: الطلب اللي اتعمل والمعتمد ومتى.</summary>
    public int? ApprovalRequestId { get; set; }
    public int? ApprovedByUserId { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public string? ApprovalNote { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
    public ICollection<PurchaseOrderLine> Lines { get; set; } = new List<PurchaseOrderLine>();
}

public class PurchaseOrderLine
{
    public int Id { get; set; }
    public int PoId { get; set; }
    public int ItemId { get; set; }
    public decimal Qty { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal VatRatePct { get; set; }
    public decimal ReceivedQty { get; set; }
    /// <summary>تاريخ التوريد المتفق عليه للسطر — أساس تنبيه تأخير التوريد.</summary>
    public DateOnly? ExpectedDate { get; set; }
    public PurchaseOrder? Po { get; set; }
}

/// <summary>
/// ملخص «آخر سعر» لكل (مورد، صنف): بيتحدّث مع كل أمر شراء، عشان شاشة مقارنة الأسعار
/// تقرا منه بدل ما تجمّع مئات آلاف السطور في كل فتحة.
/// </summary>
public class SupplierItemLastPrice
{
    public int Id { get; set; }
    public int SupplierId { get; set; }
    public int ItemId { get; set; }
    public decimal LastPrice { get; set; }
    public DateOnly LastDate { get; set; }
    public int LastPoLineId { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class GoodsReceipt
{
    public int Id { get; set; }
    public string ReceiptNumber { get; set; } = string.Empty;
    public int? PoId { get; set; }
    public int SupplierId { get; set; }
    public DateOnly ReceiptDate { get; set; }
    public decimal LandedCostTotal { get; set; }
    public string Status { get; set; } = "draft";
    public int? JournalEntryId { get; set; }
    public DateTime CreatedAt { get; set; }
    public ICollection<GoodsReceiptLine> Lines { get; set; } = new List<GoodsReceiptLine>();
}

public class GoodsReceiptLine
{
    public int Id { get; set; }
    public int ReceiptId { get; set; }
    public int ItemId { get; set; }
    public decimal ReceivedQty { get; set; }
    public decimal AcceptedQty { get; set; }
    public decimal RejectedQty { get; set; }
    public string? RejectReason { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal AllocatedLandedCost { get; set; }
    public string? LotNo { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    public GoodsReceipt? Receipt { get; set; }
}

public class SupplierReturn
{
    public int Id { get; set; }
    public string ReturnNumber { get; set; } = string.Empty;
    public int ReceiptId { get; set; }
    public int SupplierId { get; set; }
    public int ItemId { get; set; }
    public decimal Qty { get; set; }
    public decimal UnitCost { get; set; }
    public string? Reason { get; set; }
    public DateOnly ReturnDate { get; set; }
    public int? JournalEntryId { get; set; }
}

public class StockCount
{
    public int Id { get; set; }
    public string SessionNumber { get; set; } = string.Empty;
    public int WarehouseId { get; set; }
    public DateOnly CountDate { get; set; }
    public bool IsBlind { get; set; }
    public string Status { get; set; } = "draft";
    public int? ApprovedByUserId { get; set; }
    public DateTime? ApprovedAt { get; set; }
    /// <summary>المخزن مقفول للحركة من بداية الجرد لحد اعتماد التسوية.</summary>
    public bool LockWarehouse { get; set; } = true;
    public DateTime? LockedAt { get; set; }
    public DateTime? UnlockedAt { get; set; }
    public ICollection<StockCountLine> Lines { get; set; } = new List<StockCountLine>();
}

public class StockCountLine
{
    public int Id { get; set; }
    public int SessionId { get; set; }
    public int ItemId { get; set; }
    public decimal SystemQty { get; set; }
    public decimal CountedQty { get; set; }
    public decimal VarianceQty { get; set; }
    public string? VarianceReason { get; set; }
    public StockCount? Session { get; set; }
}
