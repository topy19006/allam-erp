namespace AllamErp.Domain.Entities;

/// <summary>سجل متابعة طرف: آخر تواصل، الميعاد الجاي، ونتيجة العرض.</summary>
public class PartyFollowUp
{
    public int Id { get; set; }
    /// <summary>customer أو supplier.</summary>
    public string PartyType { get; set; } = "customer";
    public int PartyId { get; set; }
    public DateOnly ContactDate { get; set; }
    public DateOnly? NextDate { get; set; }
    public string Channel { get; set; } = "call";
    public string? Result { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? CreatedByUserId { get; set; }
}

/// <summary>بيانات توريد المورد: الخامة اللي بيوردها، مدة التوريد، وآخر سعر.</summary>
public class SupplierItem
{
    public int Id { get; set; }
    public int SupplierId { get; set; }
    public int ItemId { get; set; }
    public int? LeadTimeDays { get; set; }
    public decimal? LastPrice { get; set; }
    public string? PaymentTermsText { get; set; }
    public bool IsPreferred { get; set; }
    public Supplier? Supplier { get; set; }
}

/// <summary>أقصى خصم مسموح لكل دور — فوقه لازم موافقة مدير مسجّلة.</summary>
public class SalesDiscountRule
{
    public int Id { get; set; }
    public string RoleName { get; set; } = string.Empty;
    public decimal MaxDiscountPct { get; set; }
    public bool IsActive { get; set; } = true;
}
