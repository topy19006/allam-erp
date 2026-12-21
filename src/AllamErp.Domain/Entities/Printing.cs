namespace AllamErp.Domain.Entities;

public class PrintingJob
{
    public int Id { get; set; }
    public string JobNumber { get; set; } = string.Empty;
    public int? ProductionOrderId { get; set; }
    public int CustomerId { get; set; }
    public string? DesignName { get; set; }
    public string? ArtworkPath { get; set; }
    public int QtyRequired { get; set; }
    public int QtyPrinted { get; set; }
    public int DefectQty { get; set; }
    public string BlanksSource { get; set; } = "customer";
    public int ColorsCount { get; set; }
    public int ScreensCount { get; set; }
    public string? InkType { get; set; }
    public string? PrintLocation { get; set; }
    public int? MeshCount { get; set; }
    public int? DryerTemp { get; set; }
    public string Status { get; set; } = "prep";
    public decimal CostPerPiece { get; set; }
    public decimal SalePricePerPiece { get; set; }
    public bool IsSettled { get; set; }
    public decimal? SettledAmount { get; set; }
    public DateOnly? SettledDate { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? CreatedByUserId { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
    public ICollection<PrintingCostLine> CostLines { get; set; } = new List<PrintingCostLine>();
    public ICollection<PrintingJobColor> Colors { get; set; } = new List<PrintingJobColor>();
    public ICollection<PrintingJobSize> Sizes { get; set; } = new List<PrintingJobSize>();
    public ICollection<PrintingJobFabricColor> FabricColors { get; set; } = new List<PrintingJobFabricColor>();
    public ICollection<PrintingJobPosition> Positions { get; set; } = new List<PrintingJobPosition>();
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
    public string? Reason { get; set; }
    public string? Action { get; set; }
    public decimal Cost { get; set; }
}

public class PrintingJobColor
{
    public int Id { get; set; }
    public int JobId { get; set; }
    public int ColorNo { get; set; }
    public string ColorName { get; set; } = string.Empty;
    public string? InkType { get; set; }
    public string? ScreenNo { get; set; }
    public decimal InkGramsPerPiece { get; set; }
    public decimal PrintAreaCm2 { get; set; }
    public decimal CoveragePct { get; set; }
    public decimal GramsPerCm2 { get; set; }
    public decimal InkPricePerKg { get; set; }
    public decimal? DirectGramsPer1000Pieces { get; set; }
    /// <summary>True for the underbase (white) arm printed before the colours.</summary>
    public bool IsUnderbase { get; set; }
    /// <summary>Flash/dry this arm before the next one.</summary>
    public bool FlashAfter { get; set; }
    /// <summary>Ink viscosity measured with a cup, in seconds.</summary>
    public decimal? ViscositySeconds { get; set; }

    // ── جدول الخلطة: نسب مكوّنات الحبر لهذا اللون ──
    public decimal BinderPct { get; set; }
    public decimal PastePct { get; set; }
    public decimal ThinnerPct { get; set; }
    public decimal RetarderPct { get; set; }

    public PrintingJob? Job { get; set; }
}

/// <summary>ألوان القماش في أمر الطباعة: الكمية المطلوبة والمطبوعة والتالفة لكل لون قماش.</summary>
public class PrintingJobFabricColor
{
    public int Id { get; set; }
    public int JobId { get; set; }
    public string ColorName { get; set; } = string.Empty;
    public string? ColorHex { get; set; }
    public int QtyRequired { get; set; }
    public int QtyPrinted { get; set; }
    public int DefectQty { get; set; }
    public PrintingJob? Job { get; set; }
}

/// <summary>جدول السقوط: موضع الطباعة على القطعة وأبعاده.</summary>
public class PrintingJobPosition
{
    public int Id { get; set; }
    public int JobId { get; set; }
    public string PositionName { get; set; } = string.Empty;
    public decimal WidthCm { get; set; }
    public decimal HeightCm { get; set; }
    public int? FromTopCm { get; set; }
    public int? FromEdgeCm { get; set; }
    public string? Notes { get; set; }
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
