using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>جداول Accounting — كل قسم بيضيف جدوله هنا من غير ما يلمس ملف تاني.</summary>
public partial class AppDbContext
{
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<AccountMapping> AccountMappings => Set<AccountMapping>();
    public DbSet<CostCenter> CostCenters => Set<CostCenter>();
    public DbSet<JournalEntry> JournalEntries => Set<JournalEntry>();
    public DbSet<JournalLine> JournalLines => Set<JournalLine>();
    public DbSet<CashBox> CashBoxes => Set<CashBox>();
    public DbSet<Voucher> Vouchers => Set<Voucher>();
    public DbSet<VoucherAllocation> VoucherAllocations => Set<VoucherAllocation>();
    public DbSet<Cheque> Cheques => Set<Cheque>();
    public DbSet<SupplierBill> SupplierBills => Set<SupplierBill>();
    public DbSet<FixedAsset> FixedAssets => Set<FixedAsset>();
    public DbSet<BankReconciliation> BankReconciliations => Set<BankReconciliation>();
    public DbSet<BankStatementLine> BankStatementLines => Set<BankStatementLine>();
    public DbSet<Expense> Expenses => Set<Expense>();
    public DbSet<ExpensePayment> ExpensePayments => Set<ExpensePayment>();
}
