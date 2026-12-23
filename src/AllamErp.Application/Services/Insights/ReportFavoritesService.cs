using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services.Insights;

public sealed record FavoriteReportRow(string ReportKey, string Title, int SortOrder);

/// <summary>
/// بند ١٧٠: «تقريري المفضل» لكل مستخدم — بيظهر فوق في فهرس التقارير، وكل تقرير ليه
/// تصدير PDF/إكسل/طباعة وفلتر فترة موحّد من ReportPageViewModel.
/// </summary>
public sealed class ReportFavoritesService
{
    private readonly IIntegrationDbContext _db;
    private readonly ICurrentUser _user;

    public ReportFavoritesService(IIntegrationDbContext db, ICurrentUser user)
    {
        _db = db;
        _user = user;
    }

    public async Task<IReadOnlyList<FavoriteReportRow>> ListAsync(CancellationToken cancellationToken = default)
    {
        var userId = _user.UserId ?? 0;
        var rows = await _db.FavoriteReports.Where(f => f.UserId == userId)
            .OrderBy(f => f.SortOrder).ToListAsync(cancellationToken);
        return rows.Select(r => new FavoriteReportRow(r.ReportKey, TitleFor(r.ReportKey), r.SortOrder)).ToList();
    }

    public async Task<bool> ToggleAsync(string reportKey, CancellationToken cancellationToken = default)
    {
        var userId = _user.UserId ?? 0;
        var existing = await _db.FavoriteReports
            .FirstOrDefaultAsync(f => f.UserId == userId && f.ReportKey == reportKey, cancellationToken);
        if (existing is not null)
        {
            _db.FavoriteReports.Remove(existing);
            await _db.SaveChangesAsync(cancellationToken);
            return false;
        }

        var next = await _db.FavoriteReports.Where(f => f.UserId == userId)
            .Select(f => (int?)f.SortOrder).MaxAsync(cancellationToken) ?? 0;
        _db.FavoriteReports.Add(new FavoriteReport
        {
            UserId = userId,
            ReportKey = reportKey,
            SortOrder = next + 1,
            CreatedAt = DateTime.UtcNow
        });
        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task ReorderAsync(IReadOnlyList<string> keys, CancellationToken cancellationToken = default)
    {
        var userId = _user.UserId ?? 0;
        var rows = await _db.FavoriteReports.Where(f => f.UserId == userId).ToListAsync(cancellationToken);
        for (var i = 0; i < keys.Count; i++)
        {
            var row = rows.FirstOrDefault(r => r.ReportKey == keys[i]);
            if (row is not null) row.SortOrder = i + 1;
        }

        await _db.SaveChangesAsync(cancellationToken);
    }

    public static string TitleFor(string key) => key switch
    {
        "owner" => "لوحة المالك",
        "cash" => "توقع الكاش ٣٠ يوم",
        "supplierAging" => "أعمار ديون الموردين",
        "orderCost" => "تكلفة القطعة الفعلية",
        "onTime" => "الالتزام بالتسليم",
        "materialUse" => "استهلاك الخامات",
        "plan" => "الخطط مقابل التنفيذ",
        "departments" => "أداء الأقسام",
        "topItems" => "الأصناف الأكثر ربحًا",
        "lostSales" => "فقد المبيعات",
        "purchaseUse" => "الشراء مقابل الاستهلاك",
        "management" => "التقرير الإداري الشهري",
        "yearOverYear" => "مقارنة سنة بسنة",
        "dailyOps" => "مؤشرات الورشة اليومية",
        _ => key
    };
}
