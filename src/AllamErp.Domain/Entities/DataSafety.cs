namespace AllamErp.Domain.Entities;

/// <summary>
/// نتيجة فحص سلامة بيانات/قاعدة (بنود ٥٢ و٦٤ و٦٨): بنحفظ كل فحص بنتيجته عشان المدير يشوف
/// آخر فحص وامتى، وتقرير «آخر فحص نضيف» ما يعتمدش على ذاكرة حد.
/// </summary>
public class IntegrityCheckRun
{
    public int Id { get; set; }
    /// <summary>وقت الفحص بتوقيت UTC.</summary>
    public DateTime At { get; set; }
    /// <summary>مين شغّل الفحص: startup / daily / weekly / manual / post-restore / pre-close.</summary>
    public string TriggerType { get; set; } = "manual";
    /// <summary>نوع الفحص: data (سلامة البيانات) أو database (سلامة ملف القاعدة).</summary>
    public string Scope { get; set; } = "data";
    public int IssueCount { get; set; }
    public int DangerCount { get; set; }
    public int WarnCount { get; set; }
    public int DurationMs { get; set; }
    public string? Summary { get; set; }
    public string? UserName { get; set; }
    public List<IntegrityCheckIssue> Issues { get; set; } = new();
}

/// <summary>مشكلة واحدة من فحص السلامة، مع إجراء الإصلاح المقترح لو فيه إصلاح آمن.</summary>
public class IntegrityCheckIssue
{
    public int Id { get; set; }
    public int RunId { get; set; }
    public IntegrityCheckRun? Run { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Severity { get; set; } = "warn";
    public string Title { get; set; } = string.Empty;
    public string? Detail { get; set; }
    public string? Reference { get; set; }
    /// <summary>مفتاح الإصلاح المقترح، فاضي لو المشكلة محتاجة تدخل يدوي.</summary>
    public string? FixKey { get; set; }
}

/// <summary>
/// تجربة استعادة (بند ٥٥): بنفتح النسخة على قاعدة مؤقتة ونتأكد إنها سليمة وبها بيانات،
/// والنتيجة بتتسجل هنا عشان تظهر في شاشة النسخ.
/// </summary>
public class RestoreTestRun
{
    public int Id { get; set; }
    public DateTime At { get; set; }
    public string FilePath { get; set; } = string.Empty;
    public bool Ok { get; set; }
    public long SizeBytes { get; set; }
    public int TableCount { get; set; }
    public long RowCount { get; set; }
    public int DurationMs { get; set; }
    public string? Note { get; set; }
    public string? UserName { get; set; }
}
