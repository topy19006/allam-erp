using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>
/// الدفعة الثامنة (٦ مفاتيح): أسعار المراحل للعامل والمرحلة نفسها — سعر القطعة، وسعر الموظف
/// على المرحلة، ومعدل الموظف على المرحلة، وسعة المرحلة، وخانة جدول المراحل، ووقت المرحلة.
/// </summary>
public partial class AppDbContext
{
    private static void ConfigureStageForeignKeys(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<StagePieceRate>().HasOne<Employee>().WithMany()
            .HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<StagePieceRate>().HasOne<ProductionStage>().WithMany()
            .HasForeignKey(x => x.StageId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<EmployeeStageRate>().HasOne<ProductionStage>().WithMany()
            .HasForeignKey(x => x.StageId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<StageCapacity>().HasOne<ProductionStage>().WithMany()
            .HasForeignKey(x => x.StageId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<ProductionScheduleSlot>().HasOne<ProductionStage>().WithMany()
            .HasForeignKey(x => x.StageId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<StageTimeEntry>().HasOne<ProductionStage>().WithMany()
            .HasForeignKey(x => x.StageId).OnDelete(DeleteBehavior.Restrict);
    }
}
