namespace AllamErp.Domain.Entities;

/// <summary>
/// مراحل أمر DTF الأربعة بالترتيب: تصميم معتمد ← طباعة الفيلم ← بودر وتحريض ← كبس على القطعة.
/// مفيش مرحلة بتتخطى، والانتقال بيتسجل بتاريخه ومسؤوله.
/// </summary>
public static class DtfStage
{
    public const string DesignApproved = "design_approved";
    public const string FilmPrinted = "film_printed";
    public const string PowderCured = "powder_cured";
    public const string Pressed = "pressed";

    public static readonly string[] All = { DesignApproved, FilmPrinted, PowderCured, Pressed };

    public static string Label(string stage) => stage switch
    {
        DesignApproved => "تصميم معتمد",
        FilmPrinted => "طباعة الفيلم",
        PowderCured => "بودر وتحريض",
        Pressed => "كبس على القطعة",
        _ => stage
    };

    /// <summary>المرحلة اللي بعدها، أو null لو الأمر خلص.</summary>
    public static string? Next(string stage)
    {
        var index = Array.IndexOf(All, stage);
        return index >= 0 && index < All.Length - 1 ? All[index + 1] : null;
    }

    public static int Index(string stage) => Array.IndexOf(All, stage);
}

/// <summary>حالات أمر DTF — نفس حالات المشروع القديم.</summary>
public static class DtfStatus
{
    public const string Draft = "draft";
    public const string Approved = "approved";
    public const string InProgress = "in_progress";
    public const string Completed = "completed";
    public const string Delivered = "delivered";
    public const string Cancelled = "cancelled";

    public static readonly string[] All = { Draft, Approved, InProgress, Completed, Delivered, Cancelled };

    public static string Label(string status) => status switch
    {
        Draft => "مسودة",
        Approved => "معتمد",
        InProgress => "قيد التنفيذ",
        Completed => "مكتمل",
        Delivered => "تم التسليم",
        Cancelled => "ملغي",
        _ => status
    };

    public static bool IsOpen(string status) =>
        status is Draft or Approved or InProgress;
}

/// <summary>أوضاع الجودة — كل وضع ليه معدلات استهلاك مسجلة في <see cref="DtfConsumptionRate"/>.</summary>
public static class DtfQualityMode
{
    public const string Draft = "draft";
    public const string Normal = "normal";
    public const string High = "high";

    public static readonly string[] All = { Draft, Normal, High };

    public static string Label(string mode) => mode switch
    {
        Draft => "سريع",
        Normal => "عادي",
        High => "عالي",
        _ => mode
    };
}

/// <summary>أنواع خامات DTF — الفيلم والبودر والأحبار وسائل التنظيف.</summary>
public static class DtfConsumableKind
{
    public const string Film = "film";
    public const string Powder = "powder";
    public const string CmykInk = "cmyk_ink";
    public const string WhiteInk = "white_ink";
    public const string Cleaning = "cleaning";

    public static readonly string[] All = { Film, Powder, CmykInk, WhiteInk, Cleaning };

    public static string Label(string kind) => kind switch
    {
        Film => "فيلم",
        Powder => "بودر",
        CmykInk => "حبر ألوان",
        WhiteInk => "حبر أبيض",
        Cleaning => "سائل تنظيف",
        _ => kind
    };
}

/// <summary>طابعة DTF: العرض والسرعات والكهرباء والإهلاك والصيانة — كل الأرقام بيان من المستخدم.</summary>
public class DtfPrinter
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public decimal PrintableWidthCm { get; set; }
    public decimal SpeedDraftM2Hr { get; set; }
    public decimal SpeedNormalM2Hr { get; set; }
    public decimal SpeedHighM2Hr { get; set; }
    public bool WhiteInkMode { get; set; } = true;
    /// <summary>استهلاك الطابعة بالكيلووات.</summary>
    public decimal ElectricityKw { get; set; }
    /// <summary>سعر الكيلووات ساعة.</summary>
    public decimal ElectricityTariff { get; set; }
    public decimal PurchaseCost { get; set; }
    public decimal LifeHours { get; set; }
    public decimal HeadCost { get; set; }
    /// <summary>عمر الهيد بالمتر المربع — بيتحوّل لساعات بقسمة سرعة الوضع العادي.</summary>
    public decimal HeadLifeM2 { get; set; }
    public decimal MonthlyMaintenance { get; set; }
    public decimal MonthlyHours { get; set; }
    public decimal WasteInkMlPerJob { get; set; }
    /// <summary>عداد الأمتار اللي بعدها الصيانة الدورية بتتنبّه.</summary>
    public decimal MaintenanceEveryMeters { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsDeleted { get; set; }
    public DateTime CreatedAt { get; set; }

    /// <summary>تكلفة الكهرباء في الساعة = الكيلووات × سعر الكيلووات.</summary>
    public decimal ElectricityPerHour => ElectricityKw * ElectricityTariff;

    /// <summary>الصيانة في الساعة = الصيانة الشهرية ÷ ساعات التشغيل الشهرية.</summary>
    public decimal MaintenancePerHour => MonthlyHours > 0m ? MonthlyMaintenance / MonthlyHours : 0m;

    /// <summary>
    /// الإهلاك في الساعة = (ثمن الطابعة ÷ عمرها بالساعات) + (ثمن الهيد ÷ عمر الهيد).
    /// لو الطابعة مش ملكنا (تطبيع) الرقم ده مش بيتحسب، وبيتحل محله سعر التطبيع في الساعة.
    /// </summary>
    public decimal DepreciationPerHour =>
        (LifeHours > 0m ? PurchaseCost / LifeHours : 0m) + HeadDepreciationPerHour;

    /// <summary>إهلاك الهيد في الساعة = ثمنه ÷ (عمره بالمتر ÷ سرعة الوضع العادي).</summary>
    public decimal HeadDepreciationPerHour
    {
        get
        {
            if (HeadCost <= 0m || HeadLifeM2 <= 0m || SpeedNormalM2Hr <= 0m) return 0m;
            var headHours = HeadLifeM2 / SpeedNormalM2Hr;
            return headHours > 0m ? HeadCost / headHours : 0m;
        }
    }

    public string SpeedFor(string qualityMode) => qualityMode switch
    {
        DtfQualityMode.Draft => SpeedDraftM2Hr.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
        DtfQualityMode.High => SpeedHighM2Hr.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
        _ => SpeedNormalM2Hr.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)
    };

    public decimal SpeedForMode(string qualityMode) => qualityMode switch
    {
        DtfQualityMode.Draft => SpeedDraftM2Hr,
        DtfQualityMode.High => SpeedHighM2Hr,
        _ => SpeedNormalM2Hr
    };
}

/// <summary>خامة DTF مربوطة بصنف في المخزن، وليها حد أدنى بيتنبّه عليه في لوحة القسم.</summary>
public class DtfConsumable
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    /// <summary>film / powder / cmyk_ink / white_ink / cleaning — من <see cref="DtfConsumableKind"/>.</summary>
    public string Kind { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int? ItemId { get; set; }
    public decimal WidthCm { get; set; }
    public decimal RollLengthM { get; set; }
    /// <summary>حجم/وزن العبوة (مل أو جم) — أساس تحويل السعر لوحدة الاستهلاك.</summary>
    public decimal UnitVolumeMlOrG { get; set; }
    /// <summary>سعر العبوة كاملة. سعر الوحدة = السعر ÷ الحجم.</summary>
    public decimal UnitCost { get; set; }
    /// <summary>الحد الأدنى للتنبيه — لو الصنف المربوط ليه حد أدنى في الكارت بيتقدّم عليه.</summary>
    public decimal MinQty { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsDeleted { get; set; }
    public DateTime CreatedAt { get; set; }

    /// <summary>سعر المليلتر/الجرام — أساس كل تكلفة حبر أو بودر.</summary>
    public decimal PricePerUnit => UnitVolumeMlOrG > 0m ? UnitCost / UnitVolumeMlOrG : 0m;
}

/// <summary>معدلات استهلاك المتر المربع لكل وضع جودة — بتتظبط بالمعايرة مش بالتخمين.</summary>
public class DtfConsumptionRate
{
    public int Id { get; set; }
    public string QualityMode { get; set; } = DtfQualityMode.Normal;
    public decimal CmykMlPerM2 { get; set; }
    public decimal WhiteMlPerM2 { get; set; }
    public decimal PowderGPerM2 { get; set; }
    public decimal DefaultWhiteCoveragePct { get; set; }
    public decimal InkLossPct { get; set; }
    public decimal PowderLossPct { get; set; }
    public DateOnly CalibratedAt { get; set; }
    public string? Notes { get; set; }
    public bool IsDeleted { get; set; }
}

/// <summary>بروفايل المكبس: حرارة وزمن وكهرباء المكبس وإنتاجه في الساعة.</summary>
public class DtfPressProfile
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string GarmentType { get; set; } = string.Empty;
    public decimal PressTempC { get; set; }
    public decimal PressSeconds { get; set; }
    public decimal PressCostPerHour { get; set; }
    public decimal OvenCostPerHour { get; set; }
    public decimal PiecesPerHour { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsDeleted { get; set; }
}

/// <summary>
/// أمر شغل DTF: التصميمات والقطع والمراحل والتكلفة. كل أمر بيحمل نوع تشغيله
/// (<see cref="OperationMode"/> — الافتراضي طباعة للغير)، وملكية المكنة، ونسبة الهالك المدخلة.
/// </summary>
public class DtfOrder : OrderBase
{
    public int Id { get; set; }
    public string OrderNumber { get; set; } = string.Empty;
    public int CustomerId { get; set; }
    public int? ProductionOrderId { get; set; }
    public string JobName { get; set; } = string.Empty;

    public int? PrinterId { get; set; }
    public int? PressProfileId { get; set; }

    /// <summary>الفيلم اللي الأمر اتحسب بيه — الشيت بياخده بدل أول فيلم في القسم.</summary>
    public int? FilmConsumableId { get; set; }

    public string QualityMode { get; set; } = DtfQualityMode.Normal;
    public bool WhiteInkMode { get; set; } = true;
    public decimal WhiteCoveragePct { get; set; }

    public int QtyRequired { get; set; }
    public int QtyProduced { get; set; }
    public int DefectQty { get; set; }

    /// <summary>المرحلة الحالية — من <see cref="DtfStage"/>.</summary>
    public string Stage { get; set; } = DtfStage.DesignApproved;
    public string Status { get; set; } = DtfStatus.Draft;

    public decimal SellingPriceTotal { get; set; }
    public decimal EstimatedCostTotal { get; set; }
    public decimal CostPerPiece { get; set; }
    public decimal MarginPct { get; set; }

    /// <summary>قياسات التعشيش المحفوظة وقت الاعتماد — أساس التكلفة اللي اتعتمدت.</summary>
    /// <summary>تكلفة الخامات المصروفة فعلاً من مخزن القسم على الأمر (سندات صرف مرحّلة).</summary>
    public decimal ActualMaterialsCost { get; set; }

    public decimal FilmLengthM { get; set; }
    public decimal FilmAreaM2 { get; set; }
    public decimal PrintedAreaM2 { get; set; }
    public int SheetsCount { get; set; }
    public decimal PackingEfficiencyPct { get; set; }

    public string? ArtworkPath { get; set; }
    public string? Notes { get; set; }
    public DateOnly? DueDate { get; set; }
    /// <summary>
    /// تاريخ الأمر (شغل العميل) — مش تاريخ تسجيله. تقارير الشهر بتقرا منه،
    /// عشان أمر اتسجل النهارده لشغل قديم ما يتحسبش في الشهر الغلط.
    /// </summary>
    public DateOnly OrderDate { get; set; }
    public DateTime? DesignApprovedAt { get; set; }
    public DateTime? CompletedAt { get; set; }

    public bool IsDeleted { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? CreatedByUserId { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    public ICollection<DtfOrderDesign> Designs { get; set; } = new List<DtfOrderDesign>();
    public ICollection<DtfOrderCostLine> CostLines { get; set; } = new List<DtfOrderCostLine>();
    public ICollection<DtfStageEvent> StageEvents { get; set; } = new List<DtfStageEvent>();
}

/// <summary>تصميم داخل أمر DTF: المقاس والكمية والسماح بالتدوير وموافقة العميل.</summary>
public class DtfOrderDesign
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal WidthCm { get; set; }
    public decimal HeightCm { get; set; }
    public int Qty { get; set; }
    public bool AllowRotation { get; set; } = true;
    public bool CustomerApproved { get; set; }
    public string? ImagePath { get; set; }
    public string? Notes { get; set; }
    public DtfOrder? Order { get; set; }
}

/// <summary>سطر في ورقة تكلفة الأمر — بيُحفظ وقت الاعتماد ويفضل مرجع للأمر.</summary>
public class DtfOrderCostLine
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public string Category { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    /// <summary>الأساس اللي اتحسب بيه السطر — بيتعرض جنب الرقم في الورقة.</summary>
    public string Basis { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public bool IsFixed { get; set; }
    public DtfOrder? Order { get; set; }
}

/// <summary>انتقال مرحلة على أمر DTF: مين ومتى.</summary>
public class DtfStageEvent
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public string Stage { get; set; } = string.Empty;
    public DateTime At { get; set; }
    public int? UserId { get; set; }
    public string? Notes { get; set; }
    public DtfOrder? Order { get; set; }
}

/// <summary>شيت تعشيش (رول مطبوع) — ممكن يخدم أكتر من أمر، والتكلفة بتتوزّع بنسبة المساحة.</summary>
public class DtfSheet
{
    public int Id { get; set; }
    public string SheetNumber { get; set; } = string.Empty;
    public int? PrinterId { get; set; }
    public string QualityMode { get; set; } = DtfQualityMode.Normal;
    public decimal RollWidthCm { get; set; }
    public decimal PlannedLengthM { get; set; }
    public decimal UsedLengthM { get; set; }
    public decimal SpoiledLengthM { get; set; }
    /// <summary>planned / printed / cured / pressed / done.</summary>
    public string Status { get; set; } = "planned";
    public string? LayoutJson { get; set; }
    public DateTime CreatedAt { get; set; }
    public bool IsDeleted { get; set; }
    public ICollection<DtfSheetLog> Logs { get; set; } = new List<DtfSheetLog>();

    /// <summary>الأوامر اللي على الشيت ونصيب كل أمر من مساحته — أساس توزيع تكلفة الشيت.</summary>
    public ICollection<DtfSheetOrder> Orders { get; set; } = new List<DtfSheetOrder>();
}

/// <summary>ربط الشيت بالأوامر اللي اتعشّشت عليه: مساحة كل أمر ونسبته من الشيت.</summary>
public class DtfSheetOrder
{
    public int Id { get; set; }
    public int SheetId { get; set; }
    public int OrderId { get; set; }
    public decimal DesignAreaM2 { get; set; }
    public decimal ShareFraction { get; set; }
    public DtfSheet? Sheet { get; set; }
}

/// <summary>سجل تشغيل الشيت: الأمتار المصروفة والعمالة والحبر والبودر والكبس.</summary>
public class DtfSheetLog
{
    public int Id { get; set; }
    public int SheetId { get; set; }
    public DateOnly WorkDate { get; set; }
    public int? EmployeeId { get; set; }
    public decimal MetersPrinted { get; set; }
    public decimal MetersSpoiled { get; set; }
    public string? SpoilReason { get; set; }
    public decimal CmykMl { get; set; }
    public decimal WhiteMl { get; set; }
    public decimal PowderOutG { get; set; }
    public decimal PowderReturnedG { get; set; }
    public decimal CuringMinutes { get; set; }
    public int PressedGoodQty { get; set; }
    public int PressedDefectQty { get; set; }
    public DateTime CreatedAt { get; set; }
    public DtfSheet? Sheet { get; set; }
}

/// <summary>سجل صيانة الطابعة (تنظيف هيد / تغيير هيد / صيانة الحبر الأبيض).</summary>
public class DtfMaintenanceLog
{
    public int Id { get; set; }
    public int PrinterId { get; set; }
    /// <summary>head_clean / head_replace / white_ink_maint.</summary>
    public string MaintType { get; set; } = "head_clean";
    public DateOnly MaintDate { get; set; }
    public decimal Cost { get; set; }
    public decimal MetersSinceLast { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }

    public static string Label(string type) => type switch
    {
        "head_clean" => "تنظيف هيد",
        "head_replace" => "تغيير هيد",
        "white_ink_maint" => "صيانة الحبر الأبيض",
        _ => type
    };
}
