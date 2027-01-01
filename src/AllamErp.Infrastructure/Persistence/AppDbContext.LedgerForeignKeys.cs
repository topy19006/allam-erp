using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>
/// الدفعة التالتة: المستند المالي مربوط بالقيد اللي رحّله، وأوامر الإنتاج والطباعة وDTF
/// والسبليميشن مربوطة بالعميل وأمر الإنتاج، وحركة المخزن والصرف والتسوية مربوطة بأمر الإنتاج
/// أو بالجرد، والجرد والمخزن المسؤول عنه مربوط بالمخزن. الحذف Restrict زي قاعدة المشروع.
/// </summary>
public partial class AppDbContext
{
    private static void ConfigureLedgerForeignKeys(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Cheque>().HasOne<JournalEntry>().WithMany()
            .HasForeignKey(x => x.JournalEntryId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<CashCount>().HasOne<JournalEntry>().WithMany()
            .HasForeignKey(x => x.JournalEntryId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Expense>().HasOne<JournalEntry>().WithMany()
            .HasForeignKey(x => x.JournalEntryId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Voucher>().HasOne<JournalEntry>().WithMany()
            .HasForeignKey(x => x.JournalEntryId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<DepreciationEntry>().HasOne<JournalEntry>().WithMany()
            .HasForeignKey(x => x.JournalEntryId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<RoundingEntry>().HasOne<JournalEntry>().WithMany()
            .HasForeignKey(x => x.JournalEntryId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<SupplierBill>().HasOne<JournalEntry>().WithMany()
            .HasForeignKey(x => x.JournalEntryId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<SupplierReturn>().HasOne<JournalEntry>().WithMany()
            .HasForeignKey(x => x.JournalEntryId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<PayrollRun>().HasOne<JournalEntry>().WithMany()
            .HasForeignKey(x => x.JournalEntryId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Loan>().HasOne<JournalEntry>().WithMany()
            .HasForeignKey(x => x.JournalEntryId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<WhtCertificate>().HasOne<JournalEntry>().WithMany()
            .HasForeignKey(x => x.JournalEntryId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<CreditNote>().HasOne<JournalEntry>().WithMany()
            .HasForeignKey(x => x.JournalEntryId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<CreditNote>().HasOne<Warehouse>().WithMany()
            .HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<ProductionOrder>().HasOne<Customer>().WithMany()
            .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<ProductionLog>().HasOne<ProductionOrder>().WithMany()
            .HasForeignKey(x => x.ProductionOrderId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<ProductionScheduleSlot>().HasOne<ProductionOrder>().WithMany()
            .HasForeignKey(x => x.ProductionOrderId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<StockMovement>().HasOne<ProductionOrder>().WithMany()
            .HasForeignKey(x => x.ProductionOrderId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<MaterialIssue>().HasOne<ProductionOrder>().WithMany()
            .HasForeignKey(x => x.ProductionOrderId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<OrderComponent>().HasOne<ProductionOrder>().WithMany()
            .HasForeignKey(x => x.ProductionOrderId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<PrintingJob>().HasOne<ProductionOrder>().WithMany()
            .HasForeignKey(x => x.ProductionOrderId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<DtfOrder>().HasOne<ProductionOrder>().WithMany()
            .HasForeignKey(x => x.ProductionOrderId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<SublimationOrder>().HasOne<ProductionOrder>().WithMany()
            .HasForeignKey(x => x.ProductionOrderId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<WasteLog>().HasOne<ProductionOrder>().WithMany()
            .HasForeignKey(x => x.ProductionOrderId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<StageTimeEntry>().HasOne<ProductionOrder>().WithMany()
            .HasForeignKey(x => x.ProductionOrderId).OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<StockAdjustment>().HasOne<JournalEntry>().WithMany()
            .HasForeignKey(x => x.JournalEntryId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<StockAdjustment>().HasOne<StockCount>().WithMany()
            .HasForeignKey(x => x.StockCountId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<StockCount>().HasOne<Warehouse>().WithMany()
            .HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<StockCountSchedule>().HasOne<Warehouse>().WithMany()
            .HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<PrintingMaterialIssue>().HasOne<Warehouse>().WithMany()
            .HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<WorkshopCustody>().HasOne<Warehouse>().WithMany()
            .HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
    }
}
