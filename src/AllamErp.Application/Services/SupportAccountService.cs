using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>حساب الدعم المؤقت (بند ١٨٢): قراءة فقط، بينتهي لوحده، وكل استخدامه مسجل.</summary>
public sealed record SupportAccount(string UserName, string FullName, DateTime CreatedAt, DateTime ExpiresAt, bool IsActive);

/// <summary>
/// حساب دعم للصيانة عن بعد: صلاحية عرض فقط، عمره محدود (افتراضي ٧ أيام)،
/// بيتقفل أوتوماتيك، وكل دخول بيتسجل — بدل ما حد ياخد كلمة مرور المدير.
/// </summary>
public sealed class SupportAccountService
{
    public const string RoleName = "Support";
    public const string UserNameKey = "Support.UserName";
    public const string ExpiresKey = "Support.ExpiresAt";

    private static readonly string[] ReadOnlyModules =
    {
        Modules.Dashboard, Modules.Parties, Modules.Items, Modules.Stock, Modules.Purchases,
        Modules.Production, Modules.ProductionLog, Modules.Printing, Modules.Sales,
        Modules.Employees, Modules.Payroll, Modules.Accounting, Modules.Reports
    };

    private readonly IAppDbContext _db;
    private readonly IPasswordHasher _hasher;
    private readonly IClock _clock;
    private readonly IAuditWriter _audit;
    private readonly SettingsService _settings;

    public SupportAccountService(IAppDbContext db, IPasswordHasher hasher, IClock clock, IAuditWriter audit,
        SettingsService settings)
    {
        _db = db;
        _hasher = hasher;
        _clock = clock;
        _audit = audit;
        _settings = settings;
    }

    /// <summary>بيفتح حساب دعم بكلمة مرور مؤقتة — كلمة المرور بتتعرض مرة واحدة للي فتحه.</summary>
    public async Task<Result<(SupportAccount Account, string Password)>> OpenAsync(int days = 7,
        string? userName = null, CancellationToken cancellationToken = default)
    {
        if (days is < 1 or > 30)
            return Result.Failure<(SupportAccount, string)>(new Error("support.days", "مدة حساب الدعم بين يوم و٣٠ يوم"));

        var role = await EnsureRoleAsync(cancellationToken);
        var name = string.IsNullOrWhiteSpace(userName) ? $"support{_clock.Today:MMdd}" : userName.Trim();

        if (await _db.Users.AnyAsync(u => u.UserName == name && u.IsActive, cancellationToken))
            return Result.Failure<(SupportAccount, string)>(new Error("support.exists", "اسم المستخدم مستخدم بالفعل"));

        var password = "Sup@" + Guid.NewGuid().ToString("N")[..10];
        var expires = _clock.UtcNow.AddDays(days);
        var user = new User
        {
            UserName = name,
            FullName = "دعم فني (مؤقت)",
            RoleId = role.Id,
            PasswordHash = _hasher.Hash(password),
            MustChangePassword = false,
            IsActive = true,
            CreatedAt = _clock.UtcNow
        };

        _db.Users.Add(user);
        await _db.SaveChangesAsync(cancellationToken);

        await _settings.SetAsync(UserNameKey, name, cancellationToken);
        await _settings.SetAsync(ExpiresKey, expires.ToString("O"), cancellationToken);
        await _audit.WriteAsync("support.open", nameof(User), name, reason: $"حساب دعم لمدة {days} يوم",
            cancellationToken: cancellationToken);

        return Result.Success((new SupportAccount(name, user.FullName, _clock.UtcNow, expires, true), password));
    }

    /// <summary>بيتقفل كل حساب دعم عدّى ميعاده — بيتنادى عند الإقلاع وفي المهمة اليومية.</summary>
    public async Task<int> ExpireDueAsync(CancellationToken cancellationToken = default)
    {
        var raw = await _settings.GetAsync(ExpiresKey, cancellationToken);
        if (!DateTime.TryParse(raw, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.RoundtripKind, out var expires)) return 0;
        if (expires > _clock.UtcNow) return 0;

        var name = await _settings.GetAsync(UserNameKey, cancellationToken);
        if (string.IsNullOrWhiteSpace(name)) return 0;

        var user = await _db.Users.FirstOrDefaultAsync(u => u.UserName == name && u.IsActive, cancellationToken);
        if (user is null) return 0;

        user.IsActive = false;
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("support.expire", nameof(User), name, reason: "انتهت مدة حساب الدعم",
            cancellationToken: cancellationToken);
        return 1;
    }

    public async Task<SupportAccount?> CurrentAsync(CancellationToken cancellationToken = default)
    {
        var name = await _settings.GetAsync(UserNameKey, cancellationToken);
        if (string.IsNullOrWhiteSpace(name)) return null;

        var raw = await _settings.GetAsync(ExpiresKey, cancellationToken);
        DateTime.TryParse(raw, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.RoundtripKind, out var expires);

        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.UserName == name, cancellationToken);
        if (user is null) return null;
        return new SupportAccount(user.UserName, user.FullName, user.CreatedAt, expires, user.IsActive);
    }

    /// <summary>سجل استخدام حساب الدعم من سجل النشاط.</summary>
    public async Task<IReadOnlyList<string>> UsageAsync(int take = 50, CancellationToken cancellationToken = default)
    {
        var name = await _settings.GetAsync(UserNameKey, cancellationToken);
        if (string.IsNullOrWhiteSpace(name)) return Array.Empty<string>();

        var userId = await _db.Users.AsNoTracking().Where(u => u.UserName == name)
            .Select(u => (int?)u.Id).FirstOrDefaultAsync(cancellationToken);

        return await _db.AuditLogs.AsNoTracking()
            .Where(l => l.UserId == userId || l.Action.StartsWith("support."))
            .OrderByDescending(l => l.At)
            .Take(take)
            .Select(l => $"{l.At:yyyy-MM-dd HH:mm} · {l.Action} · {l.EntityName}")
            .ToListAsync(cancellationToken);
    }

    private async Task<Role> EnsureRoleAsync(CancellationToken cancellationToken)
    {
        var role = await _db.Roles.FirstOrDefaultAsync(r => r.Name == RoleName, cancellationToken);
        if (role is not null) return role;

        role = new Role { Name = RoleName, NameAr = "دعم فني (قراءة فقط)", CanViewCost = false };
        _db.Roles.Add(role);
        await _db.SaveChangesAsync(cancellationToken);

        foreach (var module in ReadOnlyModules)
        {
            _db.RolePermissions.Add(new RolePermission
            {
                RoleId = role.Id, ModuleKey = module,
                CanView = true, CanCreate = false, CanEdit = false, CanDelete = false
            });
        }

        await _db.SaveChangesAsync(cancellationToken);
        return role;
    }
}
