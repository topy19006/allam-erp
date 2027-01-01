using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>
/// الدفعة الخامسة (صغيرة، ٦ مفاتيح): الملخصات الشهرية على الصنف والمخزن والعميل،
/// ومستندات الموظف ورصيد إجازاته، وسجل صيانة طابعة DTF.
/// الملخصات بتتكتب من حركة المخزن والفواتير — والحركة والفواتير نفسها بقى عليها قيد،
/// فالمفاتيح دي بتقفل الطرف التاني من نفس السلسلة.
/// </summary>
public partial class AppDbContext
{
    private static void ConfigureSummaryForeignKeys(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<MonthlyItemFlowSummary>().HasOne<Item>().WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<MonthlyItemFlowSummary>().HasOne<Warehouse>().WithMany()
            .HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<MonthlyCustomerBalanceSummary>().HasOne<Customer>().WithMany()
            .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<EmployeeDocument>().HasOne<Employee>().WithMany()
            .HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<LeaveBalance>().HasOne<Employee>().WithMany()
            .HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<DtfMaintenanceLog>().HasOne<DtfPrinter>().WithMany()
            .HasForeignKey(x => x.PrinterId).OnDelete(DeleteBehavior.Restrict);
    }
}
