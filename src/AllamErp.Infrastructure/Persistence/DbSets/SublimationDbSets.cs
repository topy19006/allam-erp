using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>جداول قسم السبليميشن — كل قسم بيضيف جدوله هنا من غير ما يلمس ملف تاني.</summary>
public partial class AppDbContext
{
    public DbSet<SublimationOrder> SublimationOrders => Set<SublimationOrder>();
    public DbSet<SublimationCostLine> SublimationCostLines => Set<SublimationCostLine>();
    public DbSet<SublimationStageLog> SublimationStageLogs => Set<SublimationStageLog>();
    public DbSet<SublimationRoll> SublimationRolls => Set<SublimationRoll>();
}
