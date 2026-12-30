namespace AllamErp.Domain.Entities;

/// <summary>
/// ملخص شهري لكل قسم: التقارير التجميعية (أداء الأقسام، لوحة المالك، التقرير الإداري) كانت
/// بتلف على سطور الإنتاج والهالك كلها كل مرة (٤٠٠ ألف + ٤٠٠ ألف على ١٠٠×). الملخص بيتحسب مرة
/// ويتقرا في صفوف قليلة. الأعمدة الرقمية هنا أرقام جاهزة، مش مجاميع محسوبة وقت القراءة.
/// </summary>
public class MonthlyDepartmentSummary
{
    public int Id { get; set; }

    /// <summary>الشهر بصيغة yyyy-MM.</summary>
    public string Month { get; set; } = string.Empty;

    public string Department { get; set; } = string.Empty;
    public int Orders { get; set; }
    public int Qty { get; set; }
    public decimal Cost { get; set; }
    public decimal Revenue { get; set; }
    public int GoodQty { get; set; }
    public int DefectQty { get; set; }
    public decimal Wage { get; set; }
    public int WasteQty { get; set; }
    public decimal WasteValue { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>
/// ملخص شهري لحركة كل صنف في كل مخزن: وارد ومنصرف وقيمتهم — بدل ما تقرير «الشراء مقابل
/// الاستهلاك» يقرا ٤٠٠ ألف حركة مخزون كل مرة.
/// </summary>
public class MonthlyItemFlowSummary
{
    public int Id { get; set; }
    public string Month { get; set; } = string.Empty;
    public int ItemId { get; set; }
    public int WarehouseId { get; set; }
    public decimal PurchasedQty { get; set; }
    public decimal ConsumedQty { get; set; }
    public decimal PurchasedValue { get; set; }
    public decimal ConsumedValue { get; set; }
    public DateTime UpdatedAt { get; set; }
}
