using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record AssetRow(int Id, string Code, string Name, string? Category, decimal Cost, decimal Residual,
    int LifeMonths, decimal Accumulated, decimal BookValue, decimal MonthlyAmount, DateOnly PurchaseDate,
    string Status, string? CostCenter);

public sealed record DepreciationRow(string Month, decimal Amount, decimal Accumulated, decimal BookValue);

/// <summary>
/// سجل الأصول وإهلاك شهري تلقائي بالقيد، والقيمة الدفترية في أي تاريخ من سجل الإهلاك نفسه.
/// </summary>
public sealed class FixedAssetService
{
    private readonly IAppDbContext _db;
    private readonly JournalPostingService _posting;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public FixedAssetService(IAppDbContext db, JournalPostingService posting, IAuditWriter audit,
        ICurrentUser currentUser, IClock clock)
    {
        _db = db;
        _posting = posting;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
    }

    public static decimal MonthlyAmount(decimal cost, decimal residual, int lifeMonths) =>
        lifeMonths <= 0 ? 0m : RoundingPolicy.Money(Math.Max(0m, cost - residual) / lifeMonths);

    public async Task<List<AssetRow>> ListAsync(CancellationToken cancellationToken = default)
    {
        var assets = await _db.FixedAssets.AsNoTracking().OrderBy(a => a.AssetCode).ToListAsync(cancellationToken);
        var centers = await _db.CostCenters.AsNoTracking().Select(c => new { c.Id, c.NameAr }).ToListAsync(cancellationToken);

        return assets.Select(asset =>
        {
            var monthly = MonthlyAmount(asset.Cost, asset.ResidualValue, asset.UsefulLifeMonths);
            return new AssetRow(asset.Id, asset.AssetCode, asset.Name, asset.Category,
                RoundingPolicy.Money(asset.Cost), RoundingPolicy.Money(asset.ResidualValue), asset.UsefulLifeMonths,
                RoundingPolicy.Money(asset.AccumDepreciation),
                RoundingPolicy.Money(asset.Cost - asset.AccumDepreciation), monthly, asset.PurchaseDate,
                asset.Status, centers.FirstOrDefault(c => c.Id == asset.CostCenterId)?.NameAr);
        }).ToList();
    }

    public async Task<Result<FixedAsset>> CreateAsync(string code, string name, string? category, decimal cost,
        decimal residual, int lifeMonths, DateOnly purchaseDate, int? costCenterId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name))
            return Result.Failure<FixedAsset>(new Error("asset.required", "كود واسم الأصل مطلوبين"));
        if (cost <= 0m) return Result.Failure<FixedAsset>(new Error("asset.cost", "تكلفة الأصل يجب أن تكون أكبر من صفر"));
        if (residual < 0m || residual >= cost)
            return Result.Failure<FixedAsset>(new Error("asset.residual", "القيمة التخريدية لازم تكون أقل من التكلفة"));
        if (lifeMonths <= 0)
            return Result.Failure<FixedAsset>(new Error("asset.life", "العمر الإنتاجي بالأشهر لازم يكون أكبر من صفر"));
        if (await _db.FixedAssets.AnyAsync(a => a.AssetCode == code, cancellationToken))
            return Result.Failure<FixedAsset>(new Error("asset.duplicate", "كود الأصل مستخدم بالفعل"));

        var assetAccount = await _posting.ResolveAccountIdAsync(AccountKeys.FixedAssets, cancellationToken);
        var accumAccount = await _posting.ResolveAccountIdAsync(AccountKeys.AccumulatedDepreciation, cancellationToken);
        var expenseAccount = await _posting.ResolveAccountIdAsync(AccountKeys.DepreciationExpense, cancellationToken);
        if (assetAccount is null || accumAccount is null || expenseAccount is null)
            return Result.Failure<FixedAsset>(new Error("asset.mapping", "ربط حسابات الأصول غير مكتمل"));

        var codeOf = await _db.Accounts.AsNoTracking()
            .Where(a => a.Id == assetAccount.Value || a.Id == accumAccount.Value || a.Id == expenseAccount.Value)
            .ToListAsync(cancellationToken);

        var asset = new FixedAsset
        {
            AssetCode = code.Trim(),
            Name = name.Trim(),
            Category = category,
            Cost = cost,
            ResidualValue = residual,
            UsefulLifeMonths = lifeMonths,
            AccumDepreciation = 0m,
            PurchaseDate = purchaseDate,
            AssetAccountCode = codeOf.First(a => a.Id == assetAccount.Value).Code,
            AccumAccountCode = codeOf.First(a => a.Id == accumAccount.Value).Code,
            DeprExpenseAccountCode = codeOf.First(a => a.Id == expenseAccount.Value).Code,
            Status = "active",
            CostCenterId = costCenterId
        };

        _db.FixedAssets.Add(asset);
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("asset.create", nameof(FixedAsset), asset.Id.ToString(),
            newValueJson: $"{asset.AssetCode};{asset.Name};{asset.Cost};{lifeMonths}", cancellationToken: cancellationToken);
        return Result.Success(asset);
    }

    /// <summary>إهلاك شهر كامل لكل الأصول النشطة. الشهر مرة واحدة بس، والقيد بيتحسب من القيمة المتبقية.</summary>
    public async Task<Result<decimal>> DepreciateMonthAsync(string month, CancellationToken cancellationToken = default)
    {
        if (!TryParseMonth(month, out var first, out var last))
            return Result.Failure<decimal>(new Error("asset.month", "صيغة الشهر غير صحيحة (yyyy-MM)"));

        var already = await _db.DepreciationEntries.Where(e => e.Month == month)
            .Select(e => e.AssetId).ToListAsync(cancellationToken);

        var expenseAccountId = await _posting.ResolveAccountIdAsync(AccountKeys.DepreciationExpense, cancellationToken);
        var accumAccountId = await _posting.ResolveAccountIdAsync(AccountKeys.AccumulatedDepreciation, cancellationToken);
        if (expenseAccountId is null || accumAccountId is null)
            return Result.Failure<decimal>(new Error("asset.mapping", "ربط حسابات الإهلاك غير مكتمل"));

        var assets = await _db.FixedAssets
            .Where(a => a.Status == "active" && a.PurchaseDate <= last && !already.Contains(a.Id))
            .ToListAsync(cancellationToken);

        var total = 0m;
        foreach (var asset in assets)
        {
            var depreciable = RoundingPolicy.Money(asset.Cost - asset.ResidualValue - asset.AccumDepreciation);
            if (depreciable <= 0m) continue;

            var amount = Math.Min(MonthlyAmount(asset.Cost, asset.ResidualValue, asset.UsefulLifeMonths), depreciable);
            if (amount <= 0m) continue;

            var posted = await _posting.PostAsync(new PostJournalRequest(last, new[]
            {
                new JournalLineRequest(expenseAccountId.Value, amount, 0m, asset.CostCenterId,
                    $"إهلاك {asset.Name} - {month}"),
                new JournalLineRequest(accumAccountId.Value, 0m, amount, asset.CostCenterId,
                    $"مجمع إهلاك {asset.AssetCode}")
            }, "depreciation", $"إهلاك شهر {month}", nameof(FixedAsset), asset.Id), cancellationToken);

            if (posted.IsFailure)
                return Result.Failure<decimal>(posted.Error);

            asset.AccumDepreciation = RoundingPolicy.Money(asset.AccumDepreciation + amount);
            if (asset.AccumDepreciation >= RoundingPolicy.Money(asset.Cost - asset.ResidualValue))
                asset.Status = "fully_depreciated";

            _db.DepreciationEntries.Add(new DepreciationEntry
            {
                AssetId = asset.Id,
                Month = month,
                Amount = amount,
                JournalEntryId = posted.Value.Id,
                At = _clock.UtcNow,
                CreatedByUserId = _currentUser.UserId
            });

            total = RoundingPolicy.Money(total + amount);
        }

        await _db.SaveChangesAsync(cancellationToken);
        if (total > 0m)
        {
            await _audit.WriteAsync("asset.depreciate", nameof(DepreciationEntry), month,
                newValueJson: total.ToString(System.Globalization.CultureInfo.InvariantCulture),
                cancellationToken: cancellationToken);
        }

        return Result.Success(total);
    }

    public async Task<decimal> BookValueAsync(int assetId, DateOnly asOf, CancellationToken cancellationToken = default)
    {
        var asset = await _db.FixedAssets.AsNoTracking().FirstOrDefaultAsync(a => a.Id == assetId, cancellationToken);
        if (asset is null) return 0m;

        var month = asOf.ToString("yyyy-MM");
        var accumulated = await _db.DepreciationEntries.AsNoTracking()
            .Where(e => e.AssetId == assetId && string.Compare(e.Month, month) <= 0)
            .SumAsync(e => e.Amount, cancellationToken);

        return RoundingPolicy.Money(asset.Cost - accumulated);
    }

    public async Task<List<DepreciationRow>> ScheduleAsync(int assetId, CancellationToken cancellationToken = default)
    {
        var asset = await _db.FixedAssets.AsNoTracking().FirstOrDefaultAsync(a => a.Id == assetId, cancellationToken);
        if (asset is null) return new List<DepreciationRow>();

        var entries = await _db.DepreciationEntries.AsNoTracking()
            .Where(e => e.AssetId == assetId).OrderBy(e => e.Month).ToListAsync(cancellationToken);

        var accumulated = 0m;
        var rows = new List<DepreciationRow>(entries.Count);
        foreach (var entry in entries)
        {
            accumulated = RoundingPolicy.Money(accumulated + entry.Amount);
            rows.Add(new DepreciationRow(entry.Month, RoundingPolicy.Money(entry.Amount), accumulated,
                RoundingPolicy.Money(asset.Cost - accumulated)));
        }

        return rows;
    }

    public static bool TryParseMonth(string month, out DateOnly first, out DateOnly last)
    {
        first = default;
        last = default;
        if (!DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", out var parsed)) return false;
        first = parsed;
        last = parsed.AddMonths(1).AddDays(-1);
        return true;
    }
}
