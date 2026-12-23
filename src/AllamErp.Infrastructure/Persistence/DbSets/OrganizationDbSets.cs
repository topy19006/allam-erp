using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>الفروع: كل مخزن وخزنة بيتبعوا فرع، والتقارير بتتجمّع على مستوى الفرع والشركة.</summary>
public partial class AppDbContext
{
    public DbSet<Branch> Branches => Set<Branch>();
}
