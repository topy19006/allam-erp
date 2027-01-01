using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>
/// الدفعة التانية: مستندات المبيعات والمشتريات والمخزون والموظفين على أطرافها.
/// الفاتورة على العميل، والقيود على الفاتورة والعميل، وسطور المستندات على الصنف،
/// وأمر الشراء على المورد، والاستلام على أمر الشراء والمورد، والمرتجع على المورد والصنف،
/// ودفعات المخزون على الصنف والمخزن، وسطور الصرف على الصنف، والموظف في عقوده وإجازاته وسلفه.
/// الحذف Restrict زي قاعدة المشروع: دي أطراف وبيانات رئيسية، مش سطور ملك لأب.
/// </summary>
public partial class AppDbContext
{
    private static void ConfigureDocumentForeignKeys(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Invoice>().HasOne<Customer>().WithMany()
            .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Quote>().HasOne<Customer>().WithMany()
            .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<QuoteLine>().HasOne<Item>().WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<CreditNote>().HasOne<Customer>().WithMany()
            .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<CreditNote>().HasOne<Invoice>().WithMany()
            .HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<CreditNoteLine>().HasOne<Item>().WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<DeliveryNote>().HasOne<ProductionOrder>().WithMany()
            .HasForeignKey(x => x.ProductionOrderId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<InvoiceAttachment>().HasOne<Invoice>().WithMany()
            .HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<PurchaseOrder>().HasOne<Supplier>().WithMany()
            .HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<GoodsReceipt>().HasOne<PurchaseOrder>().WithMany()
            .HasForeignKey(x => x.PoId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<GoodsReceipt>().HasOne<Supplier>().WithMany()
            .HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<SupplierBill>().HasOne<Supplier>().WithMany()
            .HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<SupplierReturn>().HasOne<Supplier>().WithMany()
            .HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<SupplierReturn>().HasOne<Item>().WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<PurchaseRequestLine>().HasOne<Item>().WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<SupplierItem>().HasOne<Item>().WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<SupplierItemPrice>().HasOne<Supplier>().WithMany()
            .HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<SupplierItemPrice>().HasOne<Item>().WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<ItemBatch>().HasOne<Item>().WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<ItemBatch>().HasOne<Warehouse>().WithMany()
            .HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<StockTransferLine>().HasOne<Item>().WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<StockCountLine>().HasOne<Item>().WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<MaterialIssueLine>().HasOne<Item>().WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<MaterialIssue>().HasOne<Warehouse>().WithMany()
            .HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<WorkshopCustodyLine>().HasOne<Item>().WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<EmployeeContract>().HasOne<Employee>().WithMany()
            .HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<LeaveRequest>().HasOne<Employee>().WithMany()
            .HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Loan>().HasOne<Employee>().WithMany()
            .HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<EmployeeAdjustment>().HasOne<Employee>().WithMany()
            .HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<EmployeeStageRate>().HasOne<Employee>().WithMany()
            .HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}
