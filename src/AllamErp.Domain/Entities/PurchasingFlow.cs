namespace AllamErp.Domain.Entities;

/// <summary>سطر فاتورة مورد بالصنف والكمية والسعر، مربوط بسطر أمر الشراء عشان المطابقة الثلاثية.</summary>
public class SupplierBillLine
{
    public int Id { get; set; }
    public int BillId { get; set; }
    public int? PoLineId { get; set; }
    public int ItemId { get; set; }
    public decimal Qty { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal VatRatePct { get; set; }
}

/// <summary>
/// نتيجة المطابقة الثلاثية: أمر شراء ← استلام ← فاتورة مورد.
/// الفروق في الكمية أو السعر بتمنع ترحيل الفاتورة لحد ما تتعتمد.
/// </summary>
public class SupplierBillMatch
{
    public int Id { get; set; }
    public int BillId { get; set; }
    public int? PoId { get; set; }
    public decimal OrderedQty { get; set; }
    public decimal ReceivedQty { get; set; }
    public decimal InvoicedQty { get; set; }
    public decimal ReceivedValue { get; set; }
    public decimal InvoiceValue { get; set; }
    public decimal QtyVariance { get; set; }
    public decimal PriceVariance { get; set; }
    /// <summary>matched / qty_variance / price_variance / unmatched.</summary>
    public string Status { get; set; } = "unmatched";
    public string? Notes { get; set; }
    public int? MatchedByUserId { get; set; }
    public DateTime? MatchedAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>سبب تسوية مخزون في تقرير الفروق: كود ثابت ووصف عربي.</summary>
public sealed record StockVarianceReasonRow(string ReasonCode, string ReasonLabel, decimal ShortageValue,
    decimal SurplusValue, int Lines);

/// <summary>ماكينة في الورشة أو قسم الطباعة: حالتها بتمنع الجدولة عليها وهي في صيانة.</summary>
public class Machine
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int? StageId { get; set; }
    /// <summary>running / maintenance / breakdown / idle.</summary>
    public string Status { get; set; } = "running";
    public decimal DailyQtyCapacity { get; set; }
    public decimal DailyMinutesCapacity { get; set; }
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}

/// <summary>الطاقة اليومية لكل مرحلة: عدد القطع أو دقائق الماكينة في اليوم.</summary>
public class StageCapacity
{
    public int Id { get; set; }
    public int StageId { get; set; }
    public decimal DailyQty { get; set; }
    public decimal DailyMinutes { get; set; }
    public decimal StandardMinutesPerPiece { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
}

/// <summary>سطر جدولة: أمر على مرحلة في يوم، وعلى ماكينة اختيارية — بيمنع الحجز فوق الطاقة.</summary>
public class ProductionScheduleSlot
{
    public int Id { get; set; }
    public int ProductionOrderId { get; set; }
    public int StageId { get; set; }
    public int? MachineId { get; set; }
    public DateOnly WorkDate { get; set; }
    public int QtyPlanned { get; set; }
    /// <summary>planned / done / cancelled.</summary>
    public string Status { get; set; } = "planned";
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? CreatedByUserId { get; set; }
}

/// <summary>
/// مؤقت مرحلة: العامل يبدأ ويوقف، والدقائق الفعلية بتتحسب منها الكفاءة
/// (دقائق معيارية ÷ دقائق فعلية).
/// </summary>
public class StageTimeEntry
{
    public int Id { get; set; }
    public int ProductionOrderId { get; set; }
    public int StageId { get; set; }
    public int? EmployeeId { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public int Minutes { get; set; }
    public bool IsRunning { get; set; } = true;
    public int? QtyCompleted { get; set; }
    public string? Note { get; set; }
    public int? CreatedByUserId { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}

/// <summary>
/// مكوّن في أمر التشغيل: قماش، طباعة، خياطة، تغليف — كل مكوّن بكميته وتكلفته،
/// وتكلفته بتتورّث للمنتج النهائي.
/// </summary>
public class OrderComponent
{
    public int Id { get; set; }
    public int ProductionOrderId { get; set; }
    /// <summary>fabric / printing / sewing / packaging / other.</summary>
    public string Kind { get; set; } = "fabric";
    public string? Description { get; set; }
    public decimal Qty { get; set; }
    public string? Unit { get; set; }
    public decimal UnitCost { get; set; }
    public decimal Cost { get; set; }
    /// <summary>مصدر التكلفة: material_issue / printing_job / manual.</summary>
    public string SourceType { get; set; } = "manual";
    public int? SourceId { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>إجراء تصحيحي على مشكلة جودة في الطباعة: المسؤول والموعد والحالة.</summary>
public class PrintingCorrectiveAction
{
    public int Id { get; set; }
    public int JobId { get; set; }
    public int? IssueId { get; set; }
    /// <summary>reprint / discount / repair / other.</summary>
    public string Action { get; set; } = "reprint";
    public string? Details { get; set; }
    public string ResponsibleName { get; set; } = string.Empty;
    public DateOnly DueDate { get; set; }
    /// <summary>open / done / cancelled.</summary>
    public string Status { get; set; } = "open";
    public DateTime? ClosedAt { get; set; }
    public string? CloseNotes { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? CreatedByUserId { get; set; }
}

/// <summary>سجل الشبلونة (السكرين): رقمها ومقاسها وعدد ألوانها ومرات استخدامها وحالتها وتكلفتها.</summary>
public class SilkScreenRegistry
{
    public int Id { get; set; }
    public string ScreenNo { get; set; } = string.Empty;
    public string? SizeLabel { get; set; }
    public int ColorsCount { get; set; }
    public int? MeshCount { get; set; }
    public int UsageCount { get; set; }
    public int MaxUses { get; set; } = 50;
    /// <summary>ready / needs_refresh / damaged.</summary>
    public string State { get; set; } = "ready";
    public decimal Cost { get; set; }
    public int? JobId { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}

/// <summary>متوسط استهلاك الخامة (حبر/إيمولشن) لكل سم² — بيتحدث تلقائيًا بعد كل أمر.</summary>
public class SilkConsumptionAverage
{
    public int Id { get; set; }
    public string MaterialKind { get; set; } = "ink";
    public decimal GramsPerCm2 { get; set; }
    public int Samples { get; set; }
    public DateTime UpdatedAt { get; set; }
}
