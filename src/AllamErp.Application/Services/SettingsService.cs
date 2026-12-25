using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed class SettingsService
{
    private readonly IAppDbContext _db;
    private readonly ISettingsCache? _cache;

    /// <summary>الكاش اختياري: الاختبارات بتعمل الخدمة بقاعدة بس، والبرنامج بيمرّر الكاش.</summary>
    public SettingsService(IAppDbContext db, ISettingsCache? cache = null)
    {
        _db = db;
        _cache = cache;
    }

    public async Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        // بند ٧٦: الكاش في الذاكرة أولاً — الإعداد بيتقري من القاعدة مرة واحدة بس.
        if (_cache is not null && _cache.TryGet(key, out var cached)) return cached;

        var setting = await _db.AppSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == key, cancellationToken);
        _cache?.Set(key, setting?.Value);
        return setting?.Value;
    }

    /// <summary>تصفير الكاش — بيتنادى من أي مسار بيعدّل الإعدادات مباشرة.</summary>
    public void InvalidateCache(string? key = null) => _cache?.Invalidate(key);

    public async Task<decimal> GetDecimalAsync(string key, decimal fallback, CancellationToken cancellationToken = default)
    {
        var raw = await GetAsync(key, cancellationToken);
        return decimal.TryParse(raw, System.Globalization.NumberStyles.Number,
            System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : fallback;
    }

    public async Task<bool> GetBoolAsync(string key, bool fallback, CancellationToken cancellationToken = default)
    {
        var raw = await GetAsync(key, cancellationToken);
        return bool.TryParse(raw, out var value) ? value : fallback;
    }

    public async Task<decimal> DefaultVatRateAsync(CancellationToken cancellationToken = default) =>
        await GetDecimalAsync(SettingKeys.DefaultVatRatePct, 14m, cancellationToken);

    /// <summary>جرامات الحبر للسم٢ — الافتراضي ٠٫٠١٢ لو المفتاح فاضي، ونفس الرقم في قسم فصل الألوان.</summary>
    public async Task<decimal> InkGramsPerCm2Async(CancellationToken cancellationToken = default) =>
        await GetDecimalAsync(SettingKeys.InkGramsPerCm2, 0.012m, cancellationToken);

    public async Task<int> MinPrintingOrderQtyAsync(CancellationToken cancellationToken = default) =>
        (int)await GetDecimalAsync(SettingKeys.MinPrintingOrderQty, 200m, cancellationToken);

    public async Task SetAsync(string key, string value, CancellationToken cancellationToken = default)
    {
        var setting = await _db.AppSettings.FirstOrDefaultAsync(s => s.Key == key, cancellationToken);
        if (setting is null)
        {
            _db.AppSettings.Add(new AppSetting { Key = key, Value = value, DataType = "string" });
        }
        else
        {
            setting.Value = value;
        }

        await _db.SaveChangesAsync(cancellationToken);

        // بعد أي تعديل الكاش بيتصفّر فورًا، فالشاشة اللي بعدها بتشوف القيمة الجديدة.
        _cache?.Set(key, value);
    }

    public Task<List<AppSetting>> AllAsync(CancellationToken cancellationToken = default) =>
        _db.AppSettings.AsNoTracking().OrderBy(s => s.Key).ToListAsync(cancellationToken);
}
