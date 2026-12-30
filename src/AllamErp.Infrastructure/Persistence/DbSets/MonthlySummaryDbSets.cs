using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>جداول الملخصات الشهرية (التقارير التجميعية).</summary>
public partial class AppDbContext
{
    public DbSet<MonthlyDepartmentSummary> MonthlyDepartmentSummaries => Set<MonthlyDepartmentSummary>();
    public DbSet<MonthlyItemFlowSummary> MonthlyItemFlowSummaries => Set<MonthlyItemFlowSummary>();
    public DbSet<MonthlyCustomerBalanceSummary> MonthlyCustomerBalanceSummaries => Set<MonthlyCustomerBalanceSummary>();
}
