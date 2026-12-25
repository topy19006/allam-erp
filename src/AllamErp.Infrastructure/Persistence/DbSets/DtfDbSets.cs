using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>جداول قسم DTF — ملف مستقل، مش بيلمس أي جدول تاني.</summary>
public partial class AppDbContext
{
    public DbSet<DtfPrinter> DtfPrinters => Set<DtfPrinter>();
    public DbSet<DtfConsumable> DtfConsumables => Set<DtfConsumable>();
    public DbSet<DtfConsumptionRate> DtfConsumptionRates => Set<DtfConsumptionRate>();
    public DbSet<DtfPressProfile> DtfPressProfiles => Set<DtfPressProfile>();
    public DbSet<DtfOrder> DtfOrders => Set<DtfOrder>();
    public DbSet<DtfOrderDesign> DtfOrderDesigns => Set<DtfOrderDesign>();
    public DbSet<DtfOrderCostLine> DtfOrderCostLines => Set<DtfOrderCostLine>();
    public DbSet<DtfStageEvent> DtfStageEvents => Set<DtfStageEvent>();
    public DbSet<DtfSheet> DtfSheets => Set<DtfSheet>();
    public DbSet<DtfSheetLog> DtfSheetLogs => Set<DtfSheetLog>();
    public DbSet<DtfSheetOrder> DtfSheetOrders => Set<DtfSheetOrder>();
    public DbSet<DtfMaintenanceLog> DtfMaintenanceLogs => Set<DtfMaintenanceLog>();
}
