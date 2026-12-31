using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>جداول الحجز والوحدات وأسعار الموردين والجرد المجدول والتسويات والباركود.</summary>
public partial class AppDbContext
{
    public DbSet<StockReservation> StockReservations => Set<StockReservation>();
    public DbSet<ItemUnitConversion> ItemUnitConversions => Set<ItemUnitConversion>();
    public DbSet<SupplierItemPrice> SupplierItemPrices => Set<SupplierItemPrice>();
    public DbSet<SupplierItemLastPrice> SupplierItemLastPrices => Set<SupplierItemLastPrice>();
    public DbSet<StockCountSchedule> StockCountSchedules => Set<StockCountSchedule>();
    public DbSet<StockAdjustment> StockAdjustments => Set<StockAdjustment>();
    public DbSet<ItemBarcode> ItemBarcodes => Set<ItemBarcode>();
    public DbSet<SupplierBillLine> SupplierBillLines => Set<SupplierBillLine>();
    public DbSet<SupplierBillMatch> SupplierBillMatches => Set<SupplierBillMatch>();
}

/// <summary>جداول تخطيط الإنتاج والماكينات والمؤقتات والمكونات، وسجل الشبلونات والإجراءات التصحيحية.</summary>
public partial class AppDbContext
{
    public DbSet<Machine> Machines => Set<Machine>();
    public DbSet<StageCapacity> StageCapacities => Set<StageCapacity>();
    public DbSet<ProductionScheduleSlot> ProductionScheduleSlots => Set<ProductionScheduleSlot>();
    public DbSet<StageTimeEntry> StageTimeEntries => Set<StageTimeEntry>();
    public DbSet<OrderComponent> OrderComponents => Set<OrderComponent>();
    public DbSet<PrintingCorrectiveAction> PrintingCorrectiveActions => Set<PrintingCorrectiveAction>();
    public DbSet<SilkScreenRegistry> SilkScreenRegistries => Set<SilkScreenRegistry>();
    public DbSet<SilkConsumptionAverage> SilkConsumptionAverages => Set<SilkConsumptionAverage>();
}
