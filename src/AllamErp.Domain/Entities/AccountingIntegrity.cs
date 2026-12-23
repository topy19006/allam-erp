namespace AllamErp.Domain.Entities;

/// <summary>
/// سعر صرف عملة مقابل العملة الأساسية (الجنيه) بتاريخ سريان. العملة الأساسية نفسها سعرها ١ دايمًا.
/// أي مستند بعملة أجنبية بيحتفظ بسعر الصرف اللي اتسجل وقت إنشائه، فتغيير السعر بعد كده مايغيّرش قيود قديمة.
/// </summary>
public class CurrencyRate
{
    public int Id { get; set; }
    public string Code { get; set; } = CurrencyCodes.Base;
    public string NameAr { get; set; } = "جنيه مصري";
    /// <summary>كام جنيه يساوي ١ من العملة دي.</summary>
    public decimal Rate { get; set; } = 1m;
    public DateOnly EffectiveDate { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
}

public static class CurrencyCodes
{
    public const string Base = "EGP";

    public static bool IsBase(string? code) =>
        string.IsNullOrWhiteSpace(code) || string.Equals(code, Base, StringComparison.OrdinalIgnoreCase);
}

/// <summary>جرد كاش فعلي لخزنة: الرصيد الدفتري مقابل المعدود، وفرق الجرد بقيد مستقل.</summary>
public class CashCount
{
    public int Id { get; set; }
    public int CashBoxId { get; set; }
    public DateOnly CountDate { get; set; }
    public decimal BookBalance { get; set; }
    public decimal CountedBalance { get; set; }
    public decimal Difference { get; set; }
    public string Status { get; set; } = "posted";
    public int? JournalEntryId { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? CreatedByUserId { get; set; }
}

/// <summary>شهادة خصم وإضافة على مورد: إجمالي المبلغ، النسبة، وقيمة الخصم المرحّلة على حساب الضريبة.</summary>
public class WhtCertificate
{
    public int Id { get; set; }
    public string CertNumber { get; set; } = string.Empty;
    public int SupplierId { get; set; }
    public int? VoucherId { get; set; }
    public DateOnly CertDate { get; set; }
    public decimal GrossAmount { get; set; }
    public decimal RatePct { get; set; }
    public decimal WhtAmount { get; set; }
    public int? JournalEntryId { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? CreatedByUserId { get; set; }
}

/// <summary>سجل تغيير سعر بيع أو تكلفة صنف: القيمة القديمة والجديدة ومين غيّرها.</summary>
public class PriceChangeLog
{
    public long Id { get; set; }
    public int ItemId { get; set; }
    /// <summary>sale أو cost.</summary>
    public string Kind { get; set; } = "sale";
    public decimal OldValue { get; set; }
    public decimal NewValue { get; set; }
    public string? Reason { get; set; }
    public int? ChangedByUserId { get; set; }
    public string? ChangedByName { get; set; }
    public DateTime ChangedAt { get; set; }
}

/// <summary>فجوة ترقيم معروفة السبب — التقرير بيوضّح سبب كل رقم ناقص بدل ما يبقى مجهول.</summary>
public class NumberGapLog
{
    public long Id { get; set; }
    public string DocType { get; set; } = string.Empty;
    public int Year { get; set; }
    public int MissingNumber { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateTime At { get; set; }
    public int? UserId { get; set; }
}

/// <summary>
/// فرق تقريب اتسجل على مستند: بيتجمع ويتُرحّل كل فترة على حساب «فروق تقريب»
/// بدل ما يفضل مبعثر على أرصدة العملاء أو الخزائن.
/// </summary>
public class RoundingEntry
{
    public long Id { get; set; }
    public DateOnly EntryDate { get; set; }
    public string SourceType { get; set; } = string.Empty;
    public int? SourceId { get; set; }
    public decimal Amount { get; set; }
    public bool Posted { get; set; }
    public int? JournalEntryId { get; set; }
    public DateTime At { get; set; }
}
