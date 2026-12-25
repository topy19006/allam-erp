namespace AllamErp.Domain.Entities;

/// <summary>أنواع سندات أمانة القماش — كل سند بيغيّر الرصيد في اتجاه واحد بس.</summary>
public static class CustodyVoucherKind
{
    public const string Receipt = "receipt";
    public const string Issue = "issue";
    public const string Delivery = "delivery";
    public const string Surplus = "surplus";
    public const string Deficit = "deficit";

    public static bool Increases(string? kind) => kind is Receipt or Surplus;

    public static bool IsKnown(string? kind) =>
        kind is Receipt or Issue or Delivery or Surplus or Deficit;

    public static string Label(string? kind) => kind switch
    {
        Receipt => "استلام قماش",
        Issue => "صرف للتشغيل",
        Delivery => "تسليم للعميل",
        Surplus => "زيادة جرد",
        Deficit => "عجز جرد",
        _ => kind ?? "—"
    };
}

/// <summary>
/// سند أمانة: استلام · صرف · تسليم · زيادة/عجز جرد. السندات هي كشف حساب العميل،
/// ومجموعها لازم يساوي رصيد الأمانة — الجرد بينزل كسند عجز أو زيادة منسوب للعميل.
/// </summary>
public class CustomerCustodyVoucher
{
    public int Id { get; set; }
    public string VoucherNumber { get; set; } = string.Empty;
    public int CustomerId { get; set; }
    public int CustodyId { get; set; }
    /// <summary>receipt / issue / delivery / surplus / deficit.</summary>
    public string Kind { get; set; } = CustodyVoucherKind.Receipt;
    public DateOnly VoucherDate { get; set; }
    public decimal Metres { get; set; }
    public int RollCount { get; set; }
    public decimal RollWidthCm { get; set; }
    public string FabricDesc { get; set; } = string.Empty;
    /// <summary>الأمر اللي القماش اتصرف عليه.</summary>
    public int? ProductionOrderId { get; set; }
    /// <summary>الجرد اللي طلع منه السند (زيادة أو عجز).</summary>
    public int? CountSessionId { get; set; }
    public string? Notes { get; set; }
    public int? CreatedByUserId { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>جرد أمانة العملاء: ورقة مستقلة عن جرد المخزن، بتتقارن بالسندات مش بأرصدة الأصناف.</summary>
public class CustomerCustodyCount
{
    public int Id { get; set; }
    public string SessionNumber { get; set; } = string.Empty;
    /// <summary>الجرد لعميل واحد، أو لكل العملاء لو فاضي.</summary>
    public int? CustomerId { get; set; }
    public DateOnly CountDate { get; set; }
    /// <summary>draft / approved.</summary>
    public string Status { get; set; } = "draft";
    public string? Notes { get; set; }
    public int? ApprovedByUserId { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public ICollection<CustomerCustodyCountLine> Lines { get; set; } = new List<CustomerCustodyCountLine>();
}

/// <summary>سطر جرد أمانة: رصيد الدفتر مقابل المعدود، والفرق زيادة أو عجز منسوب للعميل.</summary>
public class CustomerCustodyCountLine
{
    public int Id { get; set; }
    public int SessionId { get; set; }
    public int CustodyId { get; set; }
    public decimal SystemMetres { get; set; }
    public decimal CountedMetres { get; set; }
    /// <summary>موجب = زيادة عند العميل، سالب = عجز.</summary>
    public decimal VarianceMetres { get; set; }
    /// <summary>السند اللي اتولد من الفرق واتنسب للعميل.</summary>
    public int? VoucherId { get; set; }
    public string? Notes { get; set; }
    public CustomerCustodyCount? Session { get; set; }
}
