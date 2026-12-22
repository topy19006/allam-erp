namespace AllamErp.Domain.Entities;

/// <summary>مصفوفة ألوان القماش: لون القماش وإيه اللي هيتطبع عليه وترتيبه في التجهيز.</summary>
public class PrintingFabricColor
{
    public int Id { get; set; }
    public int JobId { get; set; }
    public string FabricColorName { get; set; } = string.Empty;
    public int PrintOrder { get; set; }
    public string? Notes { get; set; }
    public PrintingJob? Job { get; set; }
    public ICollection<PrintingFabricColorLine> Lines { get; set; } = new List<PrintingFabricColorLine>();
}

/// <summary>لون مطبوع على لون قماش واحد.</summary>
public class PrintingFabricColorLine
{
    public int Id { get; set; }
    public int FabricColorId { get; set; }
    public int ColorNo { get; set; }
    public string ColorName { get; set; } = string.Empty;
    public string? ScreenNo { get; set; }
    public PrintingFabricColor? FabricColor { get; set; }
}

/// <summary>
/// سند صرف أو إرجاع خامات طباعة مربوط بأمر طباعة. الصرف بيخرج من المخزن بالتكلفة المتوسطة،
/// والإرجاع بيرجّعها — والتكلفة الفعلية للأمر بتتحدث لوحدها من صافي السندات.
/// </summary>
public class PrintingMaterialIssue
{
    public int Id { get; set; }
    public int JobId { get; set; }
    public string IssueNumber { get; set; } = string.Empty;
    /// <summary>issue = صرف، return = إرجاع.</summary>
    public string Kind { get; set; } = "issue";
    public int WarehouseId { get; set; }
    public DateOnly IssueDate { get; set; }
    public decimal TotalCost { get; set; }
    public string? Notes { get; set; }
    public int? JournalEntryId { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? CreatedByUserId { get; set; }
    public PrintingJob? Job { get; set; }
    public ICollection<PrintingMaterialIssueLine> Lines { get; set; } = new List<PrintingMaterialIssueLine>();
}

public class PrintingMaterialIssueLine
{
    public int Id { get; set; }
    public int IssueId { get; set; }
    public int ItemId { get; set; }
    public decimal Qty { get; set; }
    public decimal UnitCost { get; set; }
    public decimal TotalCost { get; set; }
    public int? StockMovementId { get; set; }
    public PrintingMaterialIssue? Issue { get; set; }
}

/// <summary>سند تسوية وإغلاق أمر الطباعة: المحصّل، الخصم بموافقة، الفرق، ومين قفل الأمر وإمتى.</summary>
public class PrintingSettlement
{
    public int Id { get; set; }
    public int JobId { get; set; }
    public DateOnly SettleDate { get; set; }
    public decimal AmountDue { get; set; }
    public decimal Collected { get; set; }
    public decimal Discount { get; set; }
    public decimal Difference { get; set; }
    public string Method { get; set; } = "cash";
    public string? Notes { get; set; }
    public int? ApprovalId { get; set; }
    public int? ClosedByUserId { get; set; }
    public string? ClosedByName { get; set; }
    public DateTime CreatedAt { get; set; }
    public PrintingJob? Job { get; set; }
}
