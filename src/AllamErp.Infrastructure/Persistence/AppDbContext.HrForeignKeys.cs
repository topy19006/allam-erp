using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>
/// الدفعة السادسة (٦ مفاتيح): الحضور وتاريخ الموظف وتقييمه وراتبه على الموظف،
/// ومحاولة إرسال ETA على مستند ETA، وتفضيلات لوحة الشاشة على المستخدم.
/// </summary>
public partial class AppDbContext
{
    private static void ConfigureHrForeignKeys(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Attendance>().HasOne<Employee>().WithMany()
            .HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<EmployeeEvaluation>().HasOne<Employee>().WithMany()
            .HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<EmployeeJobHistory>().HasOne<Employee>().WithMany()
            .HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<EmployeeSalaryChange>().HasOne<Employee>().WithMany()
            .HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<EtaSubmissionAttempt>().HasOne<EtaDocumentRecord>().WithMany()
            .HasForeignKey(x => x.EtaDocumentRecordId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<DashboardCardPreference>().HasOne<User>().WithMany()
            .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}
