using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Security;

/// <summary>
/// أول تشغيل (بند ٦): بدل كلمة سر مدير ثابتة معروفة (admin / Admin@1234)،
/// الحساب بيتعمل بكلمة سر عشوائية مش معروفة لأي حد، والبرنامج بيطلب من صاحب الجهاز
/// إنه يعيّن كلمة سر المدير قبل أول استخدام. مفيش كلمة سر بتتخزن نص صريح في أي مكان.
/// </summary>
public sealed class FirstRunSetupService
{
    public const string PendingKey = "Security.FirstRunPending";

    private readonly IAppDbContext _db;
    private readonly IPasswordHasher _hasher;
    private readonly SettingsService _settings;
    private readonly IClock _clock;
    private readonly IAuditWriter _audit;

    public FirstRunSetupService(IAppDbContext db, IPasswordHasher hasher, SettingsService settings, IClock clock,
        IAuditWriter audit)
    {
        _db = db;
        _hasher = hasher;
        _settings = settings;
        _clock = clock;
        _audit = audit;
    }

    public async Task<bool> IsPendingAsync(CancellationToken cancellationToken = default) =>
        await _settings.GetBoolAsync(PendingKey, false, cancellationToken);

    /// <summary>بيتعمل مرة واحدة بس: تعيين كلمة سر المدير وإطفاء علامة أول تشغيل.</summary>
    public async Task<Result> CompleteAsync(string userName, string password, string confirmPassword,
        CancellationToken cancellationToken = default)
    {
        if (!await IsPendingAsync(cancellationToken))
            return Result.Failure(new Error("firstrun.done", "إعداد أول تشغيل خلص بالفعل"));

        if (!string.Equals(password, confirmPassword, StringComparison.Ordinal))
            return Result.Failure(new Error("firstrun.mismatch", "كلمتا المرور غير متطابقتين"));

        var policy = await UserAdminService.ReadPolicyAsync(_settings, cancellationToken);
        var check = PasswordRules.Validate(password, policy, userName);
        if (check.IsFailure) return check;

        var user = await _db.Users.FirstOrDefaultAsync(u => u.UserName == userName, cancellationToken);
        if (user is null)
            return Result.Failure(new Error("firstrun.user", "حساب المدير مش موجود — أعد تشغيل البرنامج"));

        user.PasswordHash = _hasher.Hash(password);
        user.MustChangePassword = false;
        user.LastPasswordChangeAt = _clock.UtcNow;
        user.FailedAttempts = 0;
        user.LockedUntil = null;

        _db.PasswordHistories.Add(new PasswordHistory
        {
            UserId = user.Id, PasswordHash = user.PasswordHash, ChangedAt = _clock.UtcNow
        });

        var setting = await _db.AppSettings.FirstOrDefaultAsync(s => s.Key == PendingKey, cancellationToken);
        if (setting is not null) setting.Value = "false";
        else _db.AppSettings.Add(new AppSetting { Key = PendingKey, Value = "false" });

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("security.firstRun", nameof(User), user.Id.ToString(),
            reason: "تعيين كلمة سر المدير عند أول تشغيل", cancellationToken: cancellationToken);
        return Result.Success();
    }
}

/// <summary>
/// عزل البيانات بالفرع/المخزن (بند ١٥): المستخدم ممكن يتحدد له مخازن معينة،
/// فمايشوفش ولا يحرّك مخزون برّه نطاقه. مفيش تحديد = كل المخازن.
/// </summary>
public sealed class WarehouseScopeService
{
    public const string KeyPrefix = "Security.UserWarehouses.";

    private readonly IAppDbContext _db;
    private readonly SettingsService _settings;
    private readonly ICurrentUser _currentUser;

    public WarehouseScopeService(IAppDbContext db, SettingsService settings, ICurrentUser currentUser)
    {
        _db = db;
        _settings = settings;
        _currentUser = currentUser;
    }

    public static string KeyFor(int userId) => KeyPrefix + userId;

    /// <summary>قائمة المخازن المسموحة للمستخدم الحالي، أو null لو مسموح له بكل المخازن.</summary>
    public async Task<IReadOnlyList<int>?> AllowedAsync(CancellationToken cancellationToken = default)
    {
        if (_currentUser.UserId is not { } userId) return null;
        return await AllowedForAsync(userId, cancellationToken);
    }

    public async Task<IReadOnlyList<int>?> AllowedForAsync(int userId, CancellationToken cancellationToken = default)
    {
        var raw = await _settings.GetAsync(KeyFor(userId), cancellationToken);
        if (string.IsNullOrWhiteSpace(raw)) return null;

        var ids = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(part => int.TryParse(part, out var id) ? id : 0)
            .Where(id => id > 0)
            .Distinct()
            .ToList();

        return ids.Count == 0 ? null : ids;
    }

    public async Task<bool> CanAccessAsync(int warehouseId, CancellationToken cancellationToken = default)
    {
        var allowed = await AllowedAsync(cancellationToken);
        return allowed is null || allowed.Contains(warehouseId);
    }

    /// <summary>بيمنع الحركة على مخزن برّه نطاق المستخدم برسالة عربية واضحة.</summary>
    public async Task<Result> EnsureAccessAsync(int warehouseId, CancellationToken cancellationToken = default)
    {
        if (await CanAccessAsync(warehouseId, cancellationToken)) return Result.Success();

        var name = await _db.Warehouses.AsNoTracking()
            .Where(w => w.Id == warehouseId)
            .Select(w => w.NameAr)
            .FirstOrDefaultAsync(cancellationToken);

        return Result.Failure(new Error("scope.warehouse",
            $"مش مسموح لك بالشغل على مخزن «{(string.IsNullOrWhiteSpace(name) ? warehouseId.ToString() : name)}». " +
            "نطاقك محدد من مدير النظام"));
    }

    public async Task<Result> SaveAsync(int userId, IEnumerable<int>? warehouseIds,
        CancellationToken cancellationToken = default)
    {
        var ids = warehouseIds?.Distinct().ToList() ?? new List<int>();
        await _settings.SetAsync(KeyFor(userId), string.Join(",", ids), cancellationToken);
        return Result.Success();
    }
}

/// <summary>
/// إخفاء الأرقام الحساسة (بند ١٦): التكلفة والربح والرواتب بتتشال من الشاشة
/// للي مش عنده Role.CanViewCost، مش بتتخفي باللون.
/// </summary>
public sealed class CostVisibility
{
    private readonly ICurrentUser _currentUser;

    public CostVisibility(ICurrentUser currentUser) => _currentUser = currentUser;

    public bool CanSeeCost => _currentUser.CanViewCost;

    /// <summary>الرقم الحساس: null معناه «مش مسموح تعرضه» — الواجهة بتكتب «—».</summary>
    public decimal? Mask(decimal value) => CanSeeCost ? value : null;

    public decimal? Mask(decimal? value) => CanSeeCost ? value : null;

    public decimal MaskValue(decimal value) => CanSeeCost ? value : 0m;

    public string MaskText(decimal value, string format = "N2") =>
        CanSeeCost ? value.ToString(format) : "—";
}
