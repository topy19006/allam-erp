namespace AllamErp.Domain.Entities;

/// <summary>هدف الشهر: مبيعات وإنتاج — بيتحدد من الرئيسية وبيتحفظ لحساب الشركة.</summary>
public class MonthlyGoal
{
    public int Id { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public decimal SalesTarget { get; set; }
    public decimal ProductionTarget { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int? UpdatedByUserId { get; set; }
}

/// <summary>تعليم إن التنبيه اتعمل — التنبيه بيختفي من المعلّق ويفضل في «تم».</summary>
public class AlertAcknowledgement
{
    public int Id { get; set; }
    /// <summary>مفتاح ثابت للتنبيه، زي late-order:12 — مش بيتغير مع الوقت.</summary>
    public string AlertKey { get; set; } = string.Empty;
    public DateTime AcknowledgedAt { get; set; }
    public int? UserId { get; set; }
}

/// <summary>ترتيب كروت الرئيسية وإظهارها لكل مستخدم على حسابه.</summary>
public class DashboardCardPreference
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string CardKey { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public bool IsHidden { get; set; }
}

/// <summary>تقرير مجدول: بيتولد PDF لوحده كل أسبوع أو كل شهر.</summary>
public class ScheduledReport
{
    public int Id { get; set; }
    public string ReportKey { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Frequency { get; set; } = "weekly";
    public string Format { get; set; } = "pdf";
    public bool IsActive { get; set; } = true;
    public DateTime? LastRunAt { get; set; }
    public DateTime NextRunAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? CreatedByUserId { get; set; }
}

/// <summary>ملف تقرير اتولد فعلاً — سجل «أحدث التقارير».</summary>
public class ReportRun
{
    public int Id { get; set; }
    public string ReportKey { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Format { get; set; } = "pdf";
    public string? FilePath { get; set; }
    public string PeriodLabel { get; set; } = string.Empty;
    public DateTime GeneratedAt { get; set; }
    public int? GeneratedByUserId { get; set; }
    /// <summary>manual أو schedule.</summary>
    public string TriggerType { get; set; } = "manual";
}
