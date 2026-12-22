using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>جداول Printing — كل قسم بيضيف جدوله هنا من غير ما يلمس ملف تاني.</summary>
public partial class AppDbContext
{
    public DbSet<PrintingJob> PrintingJobs => Set<PrintingJob>();
    public DbSet<PrintingCostLine> PrintingCostLines => Set<PrintingCostLine>();
    public DbSet<PrintingStageLog> PrintingStageLogs => Set<PrintingStageLog>();
    public DbSet<PrintingOrderPayment> PrintingOrderPayments => Set<PrintingOrderPayment>();
    public DbSet<PrintingQualityIssue> PrintingQualityIssues => Set<PrintingQualityIssue>();
    public DbSet<PrintingJobColor> PrintingJobColors => Set<PrintingJobColor>();
    public DbSet<PrintingJobSize> PrintingJobSizes => Set<PrintingJobSize>();
    public DbSet<PrintingFabricColor> PrintingFabricColors => Set<PrintingFabricColor>();
    public DbSet<PrintingFabricColorLine> PrintingFabricColorLines => Set<PrintingFabricColorLine>();
    public DbSet<PrintingMaterialIssue> PrintingMaterialIssues => Set<PrintingMaterialIssue>();
    public DbSet<PrintingMaterialIssueLine> PrintingMaterialIssueLines => Set<PrintingMaterialIssueLine>();
    public DbSet<PrintingSettlement> PrintingSettlements => Set<PrintingSettlement>();
}
