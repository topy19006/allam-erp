using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>
/// موديل قسم DTF: مفاتيح فريدة وفهارس على الاستعلامات اللي الشاشة بتعملها فعلًا
/// (أوامر مفتوحة بالمرحلة، خامات تحت الحد، شيتات الطابعة).
/// </summary>
public partial class AppDbContext
{
    private static void ConfigureDtfModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<DtfPrinter>().HasIndex(x => x.Code).IsUnique();
        modelBuilder.Entity<DtfConsumable>().HasIndex(x => x.Code).IsUnique();
        modelBuilder.Entity<DtfConsumable>().HasIndex(x => new { x.Kind, x.IsActive });
        modelBuilder.Entity<DtfConsumptionRate>().HasIndex(x => x.QualityMode).IsUnique();
        modelBuilder.Entity<DtfPressProfile>().HasIndex(x => x.Code).IsUnique();

        modelBuilder.Entity<DtfOrder>().HasIndex(x => x.OrderNumber).IsUnique();
        modelBuilder.Entity<DtfOrder>().HasIndex(x => new { x.Status, x.Stage });
        modelBuilder.Entity<DtfOrder>().HasIndex(x => new { x.CustomerId, x.CreatedAt });
        modelBuilder.Entity<DtfOrder>()
            .HasMany(x => x.Designs).WithOne(x => x.Order)
            .HasForeignKey(x => x.OrderId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<DtfOrder>()
            .HasMany(x => x.CostLines).WithOne(x => x.Order)
            .HasForeignKey(x => x.OrderId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<DtfOrder>()
            .HasMany(x => x.StageEvents).WithOne(x => x.Order)
            .HasForeignKey(x => x.OrderId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<DtfSheet>().HasIndex(x => x.SheetNumber).IsUnique();
        modelBuilder.Entity<DtfSheet>().HasIndex(x => new { x.Status, x.CreatedAt });
        modelBuilder.Entity<DtfSheet>()
            .HasMany(x => x.Logs).WithOne(x => x.Sheet)
            .HasForeignKey(x => x.SheetId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<DtfSheetLog>().HasIndex(x => new { x.SheetId, x.WorkDate });
        modelBuilder.Entity<DtfSheet>()
            .HasMany(x => x.Orders).WithOne(x => x.Sheet)
            .HasForeignKey(x => x.SheetId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<DtfSheetOrder>().HasIndex(x => new { x.SheetId, x.OrderId }).IsUnique();
        modelBuilder.Entity<DtfSheetOrder>().HasIndex(x => x.OrderId);

        modelBuilder.Entity<DtfMaintenanceLog>().HasIndex(x => new { x.PrinterId, x.MaintDate });

        modelBuilder.Entity<CustomerCustody>().HasIndex(x => new { x.CustomerId, x.CreatedAt });
    }
}
