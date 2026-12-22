using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>جداول الرئيسية والتقارير — partial لوحده، مش بيلمس أي ملف مشترك.</summary>
public partial class AppDbContext : IInsightsDbContext
{
    public DbSet<MonthlyGoal> MonthlyGoals => Set<MonthlyGoal>();
    public DbSet<AlertAcknowledgement> AlertAcknowledgements => Set<AlertAcknowledgement>();
    public DbSet<DashboardCardPreference> DashboardCardPreferences => Set<DashboardCardPreference>();
    public DbSet<ScheduledReport> ScheduledReports => Set<ScheduledReport>();
    public DbSet<ReportRun> ReportRuns => Set<ReportRun>();
}
