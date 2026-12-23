namespace AllamErp.Domain.Entities;

/// <summary>
/// حجز كمية من صنف في مخزن لأمر تشغيل أو أمر طباعة قبل الصرف الفعلي.
/// المتاح = الرصيد − المحجوز، والحجز بيتحوّل لصرف أو بيتفك بسبب مكتوب.
/// </summary>
public class StockReservation
{
    public int Id { get; set; }
    public int ItemId { get; set; }
    public int WarehouseId { get; set; }
    public decimal Qty { get; set; }
    /// <summary>production_order / printing_job / manual.</summary>
    public string SourceType { get; set; } = "manual";
    public int? SourceId { get; set; }
    /// <summary>held / issued / released.</summary>
    public string Status { get; set; } = "held";
    public string? Note { get; set; }
    public string? ReleaseReason { get; set; }
    public int? MaterialIssueId { get; set; }
    public int? CreatedByUserId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}

/// <summary>
/// معامل تحويل بين وحدة الشراء (لفة/كجم) ووحدة الصرف (متر/جرام) لكل صنف.
/// الصرف والاستلام بيتمّوا بالوحدة الأساسية، والتحويل بيظهر في كل شاشة إدخال.
/// </summary>
public class ItemUnitConversion
{
    public int Id { get; set; }
    public int ItemId { get; set; }
    public string FromUnit { get; set; } = string.Empty;
    public string ToUnit { get; set; } = string.Empty;
    /// <summary>الكمية بالوحدة «إلى» لكل وحدة واحدة «من».</summary>
    public decimal Factor { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
}

/// <summary>سعر مورد لصنف بتاريخه وآخر تحديث — لمقارنة الأسعار واختيار أفضل مورد.</summary>
public class SupplierItemPrice
{
    public int Id { get; set; }
    public int SupplierId { get; set; }
    public int ItemId { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal MinQty { get; set; }
    public int? LeadTimeDays { get; set; }
    public string? Currency { get; set; }
    public string? Notes { get; set; }
    public DateTime PriceDate { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int? UpdatedByUserId { get; set; }
}

/// <summary>جدول جرد دوري لمخزن: شهري أو ربع سنوي، مع تاريخ الاستحقاق القادم.</summary>
public class StockCountSchedule
{
    public int Id { get; set; }
    public int WarehouseId { get; set; }
    /// <summary>monthly / quarterly / semiannual.</summary>
    public string Frequency { get; set; } = "monthly";
    public DateOnly NextDueDate { get; set; }
    public DateOnly? LastCountDate { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>تسوية مخزون بسبب إلزامي من قائمة ثابتة، مربوطة بقيد محاسبي.</summary>
public class StockAdjustment
{
    public int Id { get; set; }
    public string AdjustmentNumber { get; set; } = string.Empty;
    public int WarehouseId { get; set; }
    public int ItemId { get; set; }
    /// <summary>الكمية بالإشارة: موجب زيادة، سالب عجز.</summary>
    public decimal Qty { get; set; }
    public decimal UnitCost { get; set; }
    public decimal Value { get; set; }
    /// <summary>damage / theft / entry_error / count_difference / expiry / other.</summary>
    public string ReasonCode { get; set; } = "count_difference";
    public string? Notes { get; set; }
    public int? JournalEntryId { get; set; }
    public int? StockCountId { get; set; }
    public int? CreatedByUserId { get; set; }
    public DateTime CreatedAt { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}

/// <summary>أسباب التسوية المسموحة — التسوية من غير سبب مرفوضة.</summary>
public static class StockAdjustmentReason
{
    public const string Damage = "damage";
    public const string Theft = "theft";
    public const string EntryError = "entry_error";
    public const string CountDifference = "count_difference";
    public const string Expiry = "expiry";
    public const string Other = "other";

    public static readonly string[] All =
    {
        Damage, Theft, EntryError, CountDifference, Expiry, Other
    };

    public static bool IsValid(string? code) => code is not null && All.Contains(code);

    public static string Label(string? code) => code switch
    {
        Damage => "تلف",
        Theft => "سرقة",
        EntryError => "خطأ إدخال",
        CountDifference => "فرق جرد",
        Expiry => "انتهاء صلاحية",
        Other => "أخرى",
        _ => code ?? "—"
    };
}

/// <summary>الباركود/الـQR لكل صنف ولكل شحنة: القيمة المطبوعة على الملصق.</summary>
public class ItemBarcode
{
    public int Id { get; set; }
    public int ItemId { get; set; }
    public int? BatchId { get; set; }
    public string Code { get; set; } = string.Empty;
    /// <summary>code128 / qr.</summary>
    public string Symbology { get; set; } = "code128";
    public decimal? Qty { get; set; }
    public DateTime CreatedAt { get; set; }
}
