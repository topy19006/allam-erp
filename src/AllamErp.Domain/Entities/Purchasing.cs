namespace AllamErp.Domain.Entities;

/// <summary>
/// شحنة خامة بتاريخ صلاحية. الحبر والإيمولشن والفيلم بيفسدوا، فكل استلام بيسجّل شحنة،
/// والصرف بيمشي على الشحنات الأقرب انتهاءً الأول، والمصروف من شحنة منتهية بيتمنع.
/// </summary>
public class ItemBatch
{
    public int Id { get; set; }
    public int ItemId { get; set; }
    public int WarehouseId { get; set; }
    public string LotNo { get; set; } = string.Empty;
    public DateOnly? ExpiryDate { get; set; }
    public decimal QtyReceived { get; set; }
    public decimal QtyRemaining { get; set; }
    public decimal UnitCost { get; set; }
    public int? SupplierId { get; set; }
    public int? GoodsReceiptLineId { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>تحويل مخزني بموافقة: بيتعمل مسودة، والرصيد ما بيتحركش غير لما يتعتمد.</summary>
public class StockTransfer
{
    public int Id { get; set; }
    public string TransferNumber { get; set; } = string.Empty;
    public int FromWarehouseId { get; set; }
    public int ToWarehouseId { get; set; }
    public DateOnly TransferDate { get; set; }
    public string Status { get; set; } = "draft";
    public string? Notes { get; set; }
    public int? CreatedByUserId { get; set; }
    public int? ApprovedByUserId { get; set; }
    public DateTime? ApprovedAt { get; set; }
    /// <summary>خطوة الإرسال: خرج من المخزن المرسل وبقى «في الطريق» لحد الاستلام.</summary>
    public DateTime? SentAt { get; set; }
    public int? SentByUserId { get; set; }
    /// <summary>خطوة الاستلام: دخل المخزن المستلم.</summary>
    public DateTime? ReceivedAt { get; set; }
    public int? ReceivedByUserId { get; set; }
    /// <summary>بعد المدة دي من غير استلام، التحويل بيتقفل تلقائيًا كتنبيه.</summary>
    public DateTime? AutoCloseAt { get; set; }
    public string? CloseReason { get; set; }
    public DateTime CreatedAt { get; set; }
    public ICollection<StockTransferLine> Lines { get; set; } = new List<StockTransferLine>();
}

public class StockTransferLine
{
    public int Id { get; set; }
    public int TransferId { get; set; }
    public int ItemId { get; set; }
    public decimal Qty { get; set; }
    public decimal UnitCost { get; set; }
    /// <summary>توزيع الشحنات اللي اتنقلت (رقم الشحنة والكمية) — عشان الصلاحية تفضل معروفة في الطريق.</summary>
    public string? BatchJson { get; set; }
    public StockTransfer? Transfer { get; set; }
}

/// <summary>عهدة خامات في الورشة أو مع عامل: خرجت من المخزن ولسه مش مستهلكة.</summary>
public class WorkshopCustody
{
    public int Id { get; set; }
    public string CustodyNumber { get; set; } = string.Empty;
    public int WarehouseId { get; set; }
    public string CustodianName { get; set; } = string.Empty;
    public DateOnly IssueDate { get; set; }
    /// <summary>تاريخ الرجوع المتوقع — بعده العهدة متأخرة.</summary>
    public DateOnly? DueDate { get; set; }
    public int? CustodianEmployeeId { get; set; }
    public string Status { get; set; } = "open";
    public string? Notes { get; set; }
    public int? CreatedByUserId { get; set; }
    public DateTime CreatedAt { get; set; }
    public ICollection<WorkshopCustodyLine> Lines { get; set; } = new List<WorkshopCustodyLine>();
}

public class WorkshopCustodyLine
{
    public int Id { get; set; }
    public int CustodyId { get; set; }
    public int ItemId { get; set; }
    public decimal Qty { get; set; }
    public decimal ReturnedQty { get; set; }
    public decimal ConsumedQty { get; set; }
    public decimal UnitCost { get; set; }
    public WorkshopCustody? Custody { get; set; }
}

/// <summary>طلب شراء داخلي من الورشة أو المخزن: المدير يوافق عليه ويتحول لأمر شراء.</summary>
public class PurchaseRequest
{
    public int Id { get; set; }
    public string RequestNumber { get; set; } = string.Empty;
    public string RequesterName { get; set; } = string.Empty;
    public string Department { get; set; } = "workshop";
    public DateOnly RequestDate { get; set; }
    public string Status { get; set; } = "pending";
    public string? Notes { get; set; }
    public int? ApprovedByUserId { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public int? PurchaseOrderId { get; set; }
    public DateTime CreatedAt { get; set; }
    public ICollection<PurchaseRequestLine> Lines { get; set; } = new List<PurchaseRequestLine>();
}

public class PurchaseRequestLine
{
    public int Id { get; set; }
    public int RequestId { get; set; }
    public int ItemId { get; set; }
    public decimal Qty { get; set; }
    public string? Notes { get; set; }
    public PurchaseRequest? Request { get; set; }
}
