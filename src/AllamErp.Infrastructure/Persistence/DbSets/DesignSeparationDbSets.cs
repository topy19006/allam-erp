using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>جداول فصول تصميمات السلك سكرين — ملف partial لوحده، مفيش تعديل على ملف قسم تاني.</summary>
public partial class AppDbContext
{
    public DbSet<DesignSeparation> DesignSeparations => Set<DesignSeparation>();
    public DbSet<DesignSeparationChannel> DesignSeparationChannels => Set<DesignSeparationChannel>();
}
