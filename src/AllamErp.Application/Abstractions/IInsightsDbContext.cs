using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Abstractions;

/// <summary>
/// جداول الرئيسية والتقارير (الأهداف، تعليم التنبيهات، تخصيص الكروت، التقارير المجدولة وسجل التشغيل).
/// بتتضاف في partial لوحده عشان مفيش حاجة مشتركة تتعدل لما قسم جديد يضيف جداوله.
/// </summary>
public interface IInsightsDbContext : IAppDbContext
{
    DbSet<MonthlyGoal> MonthlyGoals { get; }
    DbSet<AlertAcknowledgement> AlertAcknowledgements { get; }
    DbSet<DashboardCardPreference> DashboardCardPreferences { get; }
    DbSet<ScheduledReport> ScheduledReports { get; }
    DbSet<ReportRun> ReportRuns { get; }
    DbSet<MonthlyCustomerBalanceSummary> MonthlyCustomerBalanceSummaries { get; }
}
