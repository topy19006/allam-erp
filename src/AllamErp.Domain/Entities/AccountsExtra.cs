namespace AllamErp.Domain.Entities;

/// <summary>مصروف متكرر (إيجار، كهرباء، اشتراك) بيترحل شهريًا لوحده في أول يوم بيشتغل فيه.</summary>
public class RecurringExpense
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string VatTreatment { get; set; } = "standard";
    public int? CostCenterId { get; set; }
    public int? CashBoxId { get; set; }
    public int DayOfMonth { get; set; } = 1;
    public DateOnly StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    /// <summary>آخر شهر اترحل (yyyy-MM) عشان ميتكررش مرتين.</summary>
    public string? LastPostedMonth { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}

/// <summary>إهلاك أصل في شهر معين — صف واحد لكل أصل لكل شهر، والقيد المحاسبي مربوط بيه.</summary>
public class DepreciationEntry
{
    public int Id { get; set; }
    public int AssetId { get; set; }
    /// <summary>الشهر بصيغة yyyy-MM.</summary>
    public string Month { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public int? JournalEntryId { get; set; }
    public DateTime At { get; set; }
    public int? CreatedByUserId { get; set; }
}
