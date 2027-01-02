namespace AllamErp.Domain.Entities;

public class PrintingJob : OrderBase
{
    public PrintingJob()
    {
        // أمر الطباعة بيتولد جوه القسم: سلك سكرين هو الأصل، والـDTF/السبليميشن بيعيّنوا قسمهم وقت الإنشاء.
        Department = Departments.Silk;
        Mode = OperationMode.PrintForOthers;
    }

    public int Id { get; set; }
    public string JobNumber { get; set; } = string.Empty;
    public int? ProductionOrderId { get; set; }
    public int CustomerId { get; set; }
    /// <summary>
    /// تاريخ الأمر (تاريخ شغل العميل) — مش تاريخ تسجيله في النظام. تقارير الشهر بتقرا منه،
    /// عشان أمر اتسجل النهارده لشغل الشهر اللي فات ما يتحسبش في الشهر الغلط.
    /// </summary>
    public DateOnly OrderDate { get; set; }
    public string? DesignName { get; set; }
    public string? ArtworkPath { get; set; }
    public int QtyRequired { get; set; }
    public int QtyPrinted { get; set; }
    public int DefectQty { get; set; }
    public string BlanksSource { get; set; } = "customer";

    public int ColorsCount { get; set; }
    public int ScreensCount { get; set; }

    // ===== تفاصيل أمر السلك سكرين اللي كانت في النظام القديم وبتتنقل بالاستيراد =====
    // أعمدة مرجعية: بتتحفظ زي ما هي ولا تدخل في حساب التكلفة، عشان أرقام القديم والجديد تفضل واحدة.
    /// <summary>زمن التجفيف بالثانية (curing_time_sec).</summary>
    public int? CuringSeconds { get; set; }
    /// <summary>عدّاد الطبعات (print_count) — مش كمية، ده عدد مرات الطباعة.</summary>
    public int? PrintCount { get; set; }
    /// <summary>معامل مقاس الشبلونة كما هو في القديم (×١٠٠٠).</summary>
    public decimal? FrameSizeFactor { get; set; }
    public string? ProductName { get; set; }
    public string? FabricType { get; set; }
    /// <summary>نوع المكبس (manual_carousel…).</summary>
    public string? PressType { get; set; }
    public string? Priority { get; set; }
    public string? DesignVersion { get; set; }
    public bool CustomerApproved { get; set; }
    public bool ApprovalLocked { get; set; }
    public DateTime? CustomerApprovedAt { get; set; }
    /// <summary>سعر كيلو الحبر (مرجع تسعير من القديم).</summary>
    public decimal? InkPricePerKg { get; set; }
    /// <summary>جرامات الحبر للقطعة (مرجع تسعير من القديم).</summary>
    public decimal? InkGramsPerPiece { get; set; }
    /// <summary>تكلفة الكيماويات للقطعة (مرجع تسعير من القديم).</summary>
    public decimal? ChemCostPerPiece { get; set; }
    /// <summary>سعر تجهيز الشبلونة (مرجع تسعير من القديم).</summary>
    public decimal? ScreenSetupPrice { get; set; }
    public string? InkType { get; set; }
    public string? PrintLocation { get; set; }
    public int? MeshCount { get; set; }
    public int? DryerTemp { get; set; }
    public string Status { get; set; } = "prep";
    /// <summary>صورة التصميم (Artwork) — مسار أو Base64.</summary>
    public string? DesignImage { get; set; }
    /// <summary>الرسمة المختارة من مكتبة الرسمات (اختياري).</summary>
    public int? DesignId { get; set; }
    /// <summary>الأفلام جاهزة (من نموذج الأمر في القديم).</summary>
    public bool FilmReady { get; set; }
    /// <summary>الشبلونات جاهزة.</summary>
    public bool ScreensReady { get; set; }
    /// <summary>ملاحظات فنية / Pantone.</summary>
    public string? Notes { get; set; }
    public decimal CostPerPiece { get; set; }
    public decimal SalePricePerPiece { get; set; }

    // ===== مدخلات حاسبة السلك وقت الإنشاء/آخر تعديل =====
    // التكلفة للقطعة رقم واحد، والسؤال بعد شهور «ليه الرقم ده؟» محتاج مدخلاته.
    // nullable عن قصد: الأوامر اللي اتسجلت قبل الأعمدة دي مالهاش مدخلات معروفة،
    // ومش بنخترع لها أرقام — بتتعامل كـ«مدخلات غير محفوظة» في الشاشة.
    public decimal? CostInkPerKg { get; set; }
    public decimal? CostInkGramsPerPrint { get; set; }
    public decimal? CostFilmPerColor { get; set; }
    public decimal? CostEmulsionPerScreen { get; set; }
    public decimal? CostLaborPerPiece { get; set; }
    public decimal? CostElectricityPerPiece { get; set; }
    public decimal? CostSolventsTotal { get; set; }
    public bool IsSettled { get; set; }
    public decimal? SettledAmount { get; set; }
    public DateOnly? SettledDate { get; set; }
    /// <summary>التكلفة الفعلية للخامات المصروفة على الأمر (صافي الصرف ناقص الإرجاع).</summary>
    public decimal MaterialActualCost { get; set; }
    /// <summary>إغلاق الأمر: التاريخ والمسؤول والخصم والفرق — تسوية مقفولة بسجل.</summary>
    public DateTime? ClosedAt { get; set; }
    public int? ClosedByUserId { get; set; }
    public string? ClosedByName { get; set; }
    public decimal SettlementDiscount { get; set; }
    public decimal SettlementDifference { get; set; }
    public string? CloseNotes { get; set; }
    /// <summary>إغلاق الأمر بالتكلفة الفعلية ومقارنتها بالمقدر.</summary>
    public decimal EstimatedCostTotal { get; set; }
    public decimal ActualCost { get; set; }
    public decimal CostVariance { get; set; }
    public decimal CostVariancePct { get; set; }
    public DateTime? StatusMessageSentAt { get; set; }
    /// <summary>الموافقة اللي سمحت بآخر تعديل بعد الحفظ.</summary>
    public int? LastEditApprovalId { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? CreatedByUserId { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
    public ICollection<PrintingCostLine> CostLines { get; set; } = new List<PrintingCostLine>();
    public ICollection<PrintingJobColor> Colors { get; set; } = new List<PrintingJobColor>();
    public ICollection<PrintingJobSize> Sizes { get; set; } = new List<PrintingJobSize>();
    public ICollection<PrintingFabricColor> FabricColors { get; set; } = new List<PrintingFabricColor>();
    public ICollection<PrintingMaterialIssue> MaterialIssues { get; set; } = new List<PrintingMaterialIssue>();
    public ICollection<PrintingQualityIssue> QualityIssues { get; set; } = new List<PrintingQualityIssue>();
    public ICollection<PrintingSettlement> Settlements { get; set; } = new List<PrintingSettlement>();
}

public class PrintingCostLine
{
    public int Id { get; set; }
    public int JobId { get; set; }
    public string Category { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsFixed { get; set; }
    public decimal Amount { get; set; }
    public string? Basis { get; set; }
    public PrintingJob? Job { get; set; }
}

public class PrintingStageLog
{
    public int Id { get; set; }
    public int JobId { get; set; }
    public string Stage { get; set; } = string.Empty;
    public DateOnly WorkDate { get; set; }
    public int QtyIn { get; set; }
    public int QtyOut { get; set; }
    public int QtyDefect { get; set; }
    public int? EmployeeId { get; set; }
    public int MinutesWorked { get; set; }
    public decimal PieceRate { get; set; }
    public decimal Wage { get; set; }
    public int? PayrollLineId { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class PrintingQualityIssue
{
    public int Id { get; set; }
    public int JobId { get; set; }
    public DateOnly IssueDate { get; set; }
    public string IssueType { get; set; } = string.Empty;
    public int Qty { get; set; }
    /// <summary>الكمية اللي أعيد طباعتها بسبب المشكلة.</summary>
    public int ReprintQty { get; set; }
    public string? Reason { get; set; }
    public string? Action { get; set; }
    public decimal Cost { get; set; }
    /// <summary>تكلفة إعادة الطباعة (خامات + وقت) — بتتحسب على الأمر.</summary>
    public decimal ReprintCost { get; set; }
}

public class PrintingJobColor
{
    public int Id { get; set; }
    public int JobId { get; set; }
    public int ColorNo { get; set; }
    public string ColorName { get; set; } = string.Empty;
    public string? InkType { get; set; }
    public string? ScreenNo { get; set; }
    /// <summary>ترتيب الطباعة على الشبلونة (١، ٢، ٣ …).</summary>
    public int PrintOrder { get; set; }
    public decimal InkGramsPerPiece { get; set; }
    public decimal PrintAreaCm2 { get; set; }
    public decimal CoveragePct { get; set; }
    public decimal GramsPerCm2 { get; set; }
    public decimal InkPricePerKg { get; set; }
    public decimal? DirectGramsPer1000Pieces { get; set; }
    public PrintingJob? Job { get; set; }
}

public class PrintingJobSize
{
    public int Id { get; set; }
    public int JobId { get; set; }
    public string SizeName { get; set; } = string.Empty;
    public int QtyRequired { get; set; }
    public int QtyPrinted { get; set; }
    public int DefectQty { get; set; }
    /// <summary>سقوط الطباعة للمقاس: المسافة من الرقبة (سم).</summary>
    public decimal DropNeckCm { get; set; }
    /// <summary>المسافة من الكم (سم).</summary>
    public decimal DropSleeveCm { get; set; }
    /// <summary>عرض الطباعة (سم).</summary>
    public decimal DropWidthCm { get; set; }
    public PrintingJob? Job { get; set; }
}

/// <summary>دفعة محصّلة على أمر طباعة (payments_received في القديم).</summary>
public class PrintingOrderPayment
{
    public int Id { get; set; }
    public int JobId { get; set; }
    public decimal Amount { get; set; }
    public DateOnly PaymentDate { get; set; }
    public string Method { get; set; } = "cash";
    public string? Notes { get; set; }
    public int? JournalEntryId { get; set; }
    public DateTime CreatedAt { get; set; }
    public PrintingJob? Job { get; set; }
}

public static class PrintingJobStatus
{
    public const string Prep = "prep";
    public const string Printing = "printing";
    public const string Dryer = "dryer";
    public const string Quality = "quality";
    public const string Completed = "completed";
    public const string Cancelled = "cancelled";
}
