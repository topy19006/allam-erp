namespace AllamErp.Domain.Entities;

/// <summary>
/// رسمة/تصميم طباعة في مكتبة القسم. الأصل محفوظ على القرص (ملف)، والبيانات والنسخة والسجل هنا.
/// </summary>
public class Design
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int? CustomerId { get; set; }
    /// <summary>نسخة الرسمة — كل تعديل بيفتح نسخة جديدة بدل ما يكتب فوق القديمة.</summary>
    public int Version { get; set; } = 1;
    public DateOnly? ApprovedAt { get; set; }
    public string? ApprovedBy { get; set; }
    public decimal WidthCm { get; set; }
    public decimal HeightCm { get; set; }
    public int ColorCount { get; set; }
    /// <summary>مكان السقوط: صدر / ظهر / كم.</summary>
    public string? Placement { get; set; }
    /// <summary>مسار الملف الأصلي داخل مجلد البرنامج — مش رابط خارجي.</summary>
    public string FilePath { get; set; } = string.Empty;
    public string OriginalFileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public int? CreatedByUserId { get; set; }
    public ICollection<DesignUsage> Usages { get; set; } = new List<DesignUsage>();
}

/// <summary>سجل استخدام الرسمة: في أنهي أمر طباعة، وبأي نسخة، وإمتى.</summary>
public class DesignUsage
{
    public int Id { get; set; }
    public int DesignId { get; set; }
    public Design? Design { get; set; }
    public int PrintingJobId { get; set; }
    public int Version { get; set; }
    public DateTime UsedAt { get; set; }
    public int? UsedByUserId { get; set; }
}
