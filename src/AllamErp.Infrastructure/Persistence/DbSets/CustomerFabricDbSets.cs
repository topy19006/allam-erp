using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>سندات أمانة قماش العملاء وورق جردها — ملف مستقل عشان إضافته ماتلمسش ملفات تانية.</summary>
public partial class AppDbContext
{
    public DbSet<CustomerCustodyVoucher> CustomerCustodyVouchers => Set<CustomerCustodyVoucher>();
    public DbSet<CustomerCustodyCount> CustomerCustodyCounts => Set<CustomerCustodyCount>();
    public DbSet<CustomerCustodyCountLine> CustomerCustodyCountLines => Set<CustomerCustodyCountLine>();

    /// <summary>
    /// فهارس الأمانة: رقم السند فريد، والبحث دايماً بالعميل أو بالأمر،
    /// والجرد بيتقفل على الأمانة الواحدة مرة واحدة في الورقة.
    /// </summary>
    public static void ApplyCustomerFabricIndexes(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CustomerCustody>().HasIndex(x => new { x.CustomerId, x.IsDeleted });
        modelBuilder.Entity<CustomerCustody>().HasIndex(x => x.ProductionOrderId);
        modelBuilder.Entity<CustomerCustody>().HasIndex(x => x.WarehouseId);
        modelBuilder.Entity<CustomerCustodyVoucher>().HasIndex(x => x.VoucherNumber).IsUnique();
        modelBuilder.Entity<CustomerCustodyVoucher>().HasIndex(x => new { x.CustomerId, x.VoucherDate });
        modelBuilder.Entity<CustomerCustodyVoucher>().HasIndex(x => new { x.CustodyId, x.VoucherDate });
        modelBuilder.Entity<CustomerCustodyCount>().HasIndex(x => x.SessionNumber).IsUnique();
        modelBuilder.Entity<CustomerCustodyCountLine>().HasIndex(x => new { x.SessionId, x.CustodyId }).IsUnique();
    }
}
