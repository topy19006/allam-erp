using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>جداول Hr — كل قسم بيضيف جدوله هنا من غير ما يلمس ملف تاني.</summary>
public partial class AppDbContext
{
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<Shift> Shifts => Set<Shift>();
    public DbSet<Attendance> Attendance => Set<Attendance>();
    public DbSet<EmployeeStageRate> EmployeeStageRates => Set<EmployeeStageRate>();
    public DbSet<PayrollRun> PayrollRuns => Set<PayrollRun>();
    public DbSet<PayrollLine> PayrollLines => Set<PayrollLine>();
    public DbSet<Loan> Loans => Set<Loan>();
    public DbSet<LeaveRequest> LeaveRequests => Set<LeaveRequest>();
    public DbSet<StagePieceRate> StagePieceRates => Set<StagePieceRate>();
    public DbSet<EmployeeAdjustment> EmployeeAdjustments => Set<EmployeeAdjustment>();
    public DbSet<EmployeeDocument> EmployeeDocuments => Set<EmployeeDocument>();
    public DbSet<EmployeeJobHistory> EmployeeJobHistory => Set<EmployeeJobHistory>();
    public DbSet<AttendanceDevice> AttendanceDevices => Set<AttendanceDevice>();
    public DbSet<LeaveBalance> LeaveBalances => Set<LeaveBalance>();
    public DbSet<LoanInstallment> LoanInstallments => Set<LoanInstallment>();
    public DbSet<EmployeeAdjustmentRule> EmployeeAdjustmentRules => Set<EmployeeAdjustmentRule>();
    public DbSet<EmployeeContract> EmployeeContracts => Set<EmployeeContract>();
    public DbSet<EmployeeEvaluation> EmployeeEvaluations => Set<EmployeeEvaluation>();
    public DbSet<EmployeeSalaryChange> EmployeeSalaryChanges => Set<EmployeeSalaryChange>();
    public DbSet<PayrollTaxBracket> PayrollTaxBrackets => Set<PayrollTaxBracket>();
}
