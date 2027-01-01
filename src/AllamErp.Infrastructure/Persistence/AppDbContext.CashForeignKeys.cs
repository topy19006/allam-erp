using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>
/// الدفعة الرابعة: الفلوس اللي بتتحرك بين المستندات. مصروف على خزنة، تحصيل من عميل على فاتورة
/// وقيد، أمانة عميل ومخزنها، أوامر الطباعة على العميل، دفعات ETA على الفاتورة والإشعار،
/// وأسعار وسطور مرتبطة بالصنف أو المورد. الحذف Restrict زي قاعدة المشروع.
/// </summary>
public partial class AppDbContext
{
    private static void ConfigureCashForeignKeys(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ExpensePayment>().HasOne<Expense>().WithMany()
            .HasForeignKey(x => x.ExpenseId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<ExpensePayment>().HasOne<CashBox>().WithMany()
            .HasForeignKey(x => x.CashBoxId).OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<FieldCollection>().HasOne<Customer>().WithMany()
            .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<FieldCollection>().HasOne<Invoice>().WithMany()
            .HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<FieldCollection>().HasOne<JournalEntry>().WithMany()
            .HasForeignKey(x => x.JournalEntryId).OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<CustomerCustody>().HasOne<Customer>().WithMany()
            .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<CustomerCustody>().HasOne<Warehouse>().WithMany()
            .HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<CustomerCustodyVoucher>().HasOne<Customer>().WithMany()
            .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<CustomerCustodyVoucher>().HasOne<ProductionOrder>().WithMany()
            .HasForeignKey(x => x.ProductionOrderId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<CustomerCustodyCount>().HasOne<Customer>().WithMany()
            .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<PrintingOrderPayment>().HasOne<JournalEntry>().WithMany()
            .HasForeignKey(x => x.JournalEntryId).OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<EtaDocumentRecord>().HasOne<Invoice>().WithMany()
            .HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<EtaDocumentRecord>().HasOne<CreditNote>().WithMany()
            .HasForeignKey(x => x.CreditNoteId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<EtaSubmission>().HasOne<Invoice>().WithMany()
            .HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<EtaItemCode>().HasOne<Item>().WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<PaymentMethod>().HasOne<CashBox>().WithMany()
            .HasForeignKey(x => x.DefaultCashBoxId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<LoanInstallment>().HasOne<PayrollRun>().WithMany()
            .HasForeignKey(x => x.PayrollRunId).OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<DtfConsumable>().HasOne<Item>().WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<ItemBarcode>().HasOne<Item>().WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<ItemUnitConversion>().HasOne<Item>().WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<PriceChangeLog>().HasOne<Item>().WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<OrderCostLine>().HasOne<Item>().WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<SupplierItemLastPrice>().HasOne<Supplier>().WithMany()
            .HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<SupplierItemLastPrice>().HasOne<Item>().WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<WhtCertificate>().HasOne<Supplier>().WithMany()
            .HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<PrintingJob>().HasOne<Customer>().WithMany()
            .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<DtfOrder>().HasOne<Customer>().WithMany()
            .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<SublimationOrder>().HasOne<Customer>().WithMany()
            .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Design>().HasOne<Customer>().WithMany()
            .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
    }
}
