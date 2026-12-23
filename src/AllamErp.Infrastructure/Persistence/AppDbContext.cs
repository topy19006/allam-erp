using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

public partial class AppDbContext : DbContext, IAppDbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction> BeginTransactionAsync(
        CancellationToken cancellationToken = default) => Database.BeginTransactionAsync(cancellationToken);

    /// <summary>بند ٥٨: عدد محاولات إعادة الحفظ لو القاعدة كانت مقفولة مؤقتًا.</summary>
    private const int LockRetries = 5;

    public override int SaveChanges()
    {
        RefreshRowVersions();
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return base.SaveChanges();
            }
            catch (DbUpdateConcurrencyException ex)
            {
                throw ConcurrencyConflictException.For(FirstAffectedEntity(ex));
            }
            catch (DbUpdateException ex) when (IsTransientLock(ex) && attempt < LockRetries)
            {
                Thread.Sleep(Backoff(attempt));
                RefreshRowVersions();
            }
        }
    }

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        RefreshRowVersions();
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await base.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException ex)
            {
                throw ConcurrencyConflictException.For(FirstAffectedEntity(ex));
            }
            catch (DbUpdateException ex) when (IsTransientLock(ex) && attempt < LockRetries)
            {
                await Task.Delay(Backoff(attempt), cancellationToken);
                RefreshRowVersions();
            }
        }
    }

    /// <summary>
    /// بند ٥٨: «database is locked» مش خطأ مستخدم — بنستنى شوية ونعيد المحاولة
    /// قبل ما نعرض رسالة فشل. الكود ٥ مقفول و٦ القفل على الجدول.
    /// </summary>
    private static bool IsTransientLock(DbUpdateException ex)
    {
        for (Exception? inner = ex; inner is not null; inner = inner.InnerException)
        {
            if (inner is Microsoft.Data.Sqlite.SqliteException sqlite && sqlite.SqliteErrorCode is 5 or 6)
                return true;
        }

        return false;
    }

    private static TimeSpan Backoff(int attempt) => TimeSpan.FromMilliseconds(120 * attempt * attempt);

    private static string? FirstAffectedEntity(DbUpdateConcurrencyException ex) =>
        ex.Entries.Count == 0 ? null : ex.Entries[0].Metadata.ClrType.Name;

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

    /// <summary>
    /// بند ٦٥: فهرس فريد جزئي — الكود الفريد بيتحرر لما السجل يتحذف ناعم،
    /// فمش بنمنع إنشاء صنف/عميل جديد بنفس الكود القديم.
    /// </summary>
    private string SoftDeleteIndexFilter => Database.IsSqlite() ? "\"IsDeleted\" = 0" : "[IsDeleted] = 0";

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
        modelBuilder.Entity<Customer>().HasIndex(x => x.Code).IsUnique().HasFilter(SoftDeleteIndexFilter);
        modelBuilder.Entity<Supplier>().HasIndex(x => x.Code).IsUnique().HasFilter(SoftDeleteIndexFilter);
        modelBuilder.Entity<Item>().HasIndex(x => x.Sku).IsUnique().HasFilter(SoftDeleteIndexFilter);
        modelBuilder.Entity<Warehouse>().HasIndex(x => x.Code).IsUnique().HasFilter(SoftDeleteIndexFilter);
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
        modelBuilder.Entity<Employee>().HasIndex(x => x.Code).IsUnique().HasFilter(SoftDeleteIndexFilter);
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
