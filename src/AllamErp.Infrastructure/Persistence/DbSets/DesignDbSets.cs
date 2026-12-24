using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>جداول مكتبة الرسمات.</summary>
public partial class AppDbContext
{
    public DbSet<Design> Designs => Set<Design>();
    public DbSet<DesignUsage> DesignUsages => Set<DesignUsage>();
}
