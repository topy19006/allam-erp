using System.Text.Json;
using AllamErp.Application.Abstractions;
using AllamErp.Shared;

namespace AllamErp.Application.Services;

/// <summary>
/// المسودات (بند ١٩٥): حفظ تلقائي كل ١٥ ثانية للمستند اللي لسه بيتكتب،
/// واسترجاع «مسودة غير مكتملة» لما البرنامج يتقفل أو الكهرباء تقطع.
/// </summary>
public sealed class DraftService
{
    public static readonly TimeSpan AutosaveInterval = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan MaxDraftAge = TimeSpan.FromDays(14);

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = false
    };

    private readonly IDraftStore _store;
    private readonly IClock _clock;

    public DraftService(IDraftStore store, IClock clock)
    {
        _store = store;
        _clock = clock;
    }

    public static string KeyFor(string screen, string? documentNumber) =>
        string.IsNullOrWhiteSpace(documentNumber) ? $"{screen}:new" : $"{screen}:{documentNumber}";

    public Task SaveAsync(string key, string screen, string title, object payload, string? userName = null,
        CancellationToken cancellationToken = default)
    {
        var json = JsonSerializer.Serialize(payload, Json);
        return _store.SaveAsync(new DocumentDraft(key, screen, title, json, _clock.UtcNow, userName), cancellationToken);
    }

    public async Task<T?> LoadAsync<T>(string key, CancellationToken cancellationToken = default)
    {
        var draft = await _store.GetAsync(key, cancellationToken);
        if (draft is null || string.IsNullOrWhiteSpace(draft.PayloadJson)) return default;

        try
        {
            return JsonSerializer.Deserialize<T>(draft.PayloadJson, Json);
        }
        catch (JsonException)
        {
            return default;
        }
    }

    /// <summary>المسودات غير المكتملة لشاشة معينة — بتظهر للمستخدم أول ما يفتح الشاشة.</summary>
    public Task<IReadOnlyList<DocumentDraft>> IncompleteAsync(string screen, CancellationToken cancellationToken = default) =>
        _store.ListAsync(screen, cancellationToken);

    public Task<bool> DiscardAsync(string key, CancellationToken cancellationToken = default) =>
        _store.DeleteAsync(key, cancellationToken);

    /// <summary>تنظيف المسودات القديمة — بيتنفذ في المهمة الأسبوعية (بند ٩٠).</summary>
    public Task<int> PruneAsync(CancellationToken cancellationToken = default) =>
        _store.PruneAsync(MaxDraftAge, cancellationToken);
}
