using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// أرقام قسم السبليميشن لتقرير أرباح الأقسام: إيراد ومواد وعمالة وهالك ومصاريف مباشرة،
/// وساعات التشغيل من <see cref="SublimationStageLog.MinutesWorked"/> عشان القسم يدخل في
/// توزيع التكلفة المشتركة بأساس الساعات زي باقي الأقسام.
/// </summary>
public sealed class SublimationLedgerSource : IDepartmentLedgerSource
{
    private readonly IAppDbContext _db;

    public SublimationLedgerSource(IAppDbContext db) => _db = db;

    public async Task<IReadOnlyList<DepartmentLedger>> ReadAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var orders = await _db.SublimationOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && o.Status != SublimationStatus.Cancelled
                        && o.OrderDate >= fromDate && o.OrderDate <= toDate)
            .Select(o => new { o.Id, o.Revenue, o.MaterialsCost, o.LabourCost, o.ExpensesCost, o.WasteCost })
            .ToListAsync(cancellationToken);

        if (orders.Count == 0)
            return new[] { new DepartmentLedger(Departments.Sub, 0m, 0m, 0m, 0m, 0m, 0m) };

        var orderIds = orders.Select(o => o.Id).ToList();
        var minutes = await _db.SublimationStageLogs.AsNoTracking()
            .Where(l => orderIds.Contains(l.OrderId))
            .SumAsync(l => (decimal?)l.MinutesWorked, cancellationToken) ?? 0m;

        return new[]
        {
            new DepartmentLedger(
                Departments.Sub,
                RoundingPolicy.Money(orders.Sum(o => o.Revenue)),
                RoundingPolicy.Money(orders.Sum(o => o.MaterialsCost)),
                RoundingPolicy.Money(orders.Sum(o => o.LabourCost)),
                RoundingPolicy.Money(orders.Sum(o => o.WasteCost)),
                RoundingPolicy.Money(orders.Sum(o => o.ExpensesCost)),
                minutes)
        };
    }
}
