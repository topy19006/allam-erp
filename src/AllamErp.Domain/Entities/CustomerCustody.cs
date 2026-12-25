namespace AllamErp.Domain.Entities;

/// <summary>
/// أمانة قماش العميل: القماش اللي العميل سلّمه للمصنع وبيتصنّع أو بيتطبع عليه.
/// باين في المخزن، وبيتجرد لوحده، ومش في قيمة المخزن — يعني ملك العميل مش ملكنا.
/// سلّم − اتصرف = الرصيد.
/// </summary>
public class CustomerCustody
{
    public int Id { get; set; }

    public int CustomerId { get; set; }

    /// <summary>المخزن اللي القماش محفوظ فيه (مخزن القسم).</summary>
    public int? WarehouseId { get; set; }

    /// <summary>وصف القماش زي ما العميل كتبه: نوع · لون · بطانة.</summary>
    public string FabricDesc { get; set; } = string.Empty;

    /// <summary>عرض الرول بالسنتيمتر.</summary>
    public decimal RollWidthCm { get; set; }

    /// <summary>إجمالي اللي اترّسل من العميل (استلام) بالأمتار.</summary>
    public decimal MetresIn { get; set; }

    /// <summary>إجمالي اللي اتصرف على أوامر الشغل بالأمتار.</summary>
    public decimal MetresOut { get; set; }

    /// <summary>الرصيد الحالي بالأمتار — محسوب، مش مخزّن.</summary>
    public decimal Balance => MetresIn - MetresOut;

    public bool IsDeleted { get; set; }

    public DateTime CreatedAt { get; set; }
}
