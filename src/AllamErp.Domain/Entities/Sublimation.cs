namespace AllamErp.Domain.Entities;

/// <summary>مراحل قسم السبليميشن الأربعة — الترتيب هو ترتيب الشغل.</summary>
public static class SublimationStatus
{
    public const string Draft = "draft";
    public const string Design = "design";        // تصميم معكوس
    public const string Printing = "printing";    // طباعة على الورق
    public const string Pressing = "pressing";    // كبس حراري
    public const string Finishing = "finishing";  // تشطيب وفحص
    public const string Completed = "completed";
    public const string Cancelled = "cancelled";

    /// <summary>المراحل الأربعة بترتيبها.</summary>
    public static readonly string[] Stages = { Design, Printing, Pressing, Finishing };

    public static string Label(string status) => status switch
    {
        Draft => "مسودة",
        Design => "تصميم معكوس",
        Printing => "طباعة على الورق",
        Pressing => "كبس حراري",
        Finishing => "تشطيب وفحص",
        Completed => "مكتمل",
        Cancelled => "ملغي",
        _ => status
    };

    /// <summary>المرحلة اللي بعد الحالية في اللوحة (آخر مرحلة ترجع مكتمل).</summary>
    public static string Next(string status) => status switch
    {
        Draft or Cancelled => Design,
        Design => Printing,
        Printing => Pressing,
        Pressing => Finishing,
        Finishing => Completed,
        _ => Completed
    };
}

/// <summary>
/// أمر سبليميشن: الوحدة متر طول قماش + عرض رول بالسنتيمتر، مش قطعة.
/// القماش ممكن يكون بتاعنا (سطر تكلفة) أو بتاع العميل (سطر بصفر ومستبعد من التكلفة والفاتورة).
/// </summary>
public class SublimationOrder : OrderBase
{
    public int Id { get; set; }
    public string OrderNumber { get; set; } = string.Empty;
    public int CustomerId { get; set; }

    /// <summary>أمر خياطة أو طباعة الأمر ده مرحلة/بند جواه — مش أمر جديد.</summary>
    public int? ProductionOrderId { get; set; }

    public string Status { get; set; } = "draft";
    public DateOnly OrderDate { get; set; }
    public DateOnly DueDate { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? CreatedByUserId { get; set; }
    public bool IsDeleted { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
    public string? DesignName { get; set; }

    /// <summary>صورة التصميم (مسار أو Base64).</summary>
    public string? DesignImage { get; set; }

    // ── القماش ─────────────────────────────────────────────────────────────
    /// <summary>طول القماش بالمتر — الوحدة الأساسية للأمر.</summary>
    public decimal FabricMetres { get; set; }

    /// <summary>عرض الرول بالسنتيمتر.</summary>
    public decimal RollWidthCm { get; set; }

    /// <summary>القماش بتاع العميل: سطر مستقل بصفر ومستبعد من التكلفة والفاتورة.</summary>
    public bool FabricIsCustomerOwned { get; set; }

    /// <summary>سعر المتر لما القماش بتاعنا (من المخزن أو بإدخال).</summary>
    public decimal FabricPricePerMetre { get; set; }

    /// <summary>صنف القماش في المخزن (اختياري).</summary>
    public int? FabricItemId { get; set; }

    /// <summary>أمانة العميل اللي بيتخصم منها القماش (اختياري).</summary>
    public int? CustomerCustodyId { get; set; }

    // ── كارت المكبس ────────────────────────────────────────────────────────
    public decimal PressTemperatureC { get; set; }
    public int PressSeconds { get; set; }
    public decimal PressPressure { get; set; }
    public string? PressProfile { get; set; }

    // ── مدخلات ورقة التكلفة (بتتحفظ مع الأمر عشان تفتحه تاني بنفس الأرقام) ──
    public decimal PaperPricePerSqm { get; set; }
    public decimal PaperWidthCm { get; set; }
    public decimal InkMlPerSqm { get; set; }
    public decimal InkPricePerLitre { get; set; }
    public decimal ProtectivePaperPricePerSqm { get; set; }
    public decimal ElectricityCostPerMetre { get; set; }
    public decimal LabourCostPerMetre { get; set; }
    public decimal CuttingPrepCostPerMetre { get; set; }
    public decimal MaintenanceCostPerMetre { get; set; }
    public decimal RentCostPerMetre { get; set; }
    public decimal DepreciationCostPerMetre { get; set; }
    public decimal OutsourceCostPerMetre { get; set; }

    // ── السعر والتكلفة المحفوظة ────────────────────────────────────────────
    public decimal SalePricePerMetre { get; set; }
    public decimal MaterialsCost { get; set; }
    public decimal LabourCost { get; set; }
    public decimal ExpensesCost { get; set; }
    public decimal WasteCost { get; set; }
    public decimal FabricCost { get; set; }
    public decimal TotalCost { get; set; }
    public decimal CostPerMetre { get; set; }
    public decimal Revenue { get; set; }
    public decimal Profit { get; set; }
    public decimal MarginPct { get; set; }

    /// <summary>تكلفة الأمر لو القماش كان بتاعنا — للمقارنة على الشاشة.</summary>
    public decimal CostIfFabricOwned { get; set; }

    public string? Notes { get; set; }
    public DateTime? CompletedAt { get; set; }

    public ICollection<SublimationCostLine> CostLines { get; set; } = new List<SublimationCostLine>();
    public ICollection<SublimationStageLog> StageLogs { get; set; } = new List<SublimationStageLog>();
}

/// <summary>سطر في ورقة تكلفة أمر السبليميشن — كل بند بيتعرض لوحده على الشاشة.</summary>
public class SublimationCostLine
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public string LineKey { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;

    /// <summary>بوكيه البند بنوع صريح (مواد / عمالة / مصاريف / هالك) — مفيش تصنيف بالكلمات المفتاحية.</summary>
    public AllamErp.Domain.Calculators.CostBucket Bucket { get; set; }

    public decimal PerMetre { get; set; }
    public decimal Total { get; set; }

    /// <summary>أساس الحساب: للمتر / إجمالي / مستبعد.</summary>
    public string? Basis { get; set; }

    /// <summary>سطر مستبعد من التكلفة (قماش العميل).</summary>
    public bool IsExcluded { get; set; }

    public SublimationOrder? Order { get; set; }
}

/// <summary>تسجيل مرحلة على أمر السبليميشن: المتر الداخل والخارج والهالك والوقت والتكلفة.</summary>
public class SublimationStageLog
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public string Stage { get; set; } = string.Empty;
    public DateOnly WorkDate { get; set; }
    public decimal MetresIn { get; set; }
    public decimal MetresOut { get; set; }
    public decimal MetresDefect { get; set; }
    public int? EmployeeId { get; set; }
    public decimal MinutesWorked { get; set; }
    public decimal Cost { get; set; }
    public DateTime CreatedAt { get; set; }
    public SublimationOrder? Order { get; set; }
}

public static class SublimationRollStatus
{
    public const string Available = "available";
    public const string InUse = "in_use";
    public const string Finished = "finished";
    public const string Hold = "hold";

    /// <summary>الحالات المسموحة — أي حالة غيرها بتترفض.</summary>
    public static readonly string[] All = { Available, InUse, Finished, Hold };

    public static string Label(string status) => status switch
    {
        Available => "متاح",
        InUse => "تحت الاستخدام",
        Finished => "خلص",
        Hold => "موقوف",
        _ => status
    };
}

/// <summary>
/// رول في مخزن السبليميشن. الرصيد بالمتر مش بالقطعة: العرض والجرام والمتر المتاح.
/// </summary>
public class SublimationRoll
{
    public int Id { get; set; }
    public string RollNumber { get; set; } = string.Empty;

    /// <summary>عرض الرول بالسنتيمتر.</summary>
    public decimal WidthCm { get; set; }

    /// <summary>المتر المتاح من الرول.</summary>
    public decimal MetresAvailable { get; set; }

    /// <summary>وزن الجرام للمتر المربع.</summary>
    public decimal GramsPerSqm { get; set; }

    public string Status { get; set; } = SublimationRollStatus.Available;
    public int? WarehouseId { get; set; }
    public int? ItemId { get; set; }
    public decimal PricePerMetre { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }
    public bool IsDeleted { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}
