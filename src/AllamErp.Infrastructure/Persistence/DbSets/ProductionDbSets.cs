using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>جداول Production — كل قسم بيضيف جدوله هنا من غير ما يلمس ملف تاني.</summary>
public partial class AppDbContext
{
    public DbSet<ProductionOrder> ProductionOrders => Set<ProductionOrder>();
    public DbSet<OrderCostLine> OrderCostLines => Set<OrderCostLine>();
    public DbSet<ProductionStage> ProductionStages => Set<ProductionStage>();
    public DbSet<OrderStageProgress> OrderStageProgress => Set<OrderStageProgress>();
    public DbSet<ProductionLog> ProductionLogs => Set<ProductionLog>();
    public DbSet<DeliveryNote> DeliveryNotes => Set<DeliveryNote>();
    public DbSet<WasteLog> WasteLogs => Set<WasteLog>();
}
