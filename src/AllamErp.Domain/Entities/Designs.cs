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

/// <summary>
/// فصل ألوان محفوظ: التصميم اللي اتفصل، وأمر التشغيل اللي اتربط بيه، والقنوات اللي طلعت من المحرك.
/// الأفلام نفسها على القرص جوه <see cref="OutputFolder"/>، والسجل هنا.
/// </summary>
public class DesignSeparation
{
    public int Id { get; set; }
    public int? DesignId { get; set; }
    public Design? Design { get; set; }
    public int? PrintingJobId { get; set; }
    /// <summary>اسم التصميم وقت الفصل — بيفضل زي ما هو حتى لو الرسمة اتغير اسمها بعدين.</summary>
    public string DesignName { get; set; } = string.Empty;
    public string SourceFileName { get; set; } = string.Empty;
    /// <summary>الملف اللي اتفصل فعليًا (نسخة محفوظة جوه مجلد الفصول).</summary>
    public string SourcePath { get; set; } = string.Empty;
    public int ChannelCount { get; set; }
    public double Dpi { get; set; }
    public double DesignWidthCm { get; set; }
    public double DesignHeightCm { get; set; }
    /// <summary>تقدير الحبر للقطعة الواحدة بالجرام.</summary>
    public double InkGrams { get; set; }
    public int PreflightScore { get; set; }
    /// <summary>إعدادات الفصل كـJSON عشان الفصل يتعاد بنفس المدخلات.</summary>
    public string? OptionsJson { get; set; }
    /// <summary>تحذيرات المحرك (التدرّج، الشبكة، الزوايا) سطر لكل تحذير.</summary>
    public string? Warnings { get; set; }
    public string OutputFolder { get; set; } = string.Empty;
    public string? FilmsPdfPath { get; set; }
    public string? PreviewPath { get; set; }

    // ===== تجربة الطباعة: الفصل يفضل «معاينة» لحد ما تتسجل تجربة فعلية على قماش =====

    /// <summary>تاريخ تجربة الطباعة الفعلية (على القماش، مش على ورق).</summary>
    public DateOnly? TrialDate { get; set; }

    /// <summary>القماش اللي اطبع عليه في التجربة (قطن ١٨٠، بوليستر…).</summary>
    public string? TrialFabric { get; set; }

    /// <summary>لون القماش في التجربة.</summary>
    public string? TrialGarmentColor { get; set; }

    /// <summary>نتيجة التجربة: ok = طاب تمام، adjust = محتاج تعديل.</summary>
    public string? TrialResult { get; set; }

    public string? TrialNotes { get; set; }

    public DateTime? TrialRecordedAt { get; set; }

    public int? TrialRecordedByUserId { get; set; }

    /// <summary>جاهز للطباعة = فيه تجربة ناجحة. غير كده الفصل معاينة.</summary>
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public bool IsPrintReady => string.Equals(TrialResult, "ok", StringComparison.OrdinalIgnoreCase);

    public DateTime CreatedAt { get; set; }
    public int? CreatedByUserId { get; set; }
    public ICollection<DesignSeparationChannel> Channels { get; set; } = new List<DesignSeparationChannel>();
}

/// <summary>قناة (لون/أرضية/أسود) جوه فصل محفوظ — بترتيب البرس.</summary>
public class DesignSeparationChannel
{
    public int Id { get; set; }
    public int SeparationId { get; set; }
    public DesignSeparation? Separation { get; set; }
    public int PressOrder { get; set; }
    public string Name { get; set; } = string.Empty;
    /// <summary>underbase / black / color / white / special.</summary>
    public string Kind { get; set; } = "color";
    public string InkHex { get; set; } = "#000000";
    public double AngleDegrees { get; set; }
    public double Lpi { get; set; }
    public double CoveragePercent { get; set; }
    public string? PreviewPath { get; set; }
}
