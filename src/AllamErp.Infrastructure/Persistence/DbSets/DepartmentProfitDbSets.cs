using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>أرباح الأقسام — التحويلات الداخلية بين الأقسام.</summary>
public partial class AppDbContext
{
    public DbSet<DepartmentTransfer> DepartmentTransfers => Set<DepartmentTransfer>();
}
