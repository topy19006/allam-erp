using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>
/// الدفعة السابعة (٦ مفاتيح): السند والجرد على الخزنة، وسطور فاتورة المورد ومطابقتها
/// على الفاتورة، والتحويل بين المخازن على المخزن اللي منه واللي إليه.
/// </summary>
public partial class AppDbContext
{
    private static void ConfigureVoucherForeignKeys(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Voucher>().HasOne<CashBox>().WithMany()
            .HasForeignKey(x => x.CashBoxId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<CashCount>().HasOne<CashBox>().WithMany()
            .HasForeignKey(x => x.CashBoxId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<SupplierBillLine>().HasOne<SupplierBill>().WithMany()
            .HasForeignKey(x => x.BillId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<SupplierBillMatch>().HasOne<SupplierBill>().WithMany()
            .HasForeignKey(x => x.BillId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<StockTransfer>().HasOne<Warehouse>().WithMany()
            .HasForeignKey(x => x.FromWarehouseId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<StockTransfer>().HasOne<Warehouse>().WithMany()
            .HasForeignKey(x => x.ToWarehouseId).OnDelete(DeleteBehavior.Restrict);
    }
}
