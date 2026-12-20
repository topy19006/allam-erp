using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed class SettingsService
{
    private readonly IAppDbContext _db;
    public SettingsService(IAppDbContext db) => _db = db;

    public async Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        var setting = await _db.AppSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == key, cancellationToken);
        return setting?.Value;
    }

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
    }

    public Task<List<AppSetting>> AllAsync(CancellationToken cancellationToken = default) =>
        _db.AppSettings.AsNoTracking().OrderBy(s => s.Key).ToListAsync(cancellationToken);
}
