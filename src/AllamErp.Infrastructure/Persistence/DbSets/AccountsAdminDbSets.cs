using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>
/// جداول قسم الحسابات الإضافية والمستخدمين والإعدادات والأدوات.
/// ملف partial خاص بالقسم ده، فمفيش تعديل على ملفات الأقسام التانية.
/// </summary>
public partial class AppDbContext
{
    public DbSet<RecurringExpense> RecurringExpenses => Set<RecurringExpense>();
    public DbSet<DepreciationEntry> DepreciationEntries => Set<DepreciationEntry>();

    public DbSet<PasswordHistory> PasswordHistories => Set<PasswordHistory>();
    public DbSet<LoginAttempt> LoginAttempts => Set<LoginAttempt>();
    public DbSet<ApprovalRequest> ApprovalRequests => Set<ApprovalRequest>();
    public DbSet<DocumentNumberRule> DocumentNumberRules => Set<DocumentNumberRule>();
    public DbSet<PrintTemplate> PrintTemplates => Set<PrintTemplate>();
    public DbSet<PaymentMethod> PaymentMethods => Set<PaymentMethod>();
    public DbSet<TaxRate> TaxRates => Set<TaxRate>();
    public DbSet<PartyTaxProfile> PartyTaxProfiles => Set<PartyTaxProfile>();
    public DbSet<AppErrorLog> AppErrorLogs => Set<AppErrorLog>();
    public DbSet<ImportBatch> ImportBatches => Set<ImportBatch>();
}
