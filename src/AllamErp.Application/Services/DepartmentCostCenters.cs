using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// مركز التكلفة اللي بيتبع قسم المستند. القيود بتتسجل على مركز تكلفة القسم عشان أرباح الأقسام
/// تتجمّع من المحاسبة نفسها، وأي مصروف أو تكلفة مش مربوطة بقسم تبان كفرق في التسوية.
/// </summary>
public static class DepartmentCostCenters
{
    public static async Task<int?> ResolveAsync(IAppDbContext db, int? productionOrderId, int? printingJobId,
        int? dtfOrderId = null, CancellationToken cancellationToken = default)
    {
        string? department = null;

        if (productionOrderId is int orderId)
            department = await db.ProductionOrders.AsNoTracking()
                .Where(o => o.Id == orderId).Select(o => o.Department).FirstOrDefaultAsync(cancellationToken);

        if (string.IsNullOrWhiteSpace(department) && printingJobId is int jobId)
            department = await db.PrintingJobs.AsNoTracking()
                .Where(j => j.Id == jobId).Select(j => j.Department).FirstOrDefaultAsync(cancellationToken);

        if (string.IsNullOrWhiteSpace(department) && dtfOrderId is int dtfId)
            department = await db.DtfOrders.AsNoTracking()
                .Where(o => o.Id == dtfId).Select(o => o.Department).FirstOrDefaultAsync(cancellationToken);

        if (string.IsNullOrWhiteSpace(department)) return null;

        var normalized = Departments.Normalize(department);
        if (normalized == Departments.General) return null;

        return await db.CostCenters.AsNoTracking()
            .Where(c => c.Department == normalized && c.IsActive)
            .OrderBy(c => c.Id)
            .Select(c => (int?)c.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }
}
