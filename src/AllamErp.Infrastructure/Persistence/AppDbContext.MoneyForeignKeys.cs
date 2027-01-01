using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>
/// المفاتيح الأجنبية اللي بتحمي الأرصدة والفلوس: حركة المخزن مربوطة بالصنف والمخزن،
/// ورصيد المخزن، وطبقات التكلفة، والحجز، والتسوية، وسطر القيد مربوط بالحساب،
/// ودفعة الفاتورة مربوطة بالخزنة والشيك والقيد والسند، وسطر الفاتورة/أمر الشراء/
/// استلام الشراء/فاتورة المورد مربوط بالصنف، وسطر المرتب مربوط بالموظف.
/// الحذف Restrict زي قاعدة المشروع (ModelConventions.OwnedChildren): دي بيانات رئيسية،
/// مش سطور ملك لأب يتمسح معاه.
/// </summary>
public partial class AppDbContext
{
    private static void ConfigureMoneyForeignKeys(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<StockMovement>().HasOne<Item>().WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<StockMovement>().HasOne<Warehouse>().WithMany()
            .HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<StockMovement>().HasOne<Warehouse>().WithMany()
            .HasForeignKey(x => x.ToWarehouseId).OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<StockBalance>().HasOne<Item>().WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<StockBalance>().HasOne<Warehouse>().WithMany()
            .HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<CostLayer>().HasOne<Item>().WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<StockReservation>().HasOne<Item>().WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<StockReservation>().HasOne<Warehouse>().WithMany()
            .HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<StockAdjustment>().HasOne<Item>().WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<StockAdjustment>().HasOne<Warehouse>().WithMany()
            .HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<JournalLine>().HasOne<Account>().WithMany()
            .HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<InvoicePayment>().HasOne<CashBox>().WithMany()
            .HasForeignKey(x => x.CashBoxId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<InvoicePayment>().HasOne<Cheque>().WithMany()
            .HasForeignKey(x => x.ChequeId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<InvoicePayment>().HasOne<JournalEntry>().WithMany()
            .HasForeignKey(x => x.JournalEntryId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<InvoicePayment>().HasOne<Voucher>().WithMany()
            .HasForeignKey(x => x.VoucherId).OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<InvoiceLine>().HasOne<Item>().WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<PurchaseOrderLine>().HasOne<Item>().WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<GoodsReceiptLine>().HasOne<Item>().WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<SupplierBillLine>().HasOne<Item>().WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<PayrollLine>().HasOne<Employee>().WithMany()
            .HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}
