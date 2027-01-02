namespace AllamErp.Domain.Entities;

public class Customer
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? TaxRegNo { get; set; }
    public string? CommRegNo { get; set; }
    public string? Address { get; set; }
    public int PaymentTermsDays { get; set; }
    public decimal CreditLimit { get; set; }
    /// <summary>نسبة التنبيه قبل الوصول لحد الائتمان (افتراضي ٨٠٪).</summary>
    public decimal CreditWarningPct { get; set; } = 80m;
    /// <summary>أيام سماح بعد الاستحقاق قبل ما الفاتورة تتعدّ متأخرة على العميل.</summary>
    public int GraceDays { get; set; }
    /// <summary>العميل موقوف: ممنوع عليه بيع جديد لحد ما يتحصّل — التجاوز بموافقة مسجّلة.</summary>
    public bool IsOnHold { get; set; }
    public string? HoldReason { get; set; }
    public DateOnly? HoldSince { get; set; }
    /// <summary>تصنيف العميل: factory / brand / merchant / individual.</summary>
    public string Category { get; set; } = "factory";
    /// <summary>شروط دفع جاهزة بتطبع على الفاتورة وعرض السعر.</summary>
    public string? PaymentTermsText { get; set; }
    /// <summary>عنوان التسليم المفضل وجهة الاتصال للشحن.</summary>
    public string? DeliveryAddress { get; set; }
    public string? DeliveryContactName { get; set; }
    public string? DeliveryContactPhone { get; set; }
    public string? Notes { get; set; }
    public decimal OpeningBalance { get; set; }
    public decimal Balance { get; set; }
    public decimal CreditBalance { get; set; }
    public string DefaultVatTreatment { get; set; } = "standard";
    // ===== بيانات من النظام القديم (بتتنقل بالاستيراد زي ما هي) =====
    public string? TradeName { get; set; }
    /// <summary>نسبة الخصم الافتراضية للعميل (default_discount_pct_x100 ÷ ١٠٠).</summary>
    public decimal DefaultDiscountPct { get; set; }
    public DateOnly? OpeningBalanceDate { get; set; }
    public string? DefaultPriceTier { get; set; }
    public string? PreferredPaymentMethod { get; set; }
    public string? DefaultSalesperson { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}

public class Supplier
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? TaxRegNo { get; set; }
    public string? CommRegNo { get; set; }
    public string? Address { get; set; }
    public int PaymentTermsDays { get; set; }
    public decimal OpeningBalance { get; set; }
    public decimal Balance { get; set; }
    public decimal? LastPurchasePrice { get; set; }
    public int? LeadTimeDays { get; set; }
    public int? Rating { get; set; }
    /// <summary>نسبة الخصم والإضافة (ضريبة الخصم) المطبقة على مدفوعات المورد.</summary>
    public decimal WhtRatePct { get; set; }
    public bool WhtApplicable { get; set; }
    /// <summary>شروط السداد الجاهزة للمورد.</summary>
    public string? PaymentTermsText { get; set; }
    public string? Category { get; set; }
    public string? Notes { get; set; }
    /// <summary>مورد مفعّل: الموقوف بيفضل في التاريخ لكن مايتعرضش في اختيار الموردين الجديد.</summary>
    public bool IsActive { get; set; } = true;
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}

public class PartyContact
{
    public int Id { get; set; }
    public string PartyType { get; set; } = "customer";
    public int PartyId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Role { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public bool IsPrimary { get; set; }
}
