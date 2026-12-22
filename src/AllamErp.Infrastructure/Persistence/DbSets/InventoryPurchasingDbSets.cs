using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>جداول المشتريات والعهد والشحنات — قسم المخزون والمشتريات بيضيفها هنا لوحده.</summary>
public partial class AppDbContext
{
    public DbSet<ItemBatch> ItemBatches => Set<ItemBatch>();
    public DbSet<StockTransfer> StockTransfers => Set<StockTransfer>();
    public DbSet<StockTransferLine> StockTransferLines => Set<StockTransferLine>();
    public DbSet<WorkshopCustody> WorkshopCustodies => Set<WorkshopCustody>();
    public DbSet<WorkshopCustodyLine> WorkshopCustodyLines => Set<WorkshopCustodyLine>();
    public DbSet<PurchaseRequest> PurchaseRequests => Set<PurchaseRequest>();
    public DbSet<PurchaseRequestLine> PurchaseRequestLines => Set<PurchaseRequestLine>();
}
