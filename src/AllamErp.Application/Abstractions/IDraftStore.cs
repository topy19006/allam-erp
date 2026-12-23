namespace AllamErp.Application.Abstractions;

/// <summary>
/// مسودة مستند غير مكتمل (بند ١٩٥): بتتحفظ كل ١٥ ثانية، ولو البرنامج قفل بترجع للمستخدم.
/// </summary>
public sealed record DocumentDraft(
    string Key,
    string Screen,
    string Title,
    string PayloadJson,
    DateTime UpdatedAt,
    string? UserName = null)
{
    public string AgeLabel(DateTime now)
    {
        var span = now - UpdatedAt;
        if (span.TotalMinutes < 1) return "من ثواني";
        if (span.TotalMinutes < 60) return $"من {(int)span.TotalMinutes} دقيقة";
        if (span.TotalHours < 24) return $"من {(int)span.TotalHours} ساعة";
        return $"من {(int)span.TotalDays} يوم";
    }
}

/// <summary>مخزن المسودات — ملفات محلية، عشان المسودة تفضل موجودة حتى لو القاعدة نفسها اتقفلت.</summary>
public interface IDraftStore
{
    Task SaveAsync(DocumentDraft draft, CancellationToken cancellationToken = default);

    Task<DocumentDraft?> GetAsync(string key, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DocumentDraft>> ListAsync(string? screen = null, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>حذف المسودات الأقدم من مدة معينة — التنظيف الدوري (بند ٩٠).</summary>
    Task<int> PruneAsync(TimeSpan maxAge, CancellationToken cancellationToken = default);
}
