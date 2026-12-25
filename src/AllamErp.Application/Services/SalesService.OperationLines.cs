using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>وصف بند الفاتورة من نوع تشغيل الأمر وقسمه — من غير تكرار النص في الشاشة.</summary>
public sealed partial class SalesService
{
    private static string LineKey(SalesLineRequest line) =>
        line.ProductionOrderId is int orderId ? $"o{orderId}" : line.PrintingJobId is int jobId ? $"j{jobId}" : "none";

    /// <summary>
    /// بيجيب وصف كل سطر مربوط بأمر تشغيل: نوع التشغيل (بيع/أجرة طباعة/أجرة تصنيع) + اسم القسم،
    /// من <see cref="OperationModes.InvoiceLineAr"/> و<see cref="Departments.TitleAr(string)"/>.
    /// </summary>
    private async Task<Dictionary<string, string>> OperationLineTitlesAsync(IReadOnlyList<SalesLineRequest> lines,
        CancellationToken cancellationToken)
    {
        var titles = new Dictionary<string, string>(StringComparer.Ordinal);

        var orderIds = lines.Where(l => l.ProductionOrderId is not null)
            .Select(l => l.ProductionOrderId!.Value).Distinct().ToList();
        if (orderIds.Count > 0)
        {
            var orders = await _db.ProductionOrders.AsNoTracking()
                .Where(o => orderIds.Contains(o.Id))
                .Select(o => new { o.Id, o.Mode, o.Department })
                .ToListAsync(cancellationToken);

            foreach (var order in orders)
                titles[$"o{order.Id}"] = OperationModes.InvoiceLineAr(order.Mode, Departments.TitleAr(order.Department));
        }

        var jobIds = lines.Where(l => l.PrintingJobId is not null)
            .Select(l => l.PrintingJobId!.Value).Distinct().ToList();
        if (jobIds.Count > 0)
        {
            var jobs = await _db.PrintingJobs.AsNoTracking()
                .Where(j => jobIds.Contains(j.Id))
                .Select(j => new { j.Id, j.Mode, j.Department })
                .ToListAsync(cancellationToken);

            foreach (var job in jobs)
                titles[$"j{job.Id}"] = OperationModes.InvoiceLineAr(job.Mode, Departments.TitleAr(job.Department));
        }

        return titles;
    }
}
