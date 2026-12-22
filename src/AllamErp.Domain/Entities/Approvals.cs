namespace AllamErp.Domain.Entities;

/// <summary>
/// موافقة مسجّلة على إجراء حساس: خصم فوق الحد، تعديل أمر بعد الحفظ، تجاوز حد الائتمان، أو تسوية.
/// كل موافقة بتحمل اسم المعتمد وتاريخها وسببها — عشان الإجراء مايتعملش في السر.
/// </summary>
public class ApprovalRecord
{
    public int Id { get; set; }
    /// <summary>القسم: sales / printing / parties.</summary>
    public string Scope { get; set; } = "sales";
    /// <summary>نوع الموافقة: discount / edit / credit_limit / settlement.</summary>
    public string Kind { get; set; } = "discount";
    public string EntityType { get; set; } = string.Empty;
    public int EntityId { get; set; }
    public decimal? Amount { get; set; }
    public decimal? Pct { get; set; }
    public string? Reason { get; set; }
    public int? RequestedByUserId { get; set; }
    public string? RequestedByName { get; set; }
    public string ApprovedByName { get; set; } = string.Empty;
    public int? ApprovedByUserId { get; set; }
    public DateTime ApprovedAt { get; set; }
}

/// <summary>سجل تغيير حقل بحقل: القيمة القديمة والجديدة لكل حقل في مستند اتعدل بعد الحفظ.</summary>
public class ChangeLogEntry
{
    public long Id { get; set; }
    public string EntityType { get; set; } = string.Empty;
    public int EntityId { get; set; }
    public string FieldName { get; set; } = string.Empty;
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public string? Reason { get; set; }
    public int? ApprovalId { get; set; }
    public int? ChangedByUserId { get; set; }
    public string? ChangedByName { get; set; }
    public DateTime ChangedAt { get; set; }
}
