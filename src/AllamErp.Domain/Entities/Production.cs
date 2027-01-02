namespace AllamErp.Domain.Entities;

public class ProductionOrder : OrderBase
{
    public ProductionOrder()
    {
        // الخياطة افتراضيها تصنيع للغير أو لحسابي — مش طباعة للغير (شوف OperationModes.DefaultFor).
        Mode = OperationMode.CmtForOthers;
        Department = Departments.Sewing;
    }

    public int Id { get; set; }
    public string OrderNumber { get; set; } = string.Empty;
    public int CustomerId { get; set; }
    /// <summary>وصف نصي قديم لنوع التشغيل. الحقل الرسمي بقى <see cref="OrderBase.Mode"/>.</summary>
    public string ProductionMode { get; set; } = "cmt";

    public decimal TargetMarginPct { get; set; }
    public string? ProductName { get; set; }
    public string? PaymentTermsNote { get; set; }
    public string Status { get; set; } = "new";
    public DateOnly OrderDate { get; set; }
    public DateOnly DueDate { get; set; }
    public DateOnly? DeliveryDate { get; set; }
    public int Qty { get; set; }
    public decimal SalePrice { get; set; }
    /// <summary>تكلفة الطباعة للقطعة — تُحدَّث من أمر طباعة مرتبط (printing_cost_per_unit في القديم).</summary>
    public decimal PrintingCostPerPiece { get; set; }
    public decimal EstimatedCost { get; set; }
    public decimal ActualCost { get; set; }
    public decimal Variance { get; set; }
    public decimal VariancePct { get; set; }
    public decimal Profit { get; set; }
    public decimal MarginPct { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime CreatedAt { get; set; }
    /// <summary>تسليم جزئي: المسلَّم فعلاً والمتبقي، والأمر بيتقفل لما يوصل الكمية.</summary>
    public int DeliveredQty { get; set; }
    public DateTime? ClosedAt { get; set; }
    /// <summary>كارت التشغيل بالباركود: العامل بيمسحه فيسجّل بداية ونهاية المرحلة.</summary>
    public string? WorkCardToken { get; set; }
    /// <summary>إعادة الجدولة التلقائية للمتأخر: التاريخ المقترح وتاريخ تنبيه العميل.</summary>
    public DateOnly? SuggestedRescheduleDate { get; set; }
    public DateTime? DelayNotifiedAt { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
    public ICollection<OrderCostLine> CostLines { get; set; } = new List<OrderCostLine>();
    public ICollection<OrderStageProgress> StageProgress { get; set; } = new List<OrderStageProgress>();
}

public class OrderCostLine
{
    public int Id { get; set; }
    public int ProductionOrderId { get; set; }
    public string Category { get; set; } = string.Empty;
    public string? Description { get; set; }
    public int? ItemId { get; set; }
    public decimal Qty { get; set; }
    public decimal Estimated { get; set; }
    public decimal Actual { get; set; }
    public ProductionOrder? ProductionOrder { get; set; }
}

public class ProductionStage
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// القسم اللي المرحلة بتتبعه (خياطة/طباعة/تجهيز…) — للعرض والتقارير.
    /// فاضي يعني مرحلة عامة. مش بيغيّر حساب الأجور.
    /// </summary>
    public string? DepartmentKey { get; set; }

    /// <summary>
    /// سعر القطعة الافتراضي للمرحلة — قيمة مرجعية للعرض وبذرة لسعر العامل الجديد.
    /// حساب الأجور بيفضل من سعر العامل في شاشة أسعار القطعة.
    /// </summary>
    public decimal DefaultPieceRate { get; set; }
}

public class OrderStageProgress
{
    public int Id { get; set; }
    public int ProductionOrderId { get; set; }
    public int StageId { get; set; }
    public int QtyCompleted { get; set; }
    public string Status { get; set; } = "pending";
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
    public ProductionOrder? ProductionOrder { get; set; }
    public ProductionStage? Stage { get; set; }
}

public class ProductionLog
{
    public int Id { get; set; }
    public int ProductionOrderId { get; set; }
    public int? StageId { get; set; }
    public int? EmployeeId { get; set; }
    public DateOnly WorkDate { get; set; }
    public int QtyGood { get; set; }
    public int QtyDefect { get; set; }
    public int QtyRework { get; set; }
    public string? DefectReason { get; set; }
    /// <summary>
    /// ملاحظة العامل على الدورة نفسها (حبر غامق · قماش وحش · الماكينة بتعمل علامات).
    /// منفصلة عن DefectReason عن قصد: تقرير أسباب الهالك بيعمل GroupBy على DefectReason،
    /// فلو الملاحظات دخلت فيه هتظهر كأنها أسباب هالك وتضخّم التقرير.
    /// </summary>
    public string? Notes { get; set; }
    public int MinutesWorked { get; set; }
    public decimal PieceRate { get; set; }
    public decimal Wage { get; set; }
    public int? PayrollLineId { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? CreatedByUserId { get; set; }
}

public class MaterialIssue
{
    public int Id { get; set; }
    public string IssueNumber { get; set; } = string.Empty;
    public int ProductionOrderId { get; set; }
    public DateOnly IssueDate { get; set; }
    public string Status { get; set; } = "draft";
    public int? JournalEntryId { get; set; }
    public int? PrintingJobId { get; set; }

    /// <summary>أمر السبليميشن اللي اتصرف عليه — سند الصرف بيفضل مربوط بأمره.</summary>
    public int? SublimationOrderId { get; set; }
    /// <summary>أمر DTF اللي اتصرفت له الخامات — الصرف بيتقفل على الأمر ويظهر في تكلفته.</summary>
    public int? DtfOrderId { get; set; }
    /// <summary>المخزن اللي اتصرف منه — لازم لإلغاء الصرف وإرجاع الكميات.</summary>
    public int? WarehouseId { get; set; }
    public DateTime? PostedAt { get; set; }
    /// <summary>سبب إلغاء الصرف، لو اتلغى.</summary>
    public string? CancelReason { get; set; }
    public DateTime CreatedAt { get; set; }
    public ICollection<MaterialIssueLine> Lines { get; set; } = new List<MaterialIssueLine>();
}

public class MaterialIssueLine
{
    public int Id { get; set; }
    public int IssueId { get; set; }
    public int ItemId { get; set; }
    public decimal Qty { get; set; }
    public decimal UnitCost { get; set; }
    public decimal TotalCost { get; set; }
    public string? Note { get; set; }
    public MaterialIssue? Issue { get; set; }
}

public class DeliveryNote
{
    public int Id { get; set; }
    public string DeliveryNumber { get; set; } = string.Empty;
    public int ProductionOrderId { get; set; }
    public DateOnly DeliveryDate { get; set; }
    public int Qty { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class WasteLog
{
    public int Id { get; set; }
    public int? ProductionOrderId { get; set; }
    public int? StageId { get; set; }
    public DateOnly WorkDate { get; set; }
    public int Qty { get; set; }
    public string? Reason { get; set; }
    /// <summary>كود سبب الهالك من القائمة الثابتة (ink / misprint / fabric / machine / handling).</summary>
    public string? ReasonCode { get; set; }
    public int? ResponsibleEmployeeId { get; set; }
    public string? ResponsibleName { get; set; }
    public decimal CostValue { get; set; }
    public int? PrintingJobId { get; set; }
}
