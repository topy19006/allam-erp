using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

public class AppDbContext : DbContext, IAppDbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<Role> Roles => Set<Role>();
    public DbSet<User> Users => Set<User>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<AppSetting> AppSettings => Set<AppSetting>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<DocSequence> DocSequences => Set<DocSequence>();
    public DbSet<BackupLog> BackupLogs => Set<BackupLog>();
    public DbSet<FiscalYear> FiscalYears => Set<FiscalYear>();
    public DbSet<FiscalPeriod> FiscalPeriods => Set<FiscalPeriod>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<PartyContact> PartyContacts => Set<PartyContact>();
    public DbSet<ItemCategory> ItemCategories => Set<ItemCategory>();
    public DbSet<Item> Items => Set<Item>();
    public DbSet<Warehouse> Warehouses => Set<Warehouse>();
    public DbSet<StockBalance> StockBalances => Set<StockBalance>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<CostLayer> CostLayers => Set<CostLayer>();
    public DbSet<PurchaseOrder> PurchaseOrders => Set<PurchaseOrder>();
    public DbSet<PurchaseOrderLine> PurchaseOrderLines => Set<PurchaseOrderLine>();
    public DbSet<GoodsReceipt> GoodsReceipts => Set<GoodsReceipt>();
    public DbSet<GoodsReceiptLine> GoodsReceiptLines => Set<GoodsReceiptLine>();
    public DbSet<SupplierReturn> SupplierReturns => Set<SupplierReturn>();
    public DbSet<StockCount> StockCounts => Set<StockCount>();
    public DbSet<StockCountLine> StockCountLines => Set<StockCountLine>();
    public DbSet<ProductionOrder> ProductionOrders => Set<ProductionOrder>();
    public DbSet<OrderCostLine> OrderCostLines => Set<OrderCostLine>();
    public DbSet<ProductionStage> ProductionStages => Set<ProductionStage>();
    public DbSet<OrderStageProgress> OrderStageProgress => Set<OrderStageProgress>();
    public DbSet<ProductionLog> ProductionLogs => Set<ProductionLog>();
    public DbSet<MaterialIssue> MaterialIssues => Set<MaterialIssue>();
    public DbSet<MaterialIssueLine> MaterialIssueLines => Set<MaterialIssueLine>();
    public DbSet<DeliveryNote> DeliveryNotes => Set<DeliveryNote>();
    public DbSet<WasteLog> WasteLogs => Set<WasteLog>();
    public DbSet<PrintingJob> PrintingJobs => Set<PrintingJob>();
    public DbSet<PrintingCostLine> PrintingCostLines => Set<PrintingCostLine>();
    public DbSet<PrintingStageLog> PrintingStageLogs => Set<PrintingStageLog>();
    public DbSet<PrintingQualityIssue> PrintingQualityIssues => Set<PrintingQualityIssue>();
    public DbSet<PrintingJobColor> PrintingJobColors => Set<PrintingJobColor>();
    public DbSet<PrintingJobSize> PrintingJobSizes => Set<PrintingJobSize>();
    public DbSet<PrintingJobFabricColor> PrintingJobFabricColors => Set<PrintingJobFabricColor>();
    public DbSet<PrintingJobPosition> PrintingJobPositions => Set<PrintingJobPosition>();
    public DbSet<Quote> Quotes => Set<Quote>();
    public DbSet<QuoteLine> QuoteLines => Set<QuoteLine>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<InvoiceLine> InvoiceLines => Set<InvoiceLine>();
    public DbSet<InvoicePayment> InvoicePayments => Set<InvoicePayment>();
    public DbSet<CreditNote> CreditNotes => Set<CreditNote>();
    public DbSet<CreditNoteLine> CreditNoteLines => Set<CreditNoteLine>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<Shift> Shifts => Set<Shift>();
    public DbSet<Attendance> Attendance => Set<Attendance>();
    public DbSet<EmployeeStageRate> EmployeeStageRates => Set<EmployeeStageRate>();
    public DbSet<PayrollRun> PayrollRuns => Set<PayrollRun>();
    public DbSet<PayrollLine> PayrollLines => Set<PayrollLine>();
    public DbSet<Loan> Loans => Set<Loan>();
    public DbSet<LeaveRequest> LeaveRequests => Set<LeaveRequest>();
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
    public DbSet<LicenseRecord> Licenses => Set<LicenseRecord>();

    public Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction> BeginTransactionAsync(
        CancellationToken cancellationToken = default) => Database.BeginTransactionAsync(cancellationToken);

    public override int SaveChanges()
    {
        RefreshRowVersions();
        return base.SaveChanges();
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        RefreshRowVersions();
        return base.SaveChangesAsync(cancellationToken);
    }

    /// <summary>SQLite has no rowversion column, so the token is regenerated on every save.</summary>
    private void RefreshRowVersions()
    {
        if (!Database.IsSqlite()) return;

        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified)) continue;
            var property = entry.Metadata.FindProperty("RowVersion");
            if (property is null || property.ClrType != typeof(byte[])) continue;
            entry.Property("RowVersion").CurrentValue = Guid.NewGuid().ToByteArray();
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConventions(Database.IsSqlite());

        // Composite and unique keys required by the ERD.
        modelBuilder.Entity<Role>().HasIndex(x => x.Name).IsUnique();
        modelBuilder.Entity<User>().HasIndex(x => x.UserName).IsUnique();
        modelBuilder.Entity<RolePermission>().HasIndex(x => new { x.RoleId, x.ModuleKey }).IsUnique();
        modelBuilder.Entity<DocSequence>().HasKey(x => new { x.DocType, x.Year });
        modelBuilder.Entity<AppSetting>().HasKey(x => x.Key);
        modelBuilder.Entity<FiscalYear>().HasIndex(x => x.YearCode).IsUnique();
        modelBuilder.Entity<FiscalPeriod>().HasIndex(x => new { x.FiscalYearId, x.PeriodNo }).IsUnique();
        modelBuilder.Entity<Customer>().HasIndex(x => x.Code).IsUnique();
        modelBuilder.Entity<Supplier>().HasIndex(x => x.Code).IsUnique();
        modelBuilder.Entity<Item>().HasIndex(x => x.Sku).IsUnique();
        modelBuilder.Entity<Warehouse>().HasIndex(x => x.Code).IsUnique();
        modelBuilder.Entity<StockBalance>().HasIndex(x => new { x.ItemId, x.WarehouseId }).IsUnique();
        modelBuilder.Entity<PurchaseOrder>().HasIndex(x => x.PoNumber).IsUnique();
        modelBuilder.Entity<GoodsReceipt>().HasIndex(x => x.ReceiptNumber).IsUnique();
        modelBuilder.Entity<SupplierReturn>().HasIndex(x => x.ReturnNumber).IsUnique();
        modelBuilder.Entity<StockCount>().HasIndex(x => x.SessionNumber).IsUnique();
        modelBuilder.Entity<ProductionOrder>().HasIndex(x => x.OrderNumber).IsUnique();
        modelBuilder.Entity<OrderStageProgress>().HasIndex(x => new { x.ProductionOrderId, x.StageId }).IsUnique();
        modelBuilder.Entity<MaterialIssue>().HasIndex(x => x.IssueNumber).IsUnique();
        modelBuilder.Entity<DeliveryNote>().HasIndex(x => x.DeliveryNumber).IsUnique();
        modelBuilder.Entity<PrintingJob>().HasIndex(x => x.JobNumber).IsUnique();
        modelBuilder.Entity<Quote>().HasIndex(x => x.QuoteNumber).IsUnique();
        modelBuilder.Entity<Invoice>().HasIndex(x => x.InvoiceNumber).IsUnique();
        modelBuilder.Entity<CreditNote>().HasIndex(x => x.NoteNumber).IsUnique();
        modelBuilder.Entity<Employee>().HasIndex(x => x.Code).IsUnique();
        modelBuilder.Entity<Attendance>().HasIndex(x => new { x.EmployeeId, x.WorkDate }).IsUnique();
        modelBuilder.Entity<EmployeeStageRate>().HasIndex(x => new { x.EmployeeId, x.StageId }).IsUnique();
        modelBuilder.Entity<PayrollRun>().HasIndex(x => x.Month).IsUnique();
        modelBuilder.Entity<PayrollLine>().HasIndex(x => new { x.PayrollRunId, x.EmployeeId }).IsUnique();
        modelBuilder.Entity<Account>().HasIndex(x => x.Code).IsUnique();
        modelBuilder.Entity<AccountMapping>().HasIndex(x => x.MappingKey).IsUnique();
        modelBuilder.Entity<CostCenter>().HasIndex(x => x.Code).IsUnique();
        modelBuilder.Entity<JournalEntry>().HasIndex(x => x.EntryNumber).IsUnique();
        modelBuilder.Entity<JournalLine>().HasIndex(x => new { x.JournalEntryId, x.AccountId, x.CostCenterId }).IsUnique();
        modelBuilder.Entity<CashBox>().HasIndex(x => x.Code).IsUnique();
        modelBuilder.Entity<Voucher>().HasIndex(x => x.VoucherNumber).IsUnique();
        modelBuilder.Entity<SupplierBill>().HasIndex(x => x.BillNumber).IsUnique();
        modelBuilder.Entity<FixedAsset>().HasIndex(x => x.AssetCode).IsUnique();
        modelBuilder.Entity<LicenseRecord>().HasIndex(x => x.LicenseKey).IsUnique();

        // ERD section 7: constraints enforced by the database itself.
        // SQLite stores decimals as TEXT, so numeric comparisons need an explicit CAST there.
        var d = Database.IsSqlite() ? "CAST({0} AS REAL)" : "{0}";
        string C(string column) => string.Format(d, column);

        modelBuilder.Entity<JournalLine>().ToTable(t => t.HasCheckConstraint(
            "CK_JournalLines_DebitCredit",
            $"{C("[Debit]")} >= 0 AND {C("[Credit]")} >= 0 AND (({C("[Debit]")} > 0 AND {C("[Credit]")} = 0) OR ({C("[Credit]")} > 0 AND {C("[Debit]")} = 0))"));
        modelBuilder.Entity<Invoice>().ToTable(t => t.HasCheckConstraint(
            "CK_Invoices_Total",
            $"{C("[Total]")} = {C("[Subtotal]")} + {C("[AdditionAmount]")} + {C("[VatAmount]")}"));
        modelBuilder.Entity<StockMovement>().ToTable(t => t.HasCheckConstraint("CK_StockMovements_Qty", $"{C("[Qty]")} <> 0"));
        modelBuilder.Entity<CostLayer>().ToTable(t => t.HasCheckConstraint("CK_CostLayers_QtyRemaining", $"{C("[QtyRemaining]")} >= 0"));

        // Reporting indexes from the ERD.
        modelBuilder.Entity<JournalEntry>().HasIndex(x => x.EntryDate);
        modelBuilder.Entity<JournalEntry>().HasIndex(x => new { x.ReferenceType, x.ReferenceId });
        modelBuilder.Entity<Invoice>().HasIndex(x => new { x.CustomerId, x.InvoiceDate });
        modelBuilder.Entity<StockMovement>().HasIndex(x => new { x.ItemId, x.CreatedAt });
        modelBuilder.Entity<ProductionOrder>().HasIndex(x => new { x.Status, x.DueDate });
        modelBuilder.Entity<ProductionLog>().HasIndex(x => new { x.ProductionOrderId, x.WorkDate });
        modelBuilder.Entity<Expense>().HasIndex(x => x.ExpenseDate);
        modelBuilder.Entity<BankStatementLine>().HasIndex(x => new { x.ReconciliationId, x.IsCleared });
    }
}
