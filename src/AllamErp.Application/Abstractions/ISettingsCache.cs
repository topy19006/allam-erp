namespace AllamErp.Application.Abstractions;

/// <summary>
/// كاش في الذاكرة للإعدادات والصلاحيات (بند ٧٦): الشاشة كانت بتقرأ الإعدادات من القاعدة كل مرة،
/// والكاش بيوفر عشرات الاستعلامات، وبيتصفّر عند أي تعديل.
/// </summary>
public interface ISettingsCache
{
    int Hits { get; }

    int Misses { get; }

    bool TryGet(string key, out string? value);

    void Set(string key, string? value);

    /// <summary>تصفير مفتاح واحد أو الكاش كله (null).</summary>
    void Invalidate(string? key = null);

    int Count { get; }
}
