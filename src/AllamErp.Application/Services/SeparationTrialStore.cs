using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>نتيجة تجربة الطباعة على القماش.</summary>
public enum SeparationTrialResult
{
    /// <summary>طاب تمام — الفصل بقى جاهز للطباعة.</summary>
    Ok,
    /// <summary>محتاج تعديل — الفصل يفضل معاينة.</summary>
    Adjust,
}

/// <summary>تجربة طباعة فعلية على قماش: التاريخ والقماش والنتيجة.</summary>
public sealed record SeparationTrialRequest(
    DateOnly TrialDate,
    string Fabric,
    string GarmentColor,
    SeparationTrialResult Result,
    string? Notes);

/// <summary>تجربة محفوظة لفصل واحد.</summary>
public sealed record SeparationTrialInfo(
    DateOnly Date,
    string Fabric,
    string GarmentColor,
    string Result,
    string? Notes,
    DateTime RecordedAt)
{
    /// <summary>التجربة ناجحة = الفصل بقى جاهز للطباعة.</summary>
    public bool IsReady => string.Equals(Result, "ok", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// مخزن تجربة الطباعة لفصل — **المكان الوحيد** اللي بيعرف التجربة بتتخزن فين.
///
/// النهارده التخزين في جدول الإعدادات بمفتاح `Separation.Trial.&lt;id&gt;`، عن قصد: من غير
/// ترحيل جديد. لما يبقى فيه ترحيل، بيتحول لأعمدة على <c>DesignSeparations</c>
/// (TrialDate date · TrialFabric nvarchar(250) · TrialGarmentColor nvarchar(250) ·
/// TrialResult nvarchar(30) · TrialNotes nvarchar(250) · TrialRecordedAt datetime2(0) ·
/// TrialRecordedByUserId int) والتغيير كله جوه الثلاث دوال اللي تحت — مفيش سطر برّاهم بيتغيّر.
///
/// عمود واحد للفصل مش جدول منفصل: الفصل بيتعلم «جاهز» من أول تجربة ناجحة، وتجربة تانية
/// معناها فصل جديد محفوظ. الجدول المنفصل يستاهل بس لو بقى مطلوب سجل تجارب متعدد.
/// </summary>
public sealed class SeparationTrialStore
{
    private const string KeyPrefix = "Separation.Trial.";

    private readonly IAppDbContext _db;

    public SeparationTrialStore(IAppDbContext db) => _db = db;

    public async Task<SeparationTrialInfo?> GetAsync(int separationId, CancellationToken cancellationToken = default)
    {
        var key = Key(separationId);
        var raw = await _db.AppSettings.AsNoTracking()
            .Where(s => s.Key == key)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(cancellationToken);
        return Parse(raw);
    }

    /// <summary>تجارب كذا فصل في استعلام واحد — لقائمة الفصول المحفوظة.</summary>
    public async Task<IReadOnlyDictionary<int, SeparationTrialInfo>> GetManyAsync(
        IReadOnlyList<int> separationIds, CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<int, SeparationTrialInfo>();
        if (separationIds.Count == 0) return result;

        var keys = separationIds.ToDictionary(Key, id => id);
        var rows = await _db.AppSettings.AsNoTracking()
            .Where(s => keys.Keys.Contains(s.Key))
            .Select(s => new { s.Key, s.Value })
            .ToListAsync(cancellationToken);

        foreach (var row in rows)
        {
            if (!keys.TryGetValue(row.Key, out var id)) continue;
            if (Parse(row.Value) is { } trial) result[id] = trial;
        }

        return result;
    }

    public async Task SaveAsync(int separationId, SeparationTrialInfo trial,
        CancellationToken cancellationToken = default)
        => await new SettingsService(_db).SetAsync(Key(separationId), Format(trial), cancellationToken);

    private static string Key(int separationId) => $"{KeyPrefix}{separationId}";

    private static string Format(SeparationTrialInfo trial)
    {
        // عمود Value في جدول الإعدادات محدود بالحجم، فكل حقل بيتقص عند حده قبل التجميع —
        // قماش أو لون طويل من الشاشة ما يقصّش السطر في النص ويضيّع النتيجة.
        static string Cut(string? value, int max)
        {
            var text = (value ?? string.Empty).Replace('|', '/');
            return text.Length <= max ? text : text[..max];
        }

        return string.Join('|',
            trial.Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            Cut(trial.Fabric, 40),
            Cut(trial.GarmentColor, 20),
            Cut(trial.Result, 8),
            trial.RecordedAt.ToString("o", System.Globalization.CultureInfo.InvariantCulture),
            Cut(trial.Notes, 100));
    }

    private static SeparationTrialInfo? Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var parts = raw.Split('|');
        if (parts.Length < 6) return null;
        if (!DateOnly.TryParseExact(parts[0], "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var date)) return null;

        DateTime.TryParse(parts[4], System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.RoundtripKind, out var recordedAt);

        return new SeparationTrialInfo(date, parts[1], parts[2], parts[3],
            string.IsNullOrWhiteSpace(parts[5]) ? null : parts[5], recordedAt);
    }
}
